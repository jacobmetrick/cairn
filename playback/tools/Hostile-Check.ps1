<#
The game test of playback/docs/SAFE-TO-OPEN.md: tapes a stranger could make, opened in the real game, in an sts2-envs
environment of your own (world cairn, not signed in to Steam; it is the environment's profile that is compared).

  powershell -ExecutionPolicy Bypass -File playback\tools\Hostile-Check.ps1 -Env cn-safe -Solo <tape> -Coop <tape>

- Playback.Check hostile makes the copies in the git-ignored tapes\hostile\ (the sources are only read). The forbidden console
  command is the harmless `log Generic VeryDebug`, on each way in.
- 1: the console copies are replayed. None may run the command, and each goes on to the tape's end, as do `plays-` and `modmessage-` (a
  mod's message under no mod's name stops there as any unreadable message of the game's does).
- 2: Run History (headless, --cairn-ui): each `refused-` copy is refused by Import with nothing copied; each `loadfails-` copy is
  imported, its load fails and the game is back in Run History, which says why; then a good tape still imports and replays.
- The account's folder (the mods' own storage aside) is compared before and after, file by file.

Solo: a v0.114 tape of 1.22.0 or later with a RunEnd; Coop: a co-op one.
#>
param(
    [Parameter(Mandatory = $true)][string]$Env,
    [Parameter(Mandatory = $true)][string]$Solo,
    [Parameter(Mandatory = $true)][string]$Coop,
    [string]$Envs = 'C:\Users\jacob\Development\sts2-envs'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'tapes\hostile'
$tool = Join-Path $PSScriptRoot 'Playback.Check\bin\Release\net9.0\Playback.Check.dll'
dotnet build (Join-Path $PSScriptRoot 'Playback.Check\Playback.Check.csproj') -c Release --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Playback.Check build failed' }
foreach ($d in 'solo', 'coop', 'replay') { Remove-Item -Recurse -Force (Join-Path $out $d) -ErrorAction SilentlyContinue }
dotnet $tool hostile $Solo (Join-Path $out 'solo') | Out-Null
dotnet $tool hostile $Coop (Join-Path $out 'coop') | Out-Null
# Only these: an environment keeps the tapes of its last check.
Get-ChildItem (Join-Path $Envs "envs\$Env\tapes") -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
$replay = New-Item -ItemType Directory -Force (Join-Path $out 'replay')
foreach ($d in 'solo', 'coop') {
    Get-ChildItem (Join-Path $out $d) -Filter *.cairn | Where-Object { $_.Name -match '^(hostile-console|plays|modmessage)-' } |
        ForEach-Object { Copy-Item $_.FullName (Join-Path $replay "$d-$($_.Name)") }
}
$good = Join-Path $out 'solo\good.cairn'
Copy-Item $Solo $good -Force

$data = Join-Path $Envs "envs\$Env\host\AppData\Roaming\SlayTheSpire2\default\1"
$sts2 = Join-Path $Envs 'sts2env.ps1'
$fails = New-Object System.Collections.Generic.List[string]
function Run([string[]]$more) {
    $ErrorActionPreference = 'Continue' # the game's warnings on stderr are no failure
    $log = Join-Path $out 'run.log'
    & powershell -NoProfile -ExecutionPolicy Bypass -File $sts2 check $Env @more *> $log
    Get-Content $log -Raw
}
# Every file of the account but the mods' storage and the sound volume sts2env mutes.
function Snapshot {
    $h = @{}
    Get-ChildItem $data -Recurse -File | Where-Object { $_.FullName -notmatch '\\mod_data\\|settings\.save|\\logs\\' } |
        ForEach-Object { $h[$_.FullName.Substring($data.Length)] = (Get-FileHash $_.FullName).Hash }
    $h
}
function Latest([string]$pattern) {
    Get-ChildItem (Join-Path $data 'mod_data') -Recurse -Filter $pattern | Sort-Object LastWriteTime | Select-Object -Last 1
}

# The game hides Run History while there is no run and no tape: one tape is there from the start.
$store = New-Item -ItemType Directory -Force (Join-Path $data 'mod_data\cairnplayback-8a6aec4b9f503a61\data\tapes')
Get-ChildItem $store | Remove-Item
Copy-Item $Solo (Join-Path $store 'first.cairn')
# A launch first, so what the game writes into a new profile by itself is there.
Run @('-PlaybackArgs', '--cairn-ui=open') | Out-Null
$before = Snapshot

$text = Run @($replay.FullName)
if ($text -match 'DevConsole: log') { $fails.Add('the forbidden command ran') }
$lines = Get-Content (Latest 'check-*.txt').FullName -Encoding utf8 | Where-Object { $_ -match '\.cairn at ' }
foreach ($l in $lines) { $c = $l -split "`t"; Write-Host ("  {0}  {1}  {2}" -f $c[0], $c[1], $c[3]) }
foreach ($f in Get-ChildItem $replay -Filter *.cairn) {
    $l = $lines | Where-Object { $_ -match [regex]::Escape($f.Name) } | Select-Object -Last 1
    if (-not $l) { $fails.Add("$($f.Name): no result"); continue }
    $c = $l -split "`t"
    $steps = $c[1] -split '/'
    if ($steps.Count -ne 2 -or $steps[0] -ne $steps[1]) { if ($f.Name -notmatch 'unnamed') { $fails.Add("$($f.Name): stopped at $($c[1])") } }
    if ($f.Name -match 'plays-' -and $c[0] -ne 'clean') { $fails.Add("$($f.Name): $($c[0])") }
    if ($f.Name -match 'console' -and $f.Name -notmatch 'message' -and ($c[0] -ne '1-divergences' -or $c[4] -notmatch 'was not run')) { $fails.Add("$($f.Name): $($c[0]) $($c[4])") }
}
if (($lines -match 'console-message') -and $text -notmatch 'Console command `log Generic VeryDebug` not run') { $fails.Add('the command inside a message was not refused') }

$ui = @('open')
$ui += Get-ChildItem (Join-Path $out 'solo') -Filter 'refused-*.cairn' | ForEach-Object { "importrefused:$($_.FullName)" }
foreach ($f in Get-ChildItem (Join-Path $out 'solo') -Filter 'loadfails-*.cairn') { $ui += "import:$($f.FullName)", "pick:$($f.BaseName)", 'loadfails' }
$ui += "import:$(Join-Path $out 'solo\text-entry.cairn')", 'pick:text-entry', 'page', 'nomarkup:[img', 'nomarkup:[font_size=400'
$ui += "import:$(Join-Path $out 'solo\text-header.cairn')", 'pick:text-header', 'refused', 'nomarkup:[font_size=400'
$ui += "import:$good", 'pick:good', 'replay', 'step', 'step', 'quit'
Run @('-PlaybackArgs', "--cairn-ui=$($ui -join ',')") | Out-Null
$result = Get-Content (Latest 'ui-*.txt').FullName -Encoding utf8
$result | Where-Object { $_ -match 'FAIL|refused in|the page says|UI check' } | ForEach-Object { Write-Host "  $_" }
if (-not ($result -match 'UI check: clean')) { $fails.Add('the Run History script was not clean') }

$after = Snapshot
foreach ($k in @($before.Keys) + @($after.Keys) | Sort-Object -Unique) { if ($before[$k] -ne $after[$k]) { $fails.Add("the profile changed: $k") } }
Write-Host "profile: $($before.Count) files compared"
if ($fails.Count) { $fails | ForEach-Object { Write-Host "FAIL $_" }; exit 1 }
Write-Host 'hostile check: OK'
