<#
Compares the Chinese titles and descriptions on the two Workshop items with the files here, and with -Apply sets them.

  powershell -ExecutionPolicy Bypass -File tools\workshop-text\workshop-text.ps1 [-Mod recorder|playback|sync|history] [-Apply [-English] | -Verify | -CheckFiles | -Reviewed | -Video ID]

-Mod: only that item. -Apply: CHANGES the public item pages' Chinese text (ask the user first, each time).
-English: with -Apply, the English title (workshop.json) and description.txt too.
-Verify: exit code 1 unless Steam holds both languages as the files here. -CheckFiles: only the files, without Steam.
-Video: ADDS the YouTube video with this ID to the item pages' pictures (ask the user first, each time).
-Reviewed: records that the Chinese was read against today's description.txt and updated; -CheckFiles fails until then. Steam must be running and signed in as the items' owner (README.md).
#>
param([ValidateSet('recorder', 'playback', 'sync', 'history')][string[]]$Mod, [switch]$Apply, [switch]$English, [switch]$Verify, [switch]$CheckFiles, [switch]$Reviewed, [ValidatePattern('^[\w-]{11}$')][string]$Video)
$ErrorActionPreference = 'Stop'
if (@($Apply, $Verify, $CheckFiles, $Reviewed, $Video | Where-Object { $_ }).Count -gt 1) { throw 'one of -Apply, -Verify, -CheckFiles, -Reviewed and -Video' }
if ($English -and -not $Apply) { throw '-English goes with -Apply' }
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
# An item has its number (mod_id.txt) only after its first upload. Its texts can be checked before.
if (-not $Mod) { $Mod = @('recorder', 'playback', 'sync', 'history' | Where-Object { Test-Path (Join-Path $root "$_\workshop\$(if ($CheckFiles -or $Reviewed) { 'description.txt' } else { 'mod_id.txt' })") }) }
. (Join-Path $root 'src\Cairn.Mods\game-copies.ps1')
$data = Join-Path (Resolve-CompileGame) 'data_sts2_windows_x86_64'
dotnet build (Join-Path $PSScriptRoot 'workshop-text.csproj') -c Release --nologo -v q "-p:GameData=$data" | Out-Host
if ($LASTEXITCODE) { Write-Host 'workshop-text: build failed'; exit 1 }
$what = if ($Video) { "video=$Video" } elseif ($Apply -and $English) { 'apply-both' } elseif ($Apply) { 'apply' } elseif ($Verify) { 'verify' } elseif ($CheckFiles) { 'check' } elseif ($Reviewed) { 'reviewed' } else { 'show' }
# Steam's library writes the account's Steam ID to the error stream: those lines are left out.
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
dotnet (Join-Path $PSScriptRoot 'bin\Release\net9.0\workshop-text.dll') $root $what @Mod 2>&1 |
    ForEach-Object { "$_" } | Where-Object { $_ -match '\S' -and $_ -notmatch 'Steam ?ID|minidump' }
exit $LASTEXITCODE
