# Replay coverage with the new Playback (design 12.1, "New: replayed clean"), game v0.114.0, headless and muted, in one
# sts2-envs env of the new world (-World cairn). Two launches over every tape in the env's tapes folder: the first
# replays each tape from its start to its end (--cairn-check with no seek), the second seeks each to floors 19, 30 and
# 46 and replays from there to the end (--cairn-check-seek=19,30,46 --cairn-check-replay). Run by measures.ps1
# -Measure newreplay; parse_new_replay.py reads the env's replay-*.tsv files.
param(
    [Parameter(Mandatory)][string]$Mods,      # a folder holding the new CairnPlayback build (playback\build.ps1 -OutDir)
    [Parameter(Mandatory)][string]$Tapes,     # the .cairn tapes to replay (copies in this repository's tapes\)
    [Parameter(Mandatory)][string]$Sts2Envs,
    [string]$Name = 'cn-replay',
    [string]$Seeks = '19,30,46'
)
$ErrorActionPreference = 'Stop'
$list = @(Get-ChildItem $Tapes -Filter *.cairn | ForEach-Object FullName)
if (-not $list) { throw "No .cairn tapes in $Tapes" }
Push-Location $Sts2Envs
try {
    if (-not (Test-Path "envs\$Name")) {
        & .\sts2env.ps1 new $Name -World cairn -Version v0.114.0 -Lean -CairnMods $Mods -Purpose 'Migration measures: the new Playback''s replay coverage'
    } else {
        & .\sts2env.ps1 mods $Name -CairnMods $Mods
    }
    $envTapes = Join-Path "envs\$Name" 'tapes'
    Get-ChildItem $envTapes -File | Remove-Item
    foreach ($tape in $list) {
        Copy-Item $tape $envTapes
        if (Test-Path "$tape.tail") { Copy-Item "$tape.tail" $envTapes }
    }
    & .\sts2env.ps1 check $Name | Out-Null
    Write-Host 'replays from the start done'
    if ($Seeks) {
        & .\sts2env.ps1 check $Name -PlaybackArgs "--cairn-check-seek=$Seeks", '--cairn-check-replay' | Out-Null
        Write-Host "replays from floors $Seeks done"
    }
} finally { Pop-Location }
