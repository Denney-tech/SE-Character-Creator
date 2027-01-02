# Reads the game's two skeletons and some of its clips through its own reader, for tools/clips.py, which only measures them.
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\clipdump.ps1 -Out OUT.bin -Names "Female\walk;walk" [-Game DIR]
param(
    [Parameter(Mandatory = $true)][string]$Out,
    [Parameter(Mandatory = $true)][string]$Names,
    [string]$Game = "C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers"
)
$ErrorActionPreference = "Stop"
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)     # before the folder changes
$bin = Join-Path $Game "Bin64"
$characters = Join-Path $Game "Content\Models\Characters"
[Environment]::CurrentDirectory = $bin
foreach ($d in "VRage.dll", "VRage.Library.dll", "VRage.Math.dll", "VRage.Render.dll") {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $bin $d))
}
function Read-Tags($path) {
    if (-not (Test-Path $path)) { [Console]::Error.WriteLine("error: no $path"); exit 1 }
    $i = New-Object VRageRender.Import.MyModelImporter
    $i.ImportData($path, $null)
    $i.GetTagData()
}
$w = New-Object IO.BinaryWriter([IO.File]::Create($Out))
try {
    foreach ($m in "Astronaut\Female\SE_astronaut.mwm", "Astronaut\SE_astronaut.mwm") {
        $bones = (Read-Tags (Join-Path $characters $m))["Bones"]
        $w.Write([int]$bones.Length)
        foreach ($b in $bones) {
            $w.Write([string]$b.Name)
            $w.Write([int]$b.Parent)
            $t = $b.Transform
            foreach ($f in $t.M11, $t.M12, $t.M13, $t.M14, $t.M21, $t.M22, $t.M23, $t.M24,
                           $t.M31, $t.M32, $t.M33, $t.M34, $t.M41, $t.M42, $t.M43, $t.M44) { $w.Write([single]$f) }
        }
    }
    foreach ($n in $Names.Split(";")) {
        $c = (Read-Tags (Join-Path $characters "Animations\$n.mwm"))["Animations"].Clips[0]
        $w.Write([double]$c.Duration)
        $w.Write([int]$c.Bones.Count)
        foreach ($b in $c.Bones) {
            $w.Write([string]$b.Name)
            $w.Write([int]$b.Keyframes.Length)
            foreach ($k in $b.Keyframes) {
                $w.Write([double]$k.Time)
                foreach ($f in $k.Rotation.X, $k.Rotation.Y, $k.Rotation.Z, $k.Rotation.W, $k.Translation.X, $k.Translation.Y, $k.Translation.Z) { $w.Write([single]$f) }
            }
        }
    }
}
finally { $w.Close() }
