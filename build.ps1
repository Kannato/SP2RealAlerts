#Requires -Version 5.1
<#
  Rebuilds the two SP2RealAlerts mods.

    SP2RealAlerts.dll       Betty / Rita voice alerts (includes the GPWS-style
                            rule engine, the voice playback and the embedded
                            voice bank). Aircraft-type profile is a cfg switch.
    SP2RealAlerts.RWR.dll   radar warning receiver: display, threat scan and its
                            own audio. Completely standalone - it does not
                            reference the voice mod.

  The two mods are independent:
    * only SP2RealAlerts.dll       -> voice alerts, no radar warning at all
    * only SP2RealAlerts.RWR.dll   -> RWR display + built-in SPO-15 style tones
    * both                         -> RWR also speaks the recorded missile
                                      bearing callouts found on disk

  pwsh -File build.ps1             -> out\*.dll
  pwsh -File build.ps1 -Install    -> out\*.dll + copy into BepInEx\plugins\SP2RealAlerts

  Compiler: Roslyn from Microsoft.Net.Compilers.Toolset (the box has no .NET SDK and
  the in-box csc.exe is C# 5 only, which this source does not compile with).
#>
param(
    [string]$GameDir = 'G:\Program Files\steamapps\common\SimplePlanes 2',
    [string]$Csc = 'C:\Users\A1805\AppData\Local\Temp\roslyn\pkg\tasks\net472\csc.exe',
    [switch]$Install
)

$ErrorActionPreference = 'Stop'

$root   = $PSScriptRoot
$mng    = Join-Path $GameDir 'SimplePlanes 2_Data\Managed'
$bep    = Join-Path $GameDir 'BepInEx\core'
$voice  = Join-Path (Split-Path $root -Parent) 'SP2RealAlerts\embedded\voice'
$objDir = Join-Path $root 'obj'
$outDir = Join-Path $root 'out'

if (!(Test-Path $Csc)) { throw "Roslyn csc.exe not found: $Csc" }
if (!(Test-Path $voice)) { throw "voice folder not found: $voice" }

New-Item -ItemType Directory -Path $objDir, $outDir -Force | Out-Null

$refs = @(
    'mscorlib', 'System', 'System.Core', 'netstandard', 'System.Xml', 'System.Xml.Linq',
    'Game', 'Jundroo.Common', 'UnityEngine', 'UnityEngine.CoreModule',
    'UnityEngine.PhysicsModule', 'UnityEngine.TerrainModule', 'UnityEngine.AudioModule',
    'UnityEngine.IMGUIModule', 'UnityEngine.TextRenderingModule', 'UnityEngine.InputLegacyModule',
    'UnityEngine.ImageConversionModule',
    'UnityEngine.UI', 'UnityEngine.UIModule', 'Unity.TextMeshPro'
) | ForEach-Object { '/r:"{0}"' -f (Join-Path $mng ($_ + '.dll')) }

$refs += '/r:"{0}"' -f (Join-Path $bep 'BepInEx.dll')
$refs += '/r:"{0}"' -f (Join-Path $bep '0Harmony.dll')

$common = @('/nologo', '/nostdlib+', '/target:library', '/langversion:latest', '/optimize+')

function Invoke-Csc {
    param([string]$Name, [string[]]$Refs, [string[]]$Sources, [string[]]$Resources)

    $rsp = Join-Path $objDir ($Name + '.rsp')
    $lines = @()
    $lines += $common
    $lines += ('/out:"{0}"' -f (Join-Path $outDir ($Name + '.dll')))
    $lines += $Refs
    $lines += $Sources | ForEach-Object { '"{0}"' -f $_ }
    if ($Resources) { $lines += $Resources }

    Set-Content -Path $rsp -Value $lines -Encoding ASCII
    & $Csc "@$rsp"
    if ($LASTEXITCODE -ne 0) { throw "$Name failed (exit $LASTEXITCODE)" }
    Write-Host "built $Name.dll"
}

# ---------------------------------------------------------------------------
# 1. Voice mod: runtime + military profile + embedded voice bank, one assembly.
# ---------------------------------------------------------------------------
$voiceSources = @()
$voiceSources += Get-ChildItem (Join-Path $root 'core\*.cs')  | ForEach-Object { $_.FullName }
$voiceSources += Get-ChildItem (Join-Path $root 'betty\*.cs') | ForEach-Object { $_.FullName }
$voiceSources += Get-ChildItem (Join-Path $root 'rita\*.cs')  | ForEach-Object { $_.FullName }

# No audio is embedded any more. The only voice bank worth shipping is the
# recorded Rita pack, and that lives on disk (plugins\SP2RealAlerts\voice\
# <pack>\<cue>.wav) so it can be swapped or extended without a rebuild. The old
# embedded a320 / en-US / ru-RU / zh-CN(SAPI) banks were dead weight: the
# Chinese one was Windows SAPI Huihui TTS, not the cockpit voice, and every
# other pack is unused by the default military-cn preset.
# A cue with no file on disk falls back to the synthetic 880/520 Hz tone.
Invoke-Csc -Name 'SP2RealAlerts' -Refs $refs -Sources $voiceSources

# ---------------------------------------------------------------------------
# 2. RWR mod: standalone, no reference to the voice assembly.
# ---------------------------------------------------------------------------
$rwrSources = @(Get-ChildItem (Join-Path $root 'rwr\*.cs') | ForEach-Object { $_.FullName })
Invoke-Csc -Name 'SP2RealAlerts.RWR' -Refs $refs -Sources $rwrSources

Write-Host ("out: {0}" -f $outDir)
Get-ChildItem (Join-Path $outDir '*.dll') |
    ForEach-Object { Write-Host ("  {0,-26} {1,10:N0} bytes" -f $_.Name, $_.Length) }

if ($Install) {
    $dst = Join-Path $GameDir 'BepInEx\plugins\SP2RealAlerts'
    New-Item -ItemType Directory -Path $dst -Force | Out-Null

    # Remove the old split assemblies so a stale copy can never shadow the new ones.
    @(
        'SP2RealAlerts.Betty.dll', 'SP2RealAlerts.Rita.dll', 'SP2RealAlerts.Rwr.dll',
        'SP2RealAlerts.Gpws.dll', 'SP2RealAlerts.RWR.dll', 'SP2RealAlerts.dll'
    ) | ForEach-Object {
        $stale = Join-Path $dst $_
        if (Test-Path $stale) { Remove-Item $stale -Force }
    }

    Copy-Item (Join-Path $outDir '*.dll') $dst -Force
    Write-Host "installed to $dst"
}
