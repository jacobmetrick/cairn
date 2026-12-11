# Seek to a room with the new Playback (design 12.1, "New: checkpoint (cold)"), game v0.114.0, headless and muted, in
# one sts2-envs env of the new world (-World cairn). Every seek is a launch of its own: the game starts, its main menu
# finishes loading, then the check opens the one tape in the env's tapes folder and seeks to FLOOR by its checkpoint
# (--cairn-check-seek=FLOOR; 19, 30, 46 and last). Run by measures.ps1 -Measure newseek; parse_new_seek.py reads the env.
param(
    [Parameter(Mandatory)][string]$Mods,      # a folder holding the new CairnPlayback build (playback\build.ps1 -OutDir)
    [Parameter(Mandatory)][string]$Tapes,     # the .cairn tapes to seek in (copies in this repository's tapes\)
    [Parameter(Mandatory)][string]$Sts2Envs,
    [string]$Name = 'cn-seek',
    [string[]]$Targets = @('19', '30', '46', 'last')
)
$ErrorActionPreference = 'Stop'
$list = @(Get-ChildItem $Tapes -Filter *.cairn | ForEach-Object FullName)
if (-not $list) { throw "No .cairn tapes in $Tapes" }
Push-Location $Sts2Envs
try {
    if (-not (Test-Path "envs\$Name")) {
        & .\sts2env.ps1 new $Name -World cairn -Version v0.114.0 -Lean -CairnMods $Mods -Purpose 'Migration measures: the new Playback''s checkpoint seek'
    } else {
        & .\sts2env.ps1 mods $Name -CairnMods $Mods
    }
    $envTapes = Join-Path "envs\$Name" 'tapes'
    foreach ($tape in $list) {
        # One tape in the env at a time, so each launch seeks once, from a cold start.
        Get-ChildItem $envTapes -File | Remove-Item
        Copy-Item $tape $envTapes
        if (Test-Path "$tape.tail") { Copy-Item "$tape.tail" $envTapes }
        foreach ($t in $Targets) {
            & .\sts2env.ps1 check $Name -PlaybackArgs "--cairn-check-seek=$t" | Out-Null
            Write-Host "$(Split-Path $tape -Leaf) $t done"
        }
    }
} finally { Pop-Location }
