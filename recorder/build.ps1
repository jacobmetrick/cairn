<#
Builds Cairn Recorder and makes its package folder (content\CairnRecorder: DLL, manifest, license). It never installs
into the real game: tests use the game copies in sts2-envs\builds and their envs.

  powershell -ExecutionPolicy Bypass -File recorder\build.ps1 [-GamePath <game copy>] [-OutDir <folder>]

-GamePath: the game copy to compile against (default sts2-envs\builds\v0.114.0 beside the checkout).
-OutDir: also writes the package as <OutDir>\CairnRecorder (one folder named after the mod ID), for an env's mods
(sts2-envs tools\Build-CairnMods.ps1 calls it so, TESTING.md section 8).
#>
param([Alias('Sts2Path')][string]$GamePath, [Alias('Out')][string]$OutDir)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\CairnRecorder\CairnRecorder.csproj'
$extra = @(); if ($GamePath) { $extra += "-p:Sts2Path=$GamePath" }
dotnet build $project -c Release --nologo -v q @extra
if ($LASTEXITCODE -ne 0) { throw 'Cairn Recorder build failed.' }
$package = Join-Path $PSScriptRoot 'content\CairnRecorder'
Copy-Item (Join-Path $PSScriptRoot 'src\CairnRecorder\bin\Release\net9.0\CairnRecorder.dll') $package
Copy-Item (Join-Path $PSScriptRoot 'LICENSE') (Join-Path $package 'LICENSE.txt')
if ($OutDir) {
    $dest = Join-Path $OutDir 'CairnRecorder'
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $package '*') $dest -Force
    Write-Host "Copied to $dest"
}
Write-Host "Package: $package"
