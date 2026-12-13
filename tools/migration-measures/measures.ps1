<#
The one command for the migration measures (design 12.1): regenerates the tables of docs\MIGRATION-MEASURES.md and
docs\SCENARIO-INVENTORY.md from the data kept in git.

  powershell -ExecutionPolicy Bypass -File tools\migration-measures\measures.ps1            # regenerate the tables
  powershell -ExecutionPolicy Bypass -File tools\migration-measures\measures.ps1 -Check     # fail if a doc is stale

The data: docs\scenario-inventory.tsv (one row per tape) and docs\measures\*.tsv (seek and Back results; the new
world's own results go there as new-*.tsv, see README.md). Each generated table sits between
<!-- generated: NAME --> and <!-- /generated: NAME --> in its doc; the prose around it is written by hand.

Remaking the data itself takes the git-ignored tapes and hours of game runs, so it is opt-in:

  -Measure seek,back,extra -OldMods DIR   run the old world's measurements in sts2-envs envs (run-*.ps1), headless
                                          and muted, then parse them into docs\measures. OldMods: a folder of the old
                                          mods built from cairn-old-spgn at its frozen commit (README.md).
  -Inventory                              rebuild docs\scenario-inventory.tsv from tapes\ (inventory.py; needs
                                          -SpgnInfo and -SolomonReplays, and reads the extra checks' results).
  -Measure newseek|newreplay|newback      the new Playback's measures in -World cairn envs (README.md); newback runs
                                          new-back-cases.tsv (run-new-back.ps1) into docs\measures\new-back.tsv.

Python runs through uv (uv run --no-project python -I), as in sts2-envs.
#>
param(
    [switch]$Check,
    [ValidateSet('seek', 'back', 'extra', 'newseek', 'newreplay', 'newback')][string[]]$Measure = @(),
    [string]$OldMods,
    [switch]$Inventory,
    [string]$Tapes,
    [string]$SpgnInfo,
    [string]$SolomonReplays,
    [string]$Manifest,
    [string]$Sts2Envs,
    [string]$Prefix = 'mm',
    # -Measure newseek, newreplay: the .cairn tapes to seek in or replay (default tapes\playback) and a folder with the new CairnPlayback
    # build (default: built from this checkout by playback\build.ps1 against sts2-envs builds\v0.114.0).
    [string]$NewTapes,
    [string]$NewMods,
    # -Measure newreplay: regenerate the tables even when a replay is not clean (the command still exits 1 then).
    [switch]$KeepGoing,
    # -Measure newreplay: replay each tape from its start only, no seeks to floors 19, 30 and 46 (no from_ columns then).
    [switch]$NoSeek
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Split-Path (Split-Path $here -Parent) -Parent
$docs = Join-Path $repo 'docs'
$data = Join-Path $docs 'measures'
if (-not $Tapes) { $Tapes = Join-Path $repo 'tapes' }
if (-not $Sts2Envs) {
    # Development\sts2-envs beside the main checkout (this may be a worktree under .claude\worktrees).
    $main = (git -C $repo rev-parse --path-format=absolute --git-common-dir).Trim()
    $Sts2Envs = Join-Path (Split-Path (Split-Path $main -Parent) -Parent) 'sts2-envs'
}
if (-not $Manifest) { $Manifest = Join-Path $Sts2Envs 'regression\manifest.json' }

function Invoke-Py {
    & uv run --no-project python -I @args
    if ($LASTEXITCODE) { throw "python $($args[0]) failed ($LASTEXITCODE)" }
}

if ($Measure) {
    if ($Check) { throw '-Check regenerates nothing; run -Measure without it.' }
    $envs = Join-Path $Sts2Envs 'envs'
}
if ($Measure | Where-Object { $_ -like 'new*' }) {
    # The new world's Playback, built from this checkout unless -NewMods names a build.
    if (-not $NewTapes) { $NewTapes = Join-Path $Tapes 'playback' }
    if (-not $NewMods) {
        $NewMods = Join-Path ([IO.Path]::GetTempPath()) "cairn-newseek-mods-$PID"
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'playback\build.ps1') -GamePath (Join-Path $Sts2Envs 'builds\v0.114.0') -OutDir $NewMods
        if ($LASTEXITCODE) { throw 'playback\build.ps1 failed' }
    }
}
if ('newseek' -in $Measure) {
    # The new Playback's checkpoint seek in a -World cairn env (run-new-seek.ps1).
    & (Join-Path $here 'run-new-seek.ps1') -Mods $NewMods -Tapes $NewTapes -Sts2Envs $Sts2Envs -Name "cn-$Prefix-seek"
    Invoke-Py (Join-Path $here 'parse_new_seek.py') (Join-Path $envs "cn-$Prefix-seek") (Join-Path $data 'new-seek.tsv')
}
if ('newreplay' -in $Measure) {
    # The new Playback's replays, from the start and from seeks at floors 19, 30 and 46 (run-new-replay.ps1).
    # rerecord-route-a.ps1's map says which old tape each .cairn re-records (several route-A tapes share a seed) and
    # which kept Workshop mods it needs: the tapes of each mod set replay in an env of their own (cn-PREFIX-replay-wN).
    # A co-op run's other seats (the map's rows with primary 0, in NewTapes\extra) replay too: every seat's tape.
    $map = Join-Path $NewTapes 'rerecord-map.tsv'
    $sets = [ordered]@{ '' = @(Get-ChildItem $NewTapes -Filter *.cairn | ForEach-Object FullName) }
    if (Test-Path $map) {
        $rowsM = @(Import-Csv $map -Delimiter "`t" | Where-Object { $_.tape })
        if ($rowsM -and ($rowsM[0].PSObject.Properties.Name -contains 'workshop')) {
            $sets = [ordered]@{}
            foreach ($r in $rowsM) {
                $f = if ($r.primary -eq '1') { Join-Path $NewTapes "$($r.tape).cairn" } else { Join-Path $NewTapes "extra\$($r.tape).cairn" }
                if (-not (Test-Path $f)) { continue }
                if (-not $sets.Contains($r.workshop)) { $sets[$r.workshop] = @() }
                $sets[$r.workshop] += $f
            }
        }
    }
    $replayEnvs = @(); $i = 0
    foreach ($ws in $sets.Keys) {
        $name = if ($ws) { $i++; "cn-$Prefix-replay-w$i" } else { "cn-$Prefix-replay" }
        $stage = Join-Path ([IO.Path]::GetTempPath()) "cairn-newreplay-$PID-$name"
        New-Item -ItemType Directory -Force $stage | Out-Null
        foreach ($f in $sets[$ws]) { Copy-Item $f $stage; if (Test-Path "$f.tail") { Copy-Item "$f.tail" $stage } }
        Write-Host "$name`: $($sets[$ws].Count) tape(s)$(if ($ws) { ' with ' + $ws })"
        & (Join-Path $here 'run-new-replay.ps1') -Mods $NewMods -Tapes $stage -Sts2Envs $Sts2Envs -Name $name -Workshop @($ws -split ';') -Seeks $(if ($NoSeek) { '' } else { '19,30,46' })
        Remove-Item -Recurse -Force $stage
        $replayEnvs += Join-Path $envs $name
    }
    $pa = @((Join-Path $here 'parse_new_replay.py'), ($replayEnvs -join ';'), (Join-Path $docs 'scenario-inventory.tsv'), (Join-Path $data 'new-replay.tsv'))
    if (Test-Path $map) { $pa += @('--map', $map) }
    if ($KeepGoing) {
        & uv run --no-project python -I @pa
        $notClean = $LASTEXITCODE
    } else {
        Invoke-Py @pa
    }
}
if ('newback' -in $Measure) {
    # The new Playback's Back sweep (run-new-back.ps1, cases in new-back-cases.tsv): solo cases timed in cn-PREFIX-back,
    # co-op cases checked in cn-PREFIX-back-coop. The route-A re-records: NewTapes, else tapes\rra when there is no tapes\playback.
    $backTapes = if ($NewTapes -and (Test-Path $NewTapes)) { $NewTapes } elseif (Test-Path (Join-Path $Tapes 'rra')) { Join-Path $Tapes 'rra' } else { $NewTapes }
    & (Join-Path $here 'run-new-back.ps1') -Mods $NewMods -Tapes $backTapes -Sts2Envs $Sts2Envs -Name "cn-$Prefix-back"
    $backClean = $LASTEXITCODE
    Invoke-Py (Join-Path $here 'parse_new_back.py') (Join-Path $envs "cn-$Prefix-back") (Join-Path $data 'new-back.tsv')
    if ($backClean -and -not $KeepGoing) { throw 'a Back case was not clean (run-new-back.ps1); -KeepGoing regenerates the tables anyway' }
}
if ($Measure | Where-Object { $_ -notlike 'new*' }) {
    if (-not $OldMods -or -not (Test-Path $OldMods)) { throw '-Measure seek, back or extra needs -OldMods: a folder of the old mods built from cairn-old-spgn (README.md).' }
    if ('seek' -in $Measure) {
        & (Join-Path $here 'run-seek.ps1') -OldMods $OldMods -Tapes $Tapes -Sts2Envs $Sts2Envs -Name "$Prefix-seek"
        Invoke-Py (Join-Path $here 'parse_seek.py') (Join-Path $envs "$Prefix-seek") (Join-Path $data 'old-seek.tsv')
    }
    if ('back' -in $Measure) {
        & (Join-Path $here 'run-back.ps1') -OldMods $OldMods -Sts2Envs $Sts2Envs -Prefix $Prefix
        Invoke-Py (Join-Path $here 'parse_back.py') (Join-Path $envs "$Prefix-back-step") (Join-Path $envs "$Prefix-back-cases") (Join-Path $envs "$Prefix-back-more") $data
    }
    if ('extra' -in $Measure) {
        & (Join-Path $here 'run-extra.ps1') -OldMods $OldMods -Tapes $Tapes -Sts2Envs $Sts2Envs -Prefix $Prefix
        if (-not $Inventory) { Write-Warning 'The extra checks feed the inventory: add -Inventory to fold them into scenario-inventory.tsv.' }
    }
}

if ($Inventory) {
    if ($Check) { throw '-Check regenerates nothing; run -Inventory without it.' }
    foreach ($p in @($Tapes, $SpgnInfo, $SolomonReplays, $Manifest)) {
        if (-not $p -or -not (Test-Path $p)) { throw "-Inventory needs -Tapes, -SpgnInfo, -SolomonReplays and -Manifest; missing: $p" }
    }
    $extra = @(Get-ChildItem (Join-Path $Sts2Envs 'envs') -Directory -Filter "$Prefix-extra*" -ErrorAction SilentlyContinue |
        ForEach-Object { Get-ChildItem (Join-Path $_.FullName 'results\game') -Filter 'check-*.txt' -ErrorAction SilentlyContinue } |
        ForEach-Object FullName)
    Invoke-Py (Join-Path $here 'inventory.py') $Tapes $Manifest $SolomonReplays $SpgnInfo (Join-Path $docs 'scenario-inventory.tsv') @extra
}

$tables = Join-Path ([IO.Path]::GetTempPath()) "cairn-measures-$PID"
try {
    Invoke-Py (Join-Path $here 'tables.py') (Join-Path $docs 'scenario-inventory.tsv') $data $tables | Out-Null
    $m = if (Test-Path $Manifest) { $Manifest } else { '-' }   # '-': none (an empty argument is dropped by PowerShell 5.1)
    $fillArgs = @((Join-Path $here 'fill.py'), $tables, $m, $docs)
    if ($Check) { $fillArgs += '--check' }
    & uv run --no-project python -I @fillArgs
    $code = $LASTEXITCODE
} finally {
    Remove-Item -Recurse -Force $tables -ErrorAction SilentlyContinue
}
if ($notClean -and -not $code) { Write-Warning 'Tables regenerated; some new replays are not clean (above).'; exit 1 }
if ($code) {
    if ($Check) { Write-Host 'Run tools\migration-measures\measures.ps1 to regenerate them, and commit the result.' }
    exit $code
}
