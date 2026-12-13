<#
The route-A re-record of design 12.2, end to end, in one command: every route-A tape of docs\scenario-inventory.tsv
replayed by the old Cairn Playback in sts2-envs `-World dual` envs (headless, muted) while the new Cairn Recorder
records it as .cairn; then every .cairn replayed by the new Playback (measures.ps1 -Measure newreplay) and the tables
regenerated, with the re-records and their sizes (docs\measures\new-rerecord.tsv) and the gap list (docs\NEW-WORLD-GAPS.md).

  powershell -ExecutionPolicy Bypass -File tools\migration-measures\rerecord-route-a.ps1

Rerun it after a Recorder or Playback change: the mods are built from this checkout each time (recorder\build.ps1 and
playback\build.ps1 against sts2-envs builds\v0.114.0, unless -RecorderMods / -NewMods name builds) and every env of
the run is made afresh.

The old tapes are the git-ignored copies in the main checkout's tapes\ (found by name, checked by sha256); the
.cairn tapes go to tapes\playback\ there (git-ignored), with rerecord-map.tsv saying which old tape each came from
and how the old Playback's replay of it went. One game launch per tape, so each .cairn is known by its source. Envs:
one per Workshop mod set (the kept mods of sts2-envs mod-builds\workshop added to its mods folder) and -Parallel envs
for the tapes without mods, at most -Parallel running at once.
#>
param(
    [string]$Tapes,          # default: the main checkout's tapes\
    [string]$Out,            # default: <Tapes>\playback
    [string]$Sts2Envs,
    [string]$OldMods,        # default: sts2-envs mod-builds\loader-l865-p0.9.115-v0.114.0 (old Playback 0.9.115)
    [string]$RecorderMods,   # a folder holding a CairnRecorder build; default: built from this checkout
    [string]$NewMods,        # a folder holding a CairnPlayback build; default: built from this checkout
    [string]$Prefix = 'cn-rra',
    [string]$ReplayPrefix = 'mm',  # the new Playback's replay envs: cn-<ReplayPrefix>-replay... (measures.ps1 -Prefix)
    [int]$Parallel = 3,
    [string]$Only,           # comma-separated seeds or sha256 prefixes: re-record just those (the map keeps the rest)
    [switch]$SkipRecord,     # replay and regenerate from what is in Out already
    [switch]$SkipReplay      # re-record only
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Split-Path (Split-Path $here -Parent) -Parent
$mainRepo = Split-Path ((git -C $repo rev-parse --path-format=absolute --git-common-dir).Trim()) -Parent
if (-not $Tapes) { $Tapes = Join-Path $mainRepo 'tapes' }
if (-not $Out) { $Out = Join-Path $Tapes 'playback' }
if (-not $Sts2Envs) { $Sts2Envs = Join-Path (Split-Path $mainRepo -Parent) 'sts2-envs' }
$oldModsGiven = [bool]$OldMods
if (-not $OldMods) { $OldMods = Join-Path $Sts2Envs 'mod-builds\loader-l865-p0.9.115-v0.114.0' }
# Seeds the default old Playback can't re-record faithfully, with the old build that can (in sts2-envs). Their tapes get
# an env of their own (group <group>o<n>). A given -OldMods still applies to every tape.
$oldModsBySeed = @{
    # 0.9.115 never hands the joiner's two mod net messages to the Recorder; 0.9.120 does (through a NetMessageBus)
    'D206P7HKQDH4' = 'mod-builds\cn-last6-p0.9.120-v0.114.0'
}
$game = Join-Path $Sts2Envs 'builds\v0.114.0'
$inv = Join-Path $repo 'docs\scenario-inventory.tsv'
$mapFile = Join-Path $Out 'rerecord-map.tsv'
$mapHead = "sha256`tfile`tgroup`ttape`tprimary`tbytes`told_check`tworkshop"

function Invoke-Py {
    & uv run --no-project python -I @args
    if ($LASTEXITCODE) { throw "python $($args[0]) failed ($LASTEXITCODE)" }
}

if (-not $SkipRecord) {
    if (-not $RecorderMods) {
        $RecorderMods = Join-Path ([IO.Path]::GetTempPath()) "cairn-rra-recorder-$PID"
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'recorder\build.ps1') -GamePath $game -OutDir $RecorderMods
        if ($LASTEXITCODE) { throw 'recorder\build.ps1 failed' }
    }
    $planJson = & uv run --no-project python -I (Join-Path $here 'route_a.py') plan $inv $Tapes (Join-Path $Sts2Envs 'regression\manifest.json') $Parallel $Only
    if ($LASTEXITCODE) { throw 'route_a.py plan failed: a route-A tape was not found (see above)' }
    # PowerShell 5.1 passes a JSON array on as one object: enumerate it.
    $plan = @((($planJson -join "`n") | ConvertFrom-Json) | ForEach-Object { $_ })
    Write-Host "$($plan.Count) route-A tape(s) to re-record, recorder from $RecorderMods"
    New-Item -ItemType Directory -Force $Out, (Join-Path $Out 'extra') | Out-Null
    if (-not $Only) {
        Get-ChildItem $Out -File | Remove-Item
        Get-ChildItem (Join-Path $Out 'extra') -File | Remove-Item
    }
    $work = Join-Path ([IO.Path]::GetTempPath()) "cairn-rra-$PID"
    New-Item -ItemType Directory -Force $work | Out-Null

    # One child PowerShell per env (rerecord-env.ps1), at most -Parallel at once.
    if (-not $oldModsGiven) {
        foreach ($t in $plan) {
            # A short tag per build (o1, o2, ...) keeps the env names plain.
            if ($oldModsBySeed.ContainsKey($t.seed)) {
                $builds = @($oldModsBySeed.Values | Sort-Object -Unique)
                $t.group = "$($t.group)o$([array]::IndexOf($builds, $oldModsBySeed[$t.seed]) + 1)"
            }
        }
    }
    $groups = @($plan | Group-Object { $_.group })
    $procs = @()
    foreach ($g in $groups) {
        while (@($procs | Where-Object { -not $_.P.HasExited }).Count -ge $Parallel) { Start-Sleep 10 }
        $ws = @($g.Group[0].workshop | Where-Object { $_ })
        $envOld = $OldMods
        if (-not $oldModsGiven -and $oldModsBySeed.ContainsKey($g.Group[0].seed)) {
            $envOld = Join-Path $Sts2Envs $oldModsBySeed[$g.Group[0].seed]
            Write-Host "$($g.Name): old Playback from $envOld (its seed needs that build)"
        }
        $gp = Join-Path $work "$($g.Name).json"
        ConvertTo-Json @($g.Group) -Depth 4 | Set-Content $gp -Encoding UTF8
        $log = Join-Path $work "$($g.Name).log"
        Write-Host "start $($g.Name): $($g.Count) tape(s)$(if ($ws) { ' with ' + ($ws -join ', ') }); log $log"
        $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"' + (Join-Path $here 'rerecord-env.ps1') + '"'), '-Group', $g.Name,
               '-Plan', "`"$gp`"", '-Sts2Envs', "`"$Sts2Envs`"", '-OldMods', "`"$envOld`"", '-RecorderMods', "`"$RecorderMods`"",
               '-Name', "$Prefix-$($g.Name)", '-Rows', ('"' + (Join-Path $work "$($g.Name).rows") + '"'))
        $p = Start-Process powershell -ArgumentList $a -PassThru -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError "$log.err"
        $null = $p.Handle   # keeps the exit code readable after the process ends
        $procs += [pscustomobject]@{ Name = $g.Name; P = $p }
    }
    foreach ($x in $procs) { $x.P.WaitForExit() }
    $allRows = @()
    foreach ($x in $procs) {
        $rf = Join-Path $work "$($x.Name).rows"
        $r = if (Test-Path $rf) { @(Get-Content $rf -Encoding UTF8 | Where-Object { $_ }) } else { @() }
        Write-Host "$($x.Name): exit $($x.P.ExitCode), $($r.Count) row(s)"
        $allRows += $r
    }

    # Copy the tapes once every launch is over (a tape closed by the game's quit is repacked at its env's next launch:
    # the last of each env may stay unrepacked), primary ones to Out, a co-op tape's other seats to Out\extra.
    $keep = @()
    if ($Only -and (Test-Path $mapFile)) {
        $redone = @($allRows | ForEach-Object { ($_ -split "`t")[0] })
        $keep = @(Get-Content $mapFile -Encoding UTF8 | Select-Object -Skip 1 | Where-Object { $redone -notcontains ($_ -split "`t")[0] })
    }
    $wsOf = @{}
    foreach ($g in $groups) { $wsOf[$g.Name] = (@($g.Group[0].workshop | Where-Object { $_ }) -join ';') }
    # A tape's name is its seed, character, mode and start time in seconds, so two envs that start the same seed in the
    # same second (9LJM56441HVB's victory and defeat tapes in rra18) record two tapes of one name, and the second copy
    # took the first's place. Such a name gets the old tape's sha256 prefix (4 hex digits), in the folder and in the map,
    # the name cut to 55 characters so Playback's copy tapes/NAME.cairn.tail fits the game's 72 (an 8-digit prefix on
    # 9LJM56441HVB's defeat tape in rra19 made Playback refuse it).
    $used = @{}
    foreach ($k in $keep) { $used[($k -split "`t")[3]] = $true }
    $final = foreach ($r in $allRows) {
        $f = @($r -split "`t") + @($wsOf[($r -split "`t")[2]])
        if ($f[3]) {
            $src = Get-Item $f[3]
            $dest = if ($f[4] -eq '1') { $Out } else { Join-Path $Out 'extra' }
            $name = $src.BaseName
            if ($used.ContainsKey($name)) {
                $sfx = "-$($f[0].Substring(0, [Math]::Min(4, $f[0].Length)))"
                $name = $name.Substring(0, [Math]::Min($name.Length, 55 - $sfx.Length)) + $sfx
                Write-Host "two re-records named $($src.BaseName): the one of $($f[1]) is $name"
            }
            $used[$name] = $true
            Copy-Item $src.FullName (Join-Path $dest "$name.cairn") -Force
            if (Test-Path "$($src.FullName).tail") { Copy-Item "$($src.FullName).tail" (Join-Path $dest "$name.cairn.tail") -Force }
            $f[3] = $name; $f[5] = $src.Length
        }
        $f -join "`t"
    }
    [IO.File]::WriteAllLines($mapFile, [string[]](@($mapHead) + $keep + @($final)), (New-Object Text.UTF8Encoding $false))
    Write-Host "map: $mapFile"
}

if (-not $SkipReplay) {
    # The new Playback replays every .cairn, a co-op run's every seat (from the start and from floors 19, 30, 46); measures.ps1 writes
    # new-replay.tsv by the map and regenerates the tables, also when some replays are not clean (it then exits 1).
    Invoke-Py (Join-Path $here 'route_a.py') rerecord $mapFile $inv (Join-Path $repo 'docs\measures\new-rerecord.tsv')
    # Where the old Playback reloaded at a resume in the dual run (the .cairn's counters restart there): from its logs.
    $dual = @(Get-ChildItem (Join-Path $Sts2Envs 'envs') -Directory -Filter "$Prefix-*" | Where-Object Name -notlike "*-replay*" | ForEach-Object FullName) -join ';'
    if ($dual) { Invoke-Py (Join-Path $here 'old_resume_reloads.py') $dual (Join-Path $repo 'docs\measures\old-resume-reloads.tsv') }
    $m = @{ Measure = 'newreplay'; NewTapes = $Out; Sts2Envs = $Sts2Envs; KeepGoing = $true; Prefix = $ReplayPrefix }
    if ($NewMods) { $m.NewMods = $NewMods }
    & (Join-Path $here 'measures.ps1') @m
    exit $LASTEXITCODE
}
