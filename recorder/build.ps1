<#
Builds Cairn Recorder and makes its package folder (DLL, manifest, license). It never installs into the real game:
tests use the game copies in sts2-envs\builds and their envs.

  powershell -ExecutionPolicy Bypass -File recorder\build.ps1 [-GamePath <game copy>] [-OutDir <folder>]

-GamePath: the game copy to compile against (default sts2-envs\builds\v0.114.0 beside the checkout). Its game version
(major.minor) is taken from the folder name (vX.Y.Z) or from -GameVersion; the manifest's min_game_version is set to it.
Each game build's output is kept apart (bin\vMMMM, obj\vMMMM). Builds for v0.114 and v0.115.
-SlowWriter: a test build whose writer waits 25 ms a record, as on a busy disk (the quit-waits check); never ship it.
-OutDir: also writes the package as <OutDir>\CairnRecorder (one folder named after the mod ID), for an env's mods
(sts2-envs tools\Build-CairnMods.ps1 calls it so, TESTING.md section 8).
Without -GamePath the v0.114.0 package is also left in content\CairnRecorder (git-ignored DLL and license).
#>
param([Alias('Sts2Path')][string]$GamePath, [Alias('Out')][string]$OutDir, [string]$GameVersion, [switch]$SlowWriter)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\CairnRecorder\CairnRecorder.csproj'
$extra = @()
$tag = ''
if ($GamePath) {
    $GamePath = (Resolve-Path $GamePath).Path
    if (-not (Test-Path (Join-Path $GamePath 'data_sts2_windows_x86_64\sts2.dll'))) { throw "No data_sts2_windows_x86_64\sts2.dll in $GamePath" }
    if (-not $GameVersion) {
        if ((Split-Path $GamePath -Leaf) -match '^v?(\d+\.\d+)(\.\d+)?$') { $GameVersion = $Matches[1] }
        else { throw "Pass -GameVersion (major.minor, for example 0.115): the game folder's name is not vX.Y.Z." }
    }
    if ($GameVersion -notmatch '^\d+\.\d+$') { $GameVersion = ($GameVersion.TrimStart('v') -split '\.')[0..1] -join '.' }
    $tag = 'v' + $GameVersion.Replace('.', '')
    if ($SlowWriter) { $tag += '-slow' }
    $bin = Join-Path $PSScriptRoot "src\CairnRecorder\bin\$tag\"
    $obj = Join-Path $PSScriptRoot "src\CairnRecorder\obj\$tag\"
    $extra += "-p:Sts2Path=$GamePath", "-p:Sts2GameTarget=$GameVersion", "-p:OutputPath=$bin", "-p:IntermediateOutputPath=$obj"
} else {
    $GameVersion = '0.114'
    $bin = Join-Path $PSScriptRoot 'src\CairnRecorder\bin\Release\net9.0\'
}
if ($SlowWriter) {
    if (-not $GamePath) { throw '-SlowWriter needs -GamePath (a test build, kept apart in bin\vMMMM-slow).' }
    $extra += '-p:CairnSlowWriter=true'
}
dotnet build $project -c Release --nologo -v q @extra
if ($LASTEXITCODE -ne 0) { throw 'Cairn Recorder build failed.' }
$content = Join-Path $PSScriptRoot 'content\CairnRecorder'
$version = (([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifest = Get-Content (Join-Path $content 'CairnRecorder.json') -Raw -Encoding utf8 | ConvertFrom-Json
$manifest.version = $version
$manifest.min_game_version = "$GameVersion.0"
$json = ($manifest | ConvertTo-Json -Depth 5) + "`n"
function Write-Package([string]$dest) {
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $bin 'CairnRecorder.dll') $dest -Force
    [IO.File]::WriteAllText((Join-Path $dest 'CairnRecorder.json'), $json, (New-Object Text.UTF8Encoding $false))
    Copy-Item (Join-Path $PSScriptRoot '..\LICENSE') (Join-Path $dest 'LICENSE.txt') -Force
}
if (-not $tag) {
    # The default build fills the package folder in git (its manifest stays as committed: v0.114.0).
    Copy-Item (Join-Path $bin 'CairnRecorder.dll') $content -Force
    Copy-Item (Join-Path $PSScriptRoot '..\LICENSE') (Join-Path $content 'LICENSE.txt') -Force
    Write-Host "Package: $content"
}
if ($OutDir) {
    $dest = Join-Path $OutDir 'CairnRecorder'
    Write-Package $dest
    Write-Host "Cairn Recorder $($manifest.version) for game $GameVersion -> $dest"
}
