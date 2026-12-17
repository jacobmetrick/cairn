<#
Builds Cairn Playback against a copy of the game and writes the mod's folder into OutDir. Never installs into the
real game (sts2-envs TESTING.md 8.1, contract 1; Build-CairnMods.ps1 calls exactly this).

  powershell -ExecutionPolicy Bypass -File playback\build.ps1 -GamePath <sts2-envs builds\v0.114.0> [-OutDir DIR]

- GamePath: a game copy (the folder holding data_sts2_windows_x86_64\sts2.dll). Its game version (major.minor) is taken
  from the folder name (vX.Y.Z) or from -GameVersion; the mod refuses to load on another major.minor.
- OutDir: where the CairnPlayback folder (CairnPlayback.dll, CairnPlayback.json, LICENSE.txt) is written; default
  playback\artifacts.
#>
param(
    [Parameter(Mandatory = $true)][string]$GamePath,
    [string]$OutDir,
    [string]$GameVersion
)
$ErrorActionPreference = 'Stop'
$GamePath = (Resolve-Path $GamePath).Path
if (-not (Test-Path (Join-Path $GamePath 'data_sts2_windows_x86_64\sts2.dll'))) { throw "No data_sts2_windows_x86_64\sts2.dll in $GamePath" }
if (-not $GameVersion) {
    if ((Split-Path $GamePath -Leaf) -match '^v?(\d+\.\d+)(\.\d+)?$') { $GameVersion = $Matches[1] }
    else { throw "Pass -GameVersion (major.minor, for example 0.114): the game folder's name is not vX.Y.Z." }
}
if ($GameVersion -notmatch '^\d+\.\d+$') { $GameVersion = ($GameVersion.TrimStart('v') -split '\.')[0..1] -join '.' }
if (-not $OutDir) { $OutDir = Join-Path $PSScriptRoot 'artifacts' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

$project = Join-Path $PSScriptRoot 'src\CairnPlayback\CairnPlayback.csproj'
$tag = 'v' + $GameVersion.Replace('.', '')
$bin = Join-Path $PSScriptRoot "src\CairnPlayback\bin\$tag\"
$obj = Join-Path $PSScriptRoot "src\CairnPlayback\obj\$tag\"
dotnet build $project -c Release --nologo -v q "-p:Sts2Path=$GamePath" "-p:Sts2GameTarget=$GameVersion" "-p:OutputPath=$bin" "-p:IntermediateOutputPath=$obj"
if ($LASTEXITCODE -ne 0) { throw 'Cairn Playback build failed.' }

$package = Join-Path $OutDir 'CairnPlayback'
New-Item -ItemType Directory -Force $package | Out-Null
Copy-Item (Join-Path $bin 'CairnPlayback.dll') $package -Force
$version = (([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifest = Get-Content (Join-Path $PSScriptRoot 'content\CairnPlayback\CairnPlayback.json') -Raw -Encoding utf8 | ConvertFrom-Json
$manifest.version = $version
$manifest.min_game_version = "$GameVersion.0"
[IO.File]::WriteAllText((Join-Path $package 'CairnPlayback.json'), ($manifest | ConvertTo-Json -Depth 5) + "`n", (New-Object Text.UTF8Encoding $false))
Copy-Item (Join-Path $PSScriptRoot '..\LICENSE') (Join-Path $package 'LICENSE.txt') -Force
Write-Host "Cairn Playback $($manifest.version) for game $GameVersion -> $package"
