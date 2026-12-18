# tape-fuzz's part of tools\t0.ps1: the fuzzer builds, every input of regress\ and 15 s (at least 3300 runs, about what a quiet laptop does in that time) from the format's vectors give no finding.
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path (Split-Path $here -Parent) -Parent
dotnet build (Join-Path $here 'Driver\Driver.csproj') -c Release --nologo -v q
if ($LASTEXITCODE) { Write-Host 'tape-fuzz: build failed'; exit 1 }
$work = Join-Path ([IO.Path]::GetTempPath()) "cairn-tape-fuzz-$PID"
try {
    dotnet (Join-Path $here 'Driver\bin\Release\net9.0\TapeFuzz.dll') $work --seconds=15 --runs=3300 "--seeds=$(Join-Path $here 'regress')" "--seeds=$(Join-Path $root 'format\vectors')"
    if ($LASTEXITCODE) { if (Test-Path "$work\findings") { Copy-Item -Recurse -Force "$work\findings" (Join-Path $root 'tapes\fuzz-t0') }; Write-Host 'tape-fuzz: FAILED'; exit 1 }
} finally { Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
Write-Host 'tape-fuzz: OK'
