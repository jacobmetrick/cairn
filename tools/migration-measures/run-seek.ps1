# Seek baselines (design 12.1) with the old Playback, game v0.114.0, headless and muted, in one sts2-envs env.
# 1. cold: a replay from the start with --cairn-game-seek (fills the kept-save cache); time to each floor from its log.
# 2. warm: --cairn-check-gameseek=FLOOR for 19, 30, 46 and 99 (the last kept room).
# 3. simulator: -SimSeek FLOOR for 19, 30, 46.
# Run by measures.ps1 -Measure seek; parse_seek.py reads the env afterwards.
param(
    [Parameter(Mandatory)][string]$OldMods,   # a folder of the old mods' builds (CairnPlayback, CairnRecorder, SpireCodex)
    [Parameter(Mandatory)][string]$Tapes,     # this repository's tapes\ (the regression tapes under tapes\regression)
    [Parameter(Mandatory)][string]$Sts2Envs,
    [string]$Name = 'mm-seek',
    [string]$Log
)
$ErrorActionPreference = 'Stop'
$list = @('cairn114\N5WQALPVD6BR_20261126T043126Z_victory.spgn', 'cairn114\7X40QM2N7HKV_20261128T045507Z_victory.spgn',
          'cairn114\ER0ZY92QYFGU_20261127T054608Z_victory.spgn', 'cairn114\LHDBKP9JATAT_20261129T194954Z_victory.spgn',
          'cairn114\0VSKKWZQY9D2_20261126T200725Z_victory.spgn', 'played\L865GRZWSP5A_20261208T115952Z_victory.spgn') |
    ForEach-Object { Join-Path "$Tapes\regression" $_ }
foreach ($t in $list) { if (-not (Test-Path $t)) { throw "Missing tape $t (copy the regression tapes into $Tapes\regression)" } }
if (-not $Log) { $Log = Join-Path ([IO.Path]::GetTempPath()) "mm-seek-runs.txt" }
Push-Location $Sts2Envs
try {
    if (-not (Test-Path "envs\$Name")) {
        & .\sts2env.ps1 new $Name -Version v0.114.0 -Lean -ModsFrom $OldMods -Tape ($list -join ';') -Purpose 'Migration measures: old-world seek baselines'
    }
    "start $(Get-Date -Format o)" | Add-Content $Log
    & .\sts2env.ps1 check $Name -NoSim -PlaybackArgs '--cairn-game-seek'
    "cold done $(Get-Date -Format o)" | Add-Content $Log
    foreach ($f in 19, 30, 46, 99) {
        & .\sts2env.ps1 check $Name -NoSim -PlaybackArgs "--cairn-check-gameseek=$f"
        "warm $f done $(Get-Date -Format o)" | Add-Content $Log
    }
    foreach ($f in 19, 30, 46) {
        & .\sts2env.ps1 check $Name -NoSim -SimSeek $f
        "sim $f done $(Get-Date -Format o)" | Add-Content $Log
    }
    "end $(Get-Date -Format o)" | Add-Content $Log
} finally { Pop-Location }
