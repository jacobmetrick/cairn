# One env of rerecord-route-a.ps1: made afresh (-World dual: the old Playback, the new Recorder, any Workshop mods the
# tapes need), then one headless, muted check launch per tape, noting the .cairn files each launch adds. Writes one
# map row per .cairn (or per tape that made none) to -Rows: sha256, file, group, .cairn path, primary, bytes, old check.
param(
    [Parameter(Mandatory)][string]$Group,
    [Parameter(Mandatory)][string]$Plan,      # JSON: the tapes of this env (route_a.py plan entries)
    [Parameter(Mandatory)][string]$Sts2Envs,
    [Parameter(Mandatory)][string]$OldMods,
    [Parameter(Mandatory)][string]$RecorderMods,
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory)][string]$Rows
)
$ErrorActionPreference = 'Stop'
Set-Location $Sts2Envs
$tapes = @((Get-Content $Plan -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object { $_ })
$workshop = @($tapes[0].workshop | Where-Object { $_ })
$out = New-Object System.Collections.Generic.List[string]
if (Test-Path "envs\$Name") { & .\sts2env.ps1 remove $Name }
& .\sts2env.ps1 new $Name -World dual -Version v0.114.0 -Lean -Spirebird none -ModsFrom $OldMods -CairnMods $RecorderMods -Purpose 'Route-A dual-run re-record (cairn tools\migration-measures\rerecord-route-a.ps1)'
$mods = "envs\$Name\game\mods"
foreach ($w in $workshop) {
    $src = Join-Path $Sts2Envs "mod-builds\workshop\$w"
    $id = (Get-ChildItem $src -Filter *.json | Where-Object { $_.BaseName -notlike '*Compatibility*' } | Select-Object -First 1).BaseName
    robocopy $src (Join-Path $mods $id) /MIR /NFL /NDL /NP /R:1 /W:1 | Out-Null
    Write-Host "installed $w as mods\$id"
    if ($id -eq 'HextechRunes') {
        # Its telemetry posts run results unless turned off (sts2-envs mod-builds\workshop\README-workshop.txt).
        foreach ($seat in 'host', 'joiner') {
            $d = "envs\$Name\$seat\AppData\Roaming\SlayTheSpire2\HextechRunes"
            New-Item -ItemType Directory -Force $d | Out-Null
            Set-Content "$d\telemetry_config.json" '{ "enabled": false, "endpoint": "" }' -Encoding ascii
        }
    }
}
$global:LASTEXITCODE = 0
$envTapes = "envs\$Name\tapes"
$results = "envs\$Name\results\game"
function Get-Cairns { @(Get-ChildItem "envs\$Name" -Recurse -Filter *.cairn -File -ErrorAction SilentlyContinue | Where-Object FullName -like '*mod_data*') }
foreach ($t in $tapes) {
    Get-ChildItem $envTapes -File -ErrorAction SilentlyContinue | Remove-Item
    Copy-Item $t.path $envTapes
    $beforeC = @(Get-Cairns | ForEach-Object FullName)
    $beforeR = @(Get-ChildItem $results -File -ErrorAction SilentlyContinue | ForEach-Object FullName)
    Write-Host "== $($t.file) $(Get-Date -Format o)"
    & .\sts2env.ps1 check $Name -NoSim
    $newR = @(Get-ChildItem $results -Filter 'check-*.txt' -File -ErrorAction SilentlyContinue | Where-Object { $beforeR -notcontains $_.FullName })
    $lines = @($newR | ForEach-Object { Get-Content $_.FullName -Encoding UTF8 } |
        Where-Object { ($_ -split "`t").Count -ge 4 -and $_ -notlike "result`t*" } |
        ForEach-Object { $f = $_ -split "`t"; "$($f[0]) $($f[1])" + $(if ($f.Count -gt 4 -and $f[4]) { " ($($f[4]))" } else { '' }) })
    $old = if ($lines) { $lines -join '; ' } else { 'no result' }
    $newC = @(Get-Cairns | Where-Object { $beforeC -notcontains $_.FullName } | Sort-Object Name)
    # A stall relaunch replays the tape again from the start: the first launch's tapes are cut short. The check writes
    # one line per seat it replayed, so the last that many tapes (names carry the start time) are the finished run's
    # (UKZK8EKNGQ67_joiner_inprogress, 2026-12-11: three tapes for two seats, the first one cut at floor 8).
    if ($lines.Count -gt 0 -and $newC.Count -gt $lines.Count) {
        Write-Host "  $($newC.Count) tapes for $($lines.Count) seat replay(s): a relaunch; keeping the last $($lines.Count)"
        $newC = @($newC | Select-Object -Last $lines.Count)
    }
    if (-not $newC) { $out.Add("$($t.sha256)`t$($t.file)`t$Group`t`t1`t`t$old") }
    $i = 0
    foreach ($c in $newC) {
        $i++
        $out.Add("$($t.sha256)`t$($t.file)`t$Group`t$($c.FullName)`t$(if ($i -eq 1) { 1 } else { 0 })`t`t$old")
    }
    [IO.File]::WriteAllLines($Rows, [string[]]$out, (New-Object Text.UTF8Encoding $false))
}
Write-Host "done $(Get-Date -Format o)"
