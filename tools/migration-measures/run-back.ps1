# Back-time baselines (design 12.1) with the old Playback, game v0.114.0, headless and muted: the old world's own Back
# sweeps, each in an sts2-envs env of its own: stepback-rooms (both passes), back-cases, back-more.
# Run by measures.ps1 -Measure back; parse_back.py reads the envs afterwards.
param(
    [Parameter(Mandatory)][string]$OldMods,   # a folder of the old mods' builds
    [Parameter(Mandatory)][string]$Sts2Envs,
    [string]$Prefix = 'mm',
    [string]$Log
)
$ErrorActionPreference = 'Continue'
if (-not $Log) { $Log = Join-Path ([IO.Path]::GetTempPath()) "mm-back-runs.txt" }
Push-Location $Sts2Envs
try {
    "start $(Get-Date -Format o)" | Add-Content $Log
    foreach ($x in @(@{ n = "$Prefix-back-step"; k = 'stepback'; s = $null }, @{ n = "$Prefix-back-cases"; k = 'back'; s = $null },
                     @{ n = "$Prefix-back-more"; k = 'back'; s = 'back-more' })) {
        if (-not (Test-Path "envs\$($x.n)")) {
            & .\sts2env.ps1 new $x.n -Version v0.114.0 -Lean -ModsFrom $OldMods -Purpose 'Migration measures: old-world Back baselines'
        }
        if ($x.s) { & .\sts2env.ps1 sweep $x.n -Kind $x.k -Set $x.s } else { & .\sts2env.ps1 sweep $x.n -Kind $x.k }
        "$($x.n) exit $LASTEXITCODE $(Get-Date -Format o)" | Add-Content $Log
    }
    "end $(Get-Date -Format o)" | Add-Content $Log
} finally { Pop-Location }
