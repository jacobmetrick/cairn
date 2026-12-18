<#
Builds Cairn Recorder and makes its package folder (DLL, manifest, license). It never installs into the real game:
tests use the game copies in sts2-envs\builds and their envs.

  powershell -ExecutionPolicy Bypass -File recorder\build.ps1 [-GamePath <game copy>] [-OutDir <folder>]

One build for every game version the mods support (src\Cairn.Mods\Cairn.Mods.props, CairnGameLines), compiled against
the newest; the manifest's min_game_version is the oldest.
-GamePath: where to look for the newest version's copy: that copy itself, or any copy beside it. Default:
sts2-envs\builds beside the checkout.
-SlowWriter: a test build whose writer waits 25 ms a record, as on a busy disk (the quit-waits check); never ship it.
-OutDir: also writes the package as <OutDir>\CairnRecorder (one folder named after the mod ID), for an env's mods
(sts2-envs tools\Build-CairnMods.ps1 calls it so, TESTING.md section 8).
Without -GamePath the package is also left in content\CairnRecorder (git-ignored DLL and license).
#>
param([Alias('Sts2Path')][string]$GamePath, [Alias('Out')][string]$OutDir, [switch]$SlowWriter)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\CairnRecorder\CairnRecorder.csproj'
. (Join-Path $PSScriptRoot '..\src\Cairn.Mods\game-copies.ps1')
$lines = Get-CairnGameLines
$fillContent = -not $GamePath -and -not $SlowWriter
$GamePath = Resolve-CompileGame $GamePath
$tag = 'v' + $lines[-1].Replace('.', '')
if ($SlowWriter) { $tag += '-slow' }
$bin = Join-Path $PSScriptRoot "src\CairnRecorder\bin\$tag\"
$obj = Join-Path $PSScriptRoot "src\CairnRecorder\obj\$tag\"
$extra = @("-p:Sts2Path=$GamePath", "-p:OutputPath=$bin", "-p:IntermediateOutputPath=$obj")
if ($SlowWriter) { $extra += '-p:CairnSlowWriter=true' }
dotnet build $project -c Release --nologo -v q @extra
if ($LASTEXITCODE -ne 0) { throw 'Cairn Recorder build failed.' }
$content = Join-Path $PSScriptRoot 'content\CairnRecorder'
$version = (([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifest = Get-Content (Join-Path $content 'CairnRecorder.json') -Raw -Encoding utf8 | ConvertFrom-Json
$manifest.version = $version
$manifest.min_game_version = "$($lines[0]).0"
$json = ($manifest | ConvertTo-Json -Depth 5) + "`n"
function Write-Package([string]$dest) {
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $bin 'CairnRecorder.dll') $dest -Force
    [IO.File]::WriteAllText((Join-Path $dest 'CairnRecorder.json'), $json, (New-Object Text.UTF8Encoding $false))
    Copy-Item (Join-Path $PSScriptRoot '..\LICENSE') (Join-Path $dest 'LICENSE.txt') -Force
}
if ($fillContent) {
    # The default build fills the package folder in git (its manifest stays as committed).
    Copy-Item (Join-Path $bin 'CairnRecorder.dll') $content -Force
    Copy-Item (Join-Path $PSScriptRoot '..\LICENSE') (Join-Path $content 'LICENSE.txt') -Force
    Write-Host "Package: $content"
}
if ($OutDir) {
    $dest = Join-Path $OutDir 'CairnRecorder'
    Write-Package $dest
    Write-Host "Cairn Recorder $($manifest.version) for game $($lines -join ', ') -> $dest"
}
