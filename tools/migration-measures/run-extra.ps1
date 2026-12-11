# Old-world replay baseline for the v0.114.0 tapes the regression manifest does not replay (and the two it replayed
# worse on solomon), with the old Playback, headless and muted. Its check files feed inventory.py (old_replay).
# Run by measures.ps1 -Measure extra; Workshop mods come from sts2-envs mod-builds\workshop.
param(
    [Parameter(Mandatory)][string]$OldMods,   # a folder of the old mods' builds
    [Parameter(Mandatory)][string]$Tapes,     # this repository's tapes\
    [Parameter(Mandatory)][string]$Sts2Envs,
    [string]$Prefix = 'mm',
    [string]$Log
)
$ErrorActionPreference = 'Continue'
if (-not $Log) { $Log = Join-Path ([IO.Path]::GetTempPath()) "mm-extra-runs.txt" }
$plain = @('old-playback-tapes\4G3Q4R4AM4TA_20261127T203248Z_abandoned.spgn', 'old-playback-tapes\XR89EH8MLT1J_20261127T194430Z_abandoned.spgn',
           'old-playback-tapes\5GA605Z88E8V_20261130T093816Z_defeat.spgn', 'old-recorder-tapes\runB2\9G3VEMF03ZAB_20261130T094021Z_abandoned.spgn',
           'synthetic-tapes\9LJM56441HVB_20261209T213640Z_defeat.spgn') | ForEach-Object { Join-Path $Tapes $_ }
$hex = @('old-playback-tapes\e13-live\BC4CTTQ7JP0D_20261204T033750Z_abandoned.spgn', 'old-playback-tapes\e13-live\VNGF00HFLNW3_20261204T032656Z_abandoned.spgn') |
    ForEach-Object { Join-Path $Tapes $_ }
$aa = @(Join-Path $Tapes 'played-tapes\9CA8VNJCMAEZ_FOOL_Standard_1_v0_114_0_inprogress.spgn')
# A copy of the old mods with one kept Workshop mod added (the mod folders a tape recorded with).
function New-ModsWith([string]$suffix, [string]$workshop, [string]$as) {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ("mm-mods-" + (Split-Path $OldMods -Leaf) + "-$suffix")
    if (-not (Test-Path $dir)) {
        Copy-Item $OldMods $dir -Recurse
        Copy-Item (Join-Path $Sts2Envs "mod-builds\workshop\$workshop") (Join-Path $dir $as) -Recurse
    }
    $dir
}
$aaMods = New-ModsWith 'autoanthony' 'AutoAnthony-0.3.179' 'AutoAnthony'
$hexMods = New-ModsWith 'hextech' 'HextechRunes-0.10.3' 'HextechRunes'
Push-Location $Sts2Envs
try {
    "start $(Get-Date -Format o)" | Add-Content $Log
    foreach ($x in @(@{ n = "$Prefix-extra"; t = $plain; m = $OldMods }, @{ n = "$Prefix-extra-hex"; t = $hex; m = $hexMods },
                     @{ n = "$Prefix-extra-aa"; t = $aa; m = $aaMods })) {
        if (-not (Test-Path "envs\$($x.n)")) {
            & .\sts2env.ps1 new $x.n -Version v0.114.0 -Lean -ModsFrom $x.m -Tape ($x.t -join ';') -Purpose 'Migration measures: old-world replay baseline of tapes outside the regression manifest'
        }
        if ($x.n -like '*-extra-hex') {
            # ARAM: Mayhem posts run results unless its telemetry is off (sts2-envs mod-builds\workshop\README-workshop.txt).
            foreach ($seat in 'host', 'joiner') {
                $d = "envs\$($x.n)\$seat\AppData\Roaming\SlayTheSpire2\HextechRunes"
                New-Item -ItemType Directory -Force $d | Out-Null
                Set-Content "$d\telemetry_config.json" '{ "enabled": false, "endpoint": "" }' -Encoding ascii
            }
        }
        & .\sts2env.ps1 check $x.n -NoSim
        "$($x.n) exit $LASTEXITCODE $(Get-Date -Format o)" | Add-Content $Log
    }
    "end $(Get-Date -Format o)" | Add-Content $Log
} finally { Pop-Location }
