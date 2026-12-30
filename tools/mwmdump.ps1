# Dumps a model through the game's own reader (VRageRender.Import.MyModelImporter), for tools/kit.py.
# Run with Windows PowerShell (it loads the game's .NET Framework assemblies):
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\mwmdump.ps1 MODEL.mwm OUT.bin [-Bin64 DIR]
# OUT.bin, little-endian:
#   int32 V, then V x (float32 x, y, z)                       vertex positions (unpacked: xyz * w)
#   V x (float32 u, v)                                        texture coordinates
#   int32 P, then per part: string material, int32 N, N x int32 indices
#   int32 B, then per bone: string name, int32 parent, 16 x float32 (row-major local bind matrix)
#   int32 D, then per dummy: string name, 16 x float32 (row-major matrix)
#   V x (float32 x, y, z)                                     vertex normals, unpacked by the game
#   V x (4 x int32 bone, 4 x float32 weight)                  what each vertex moves with
# Strings are .NET BinaryWriter strings (7-bit length prefix, UTF-8).
param(
    [Parameter(Mandatory = $true)][string]$Model,
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$Bin64 = "C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers\Bin64"
)
$ErrorActionPreference = "Stop"
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)     # before the folder changes
[Environment]::CurrentDirectory = $Bin64
foreach ($d in "VRage.dll", "VRage.Library.dll", "VRage.Math.dll", "VRage.Render.dll") {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $Bin64 $d))
}
$imp = New-Object VRageRender.Import.MyModelImporter
$imp.ImportData((Resolve-Path $Model).Path, $null)
$t = $imp.GetTagData()
if ($null -eq $t -or -not $t.ContainsKey("Vertices")) { [Console]::Error.WriteLine("error: could not read $Model"); exit 1 }

function Write-Matrix($w, $m) {
    foreach ($f in $m.M11, $m.M12, $m.M13, $m.M14, $m.M21, $m.M22, $m.M23, $m.M24,
                   $m.M31, $m.M32, $m.M33, $m.M34, $m.M41, $m.M42, $m.M43, $m.M44) { $w.Write([single]$f) }
}

# By its exact signature: PowerShell can't choose between the overloads itself.
$unpack = [VRage.Import.VF_Packer].GetMethod("UnpackNormal", [type[]]@([uint32])).CreateDelegate([Func[uint32, VRageMath.Vector3]])

$w = New-Object IO.BinaryWriter([IO.File]::Create($Out))
try {
    $v = $t["Vertices"]
    $w.Write([int]$v.Length)
    foreach ($x in $v) { $q = $x.ToVector4(); $w.Write([single]($q.X * $q.W)); $w.Write([single]($q.Y * $q.W)); $w.Write([single]($q.Z * $q.W)) }
    foreach ($x in $t["TexCoords0"]) { $q = $x.ToVector2(); $w.Write($q.X); $w.Write($q.Y) }
    $parts = $t["MeshParts"]
    $w.Write([int]$parts.Count)
    foreach ($p in $parts) {
        $w.Write([string]$p.m_MaterialDesc.MaterialName)
        $w.Write([int]$p.m_indices.Count)
        foreach ($i in $p.m_indices) { $w.Write([int]$i) }
    }
    $bones = $t["Bones"]
    $w.Write([int]$bones.Length)
    foreach ($b in $bones) { $w.Write([string]$b.Name); $w.Write([int]$b.Parent); Write-Matrix $w $b.Transform }
    $dummies = $t["Dummies"]
    $w.Write([int]$dummies.Count)
    foreach ($kv in $dummies.GetEnumerator()) { $w.Write([string]$kv.Key); Write-Matrix $w $kv.Value.Matrix }
    foreach ($x in $t["Normals"]) { $q = $unpack.Invoke($x.PackedValue); $w.Write($q.X); $w.Write($q.Y); $w.Write($q.Z) }
    $skeleton = if ($t.ContainsKey("Animations") -and $null -ne $t["Animations"]) { $t["Animations"].Skeleton } else { $null }
    $of = $t["BlendIndices"]; $much = $t["BlendWeights"]
    for ($i = 0; $i -lt $v.Length; $i++) {
        foreach ($b in $of[$i].X, $of[$i].Y, $of[$i].Z, $of[$i].W) { $w.Write([int]$(if ($skeleton -and $skeleton.Count) { $skeleton[$b] } else { $b })) }
        foreach ($b in $much[$i].X, $much[$i].Y, $much[$i].Z, $much[$i].W) { $w.Write([single]$b) }
    }
}
finally { $w.Close() }
