# Bakes a character model headless, with the plugin's own Baker (the net48 build), as the game would on spawn.
# Run with Windows PowerShell (it loads the game's .NET Framework assemblies):
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\bake.ps1 -ModRoot MOD -Kit Female -Out OUT.mwm
#       [-Character NAME] [-Preset NAME] [-Values "weight=0.6,muscle=0.4"] [-Sole HEEL/BALL] [-Suit] [-Wear ID,ID] [-Emblem PLACE=STYLE,...] [-Faction ICON.dds/#RRGGBB/#RRGGBB] [-Portable] [-Extras MOD] [-Bin64 DIR] [-Plugin DLL]
# Values add up: -Character takes a character's from MOD\CharacterCreator\Presets.xml, -Preset a preset's (in place of the character's), -Values
# gives them directly (others stay at base). -Sole stands the body on a shoe's sole, its height in cm under the heel and the ball (9/2). -Suit
# puts the installed game's space suit on it, -Wear clothes of the mod and the add-on, with
# colours for their zones or not: "cc.tee[main=#A02020],cc.gloves[main=tan]". -Emblem puts an icon on them ("chest-left=round,back=icon"),
# -Faction says which icon, its ground and its own colour. -Extras is an add-on mod whose styles join the kit's. -Portable is for a model that ships in the mod: its painted textures go in
# MOD\Textures\CharacterCreator\Painted and are named relative to the mod; else they go in a folder beside OUT.
param(
    [Parameter(Mandatory = $true)][string]$ModRoot,
    [Parameter(Mandatory = $true)][string]$Kit,
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$Character,
    [string]$Preset,
    [switch]$Portable,
    [string]$Values,
    [string]$Sole,
    [string]$Extras,
    [switch]$Suit,
    [string]$Wear,
    [string]$Emblem,
    [string]$Faction,
    [string]$Bin64 = "C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers\Bin64",
    [string]$Plugin
)
$ErrorActionPreference = "Stop"
try {
    # Paths first: the current directory moves to Bin64 below, so the game's loader finds its native libraries.
    $Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    $root = (Resolve-Path $ModRoot).Path
    if (-not $Plugin) {
        $Plugin = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "..\ClientPlugin\bin\Release\net48\CharacterCreator.dll"
    }
    [string[]]$addOns = if ($Extras) { @((Resolve-Path $Extras).Path) } else { @() }
    [Environment]::CurrentDirectory = $Bin64
    # The game binds its own copies of framework extensions (System.Memory, ...) through its config file; here any
    # version found in Bin64 will do. Compiled, because worker threads ask too, and a script block can't run on those.
    Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Reflection;
public static class CcResolver
{
    static string s_folder;
    public static void Start(string folder)
    {
        s_folder = folder;
        AppDomain.CurrentDomain.AssemblyResolve += Find;
    }
    static Assembly Find(object sender, ResolveEventArgs e)
    {
        string file = Path.Combine(s_folder, new AssemblyName(e.Name).Name + ".dll");
        return File.Exists(file) ? Assembly.LoadFrom(file) : null;
    }
}
"@
    [CcResolver]::Start($Bin64)
    foreach ($d in "VRage.dll", "VRage.Library.dll", "VRage.Math.dll", "VRage.Render.dll") {
        [void][Reflection.Assembly]::LoadFrom((Join-Path $Bin64 $d))
    }
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path $Plugin).Path)
    $k = [CharacterCreator.Kit]::Open((Join-Path $root "CharacterCreator\$Kit"), $root, $addOns)
    $v = New-Object 'System.Collections.Generic.Dictionary[string,float]'
    $p = [CharacterCreator.Presets]::Load($root)
    if ($Character) {
        if ($null -eq $p -or $null -eq $p.Find($Character)) { throw "no character $Character in $root\CharacterCreator\Presets.xml" }
        $body = $p.Find($Character)
        if ($Preset -and $null -ne $p.Values($Kit, $Preset)) { $body.Preset = $Preset }
        foreach ($kv in $p.Values($body).GetEnumerator()) { $v[$kv.Key] = $kv.Value }
    }
    if ($Preset) {
        if ($null -eq $p -or $null -eq $p.Values($Kit, $Preset)) { throw "no preset $Preset in $root\CharacterCreator\Presets.xml" }
        foreach ($kv in $p.Values($Kit, $Preset).GetEnumerator()) { $v[$kv.Key] = $kv.Value }
    }
    if ($Values) {
        foreach ($item in $Values.Split(",")) {
            $kv = $item.Split("=")
            $v[$kv[0].Trim()] = [float]::Parse($kv[1], [Globalization.CultureInfo]::InvariantCulture)
        }
    }
    $footing = [CharacterCreator.Footing]::Barefoot
    if ($Sole) {
        $heel, $ball = $Sole.Split("/") | ForEach-Object { [float]::Parse($_, [Globalization.CultureInfo]::InvariantCulture) / 100 }
        $footing = New-Object CharacterCreator.Footing $heel, $ball
    }
    $suitModel = [NullString]::Value
    if ($Suit) {
        $folder = if ($k.Look.Base -eq "Male") { "Astronaut" } else { "Astronaut\Female" }
        $suitModel = Join-Path $Bin64 "..\Content\Models\Characters\$folder\SE_astronaut_LOD0.mwm"
    }
    $worn = $null
    $emblems = $null
    if ($Wear) {
        $outfit = New-Object CharacterCreator.Outfit
        $ids = [string[]]($Wear.Split(",") | ForEach-Object {
            $id, $colours = $_.Trim().TrimEnd("]").Split("[")
            if ($colours) { foreach ($c in $colours.Split(";")) { $zone, $is = $c.Split("="); $outfit.SetColour($id, $zone.Trim(), $is.Trim()) } }
            $id
        })
        $own = New-Object CharacterCreator.Dye+Colours
        if ($Faction) {
            # the colours are the last two: the icon's path may have slashes of its own
            if ($Faction -notmatch "^(.+)/(#[0-9a-f]{6})/(#[0-9a-f]{6})$") { throw "-Faction takes ICON/#GROUND/#INK, not $Faction" }
            $own.Icon, $ground, $ink = $Matches[1..3]
            $own.Icon = (Resolve-Path (Join-Path $Bin64 "..\Content\$($own.Icon)")).Path
            $own.Faction = [CharacterCreator.Dye]::Parse($ground)
            $own.Ink = [CharacterCreator.Dye]::Parse($ink)
        }
        if ($Emblem) { foreach ($e in $Emblem.Split(",")) { $place, $style = $e.Split("="); $outfit.Emblems[$place.Trim()] = $style.Trim() } }
        $emblems = [CharacterCreator.Emblem]::For($outfit, $own)
        $clothes = [CharacterCreator.Clothes]::Load([string[]](@($root) + $addOns))
        $fits = @($clothes.On($k, $ids, $outfit, $own, $true) | ForEach-Object { $_.Piece.Id } | Where-Object { $ids -contains $_ })
        if ($fits.Count -ne $ids.Count) { throw "of $Wear only $($fits -join ', ') can be worn together on this body" }
        $worn = $clothes.On($k, $ids, $outfit, $own, $false)    # without what the body's template has on already
    }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $painted = if ($Portable) { Join-Path $root "Textures\CharacterCreator\Painted" } else { Join-Path (Split-Path -Parent $Out) "painted" }
    $textures = [CharacterCreator.Paint]::Plan($k, $v, $painted)
    if ($worn) { $textures.AddRange([CharacterCreator.Dye]::Plan($worn, $painted)) }
    if ($emblems) { $textures.AddRange([CharacterCreator.Emblem]::Plan($emblems, $painted)) }
    foreach ($t in $textures) { [CharacterCreator.Paint]::Make($t) }
    $paint = $watch.ElapsedMilliseconds
    [CharacterCreator.Baker]::Bake($k, $v, $Out, $textures, [bool]$Portable, $footing, $suitModel, $worn, $emblems)
    "baked $Out in $($watch.ElapsedMilliseconds) ms, $paint ms of it painting ($($v.Count) values)"
}
catch {
    [Console]::Error.WriteLine("error: " + $_.Exception.ToString())
    exit 1
}
