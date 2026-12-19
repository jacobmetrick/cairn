<#
Compares the Chinese titles and descriptions on the two Workshop items with the files here, and with -Apply sets them.

  powershell -ExecutionPolicy Bypass -File tools\workshop-text\workshop-text.ps1 [-Mod recorder|playback] [-Apply] [-CheckFiles]

-Mod: only that item. -Apply: CHANGES the public item pages' Chinese text (ask the user first, each time).
-CheckFiles: only the files, without Steam. Steam must be running and signed in as the items' owner (README.md).
#>
param([ValidateSet('recorder', 'playback')][string[]]$Mod = @('recorder', 'playback'), [switch]$Apply, [switch]$CheckFiles)
$ErrorActionPreference = 'Stop'
if ($Apply -and $CheckFiles) { throw '-Apply or -CheckFiles, not both' }
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'src\Cairn.Mods\game-copies.ps1')
$data = Join-Path (Resolve-CompileGame) 'data_sts2_windows_x86_64'
dotnet build (Join-Path $PSScriptRoot 'workshop-text.csproj') -c Release --nologo -v q "-p:GameData=$data" | Out-Host
if ($LASTEXITCODE) { Write-Host 'workshop-text: build failed'; exit 1 }
$what = if ($Apply) { 'apply' } elseif ($CheckFiles) { 'check' } else { 'show' }
# Steam's library writes the account's Steam ID to the error stream: those lines are left out.
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
dotnet (Join-Path $PSScriptRoot 'bin\Release\net9.0\workshop-text.dll') $root $what @Mod 2>&1 |
    ForEach-Object { "$_" } | Where-Object { $_ -match '\S' -and $_ -notmatch 'Steam ?ID|minidump' }
exit $LASTEXITCODE
