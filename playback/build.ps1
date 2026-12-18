<#
Builds Cairn Playback and writes the mod's folder into OutDir: one build for every game version the mods support
(src\Cairn.Mods\Cairn.Mods.props, CairnGameLines), compiled against the newest. Never installs into the real game
(sts2-envs TESTING.md 8.1, contract 1; Build-CairnMods.ps1 calls exactly this).

  powershell -ExecutionPolicy Bypass -File playback\build.ps1 [-GamePath <a game copy in sts2-envs\builds>] [-OutDir DIR]

- GamePath: where to look for the newest version's copy: that copy itself, or any copy beside it. Default: sts2-envs\builds
  beside the checkout.
- OutDir: where the CairnPlayback folder (CairnPlayback.dll, CairnPlayback.json, LICENSE.txt) is written; default
  playback\artifacts.
#>
param([string]$GamePath, [string]$OutDir)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\src\Cairn.Mods\game-copies.ps1')
$lines = Get-CairnGameLines
$GamePath = Resolve-CompileGame $GamePath
if (-not $OutDir) { $OutDir = Join-Path $PSScriptRoot 'artifacts' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

$project = Join-Path $PSScriptRoot 'src\CairnPlayback\CairnPlayback.csproj'
$tag = 'v' + $lines[-1].Replace('.', '')
$bin = Join-Path $PSScriptRoot "src\CairnPlayback\bin\$tag\"
$obj = Join-Path $PSScriptRoot "src\CairnPlayback\obj\$tag\"
dotnet build $project -c Release --nologo -v q "-p:Sts2Path=$GamePath" "-p:OutputPath=$bin" "-p:IntermediateOutputPath=$obj"
if ($LASTEXITCODE -ne 0) { throw 'Cairn Playback build failed.' }

$package = Join-Path $OutDir 'CairnPlayback'
New-Item -ItemType Directory -Force $package | Out-Null
Copy-Item (Join-Path $bin 'CairnPlayback.dll') $package -Force
$version = (([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifest = Get-Content (Join-Path $PSScriptRoot 'content\CairnPlayback\CairnPlayback.json') -Raw -Encoding utf8 | ConvertFrom-Json
$manifest.version = $version
$manifest.min_game_version = "$($lines[0]).0"
[IO.File]::WriteAllText((Join-Path $package 'CairnPlayback.json'), ($manifest | ConvertTo-Json -Depth 5) + "`n", (New-Object Text.UTF8Encoding $false))
Copy-Item (Join-Path $PSScriptRoot '..\LICENSE') (Join-Path $package 'LICENSE.txt') -Force
Write-Host "Cairn Playback $($manifest.version) for game $($lines -join ', ') -> $package"
