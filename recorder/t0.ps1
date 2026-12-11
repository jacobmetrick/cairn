# recorder/ T0 (recorder/CLAUDE.md): the mod builds warning-free against the v0.114.0 game in sts2-envs\builds, and
# its unit tests pass (records, the background tape sink with crash and resume, resume planning, the CBOR bridge).
$ErrorActionPreference = 'Stop'
dotnet build (Join-Path $PSScriptRoot 'src\CairnRecorder\CairnRecorder.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'recorder t0: mod build failed'; exit 1 }
dotnet test (Join-Path $PSScriptRoot 'tests\CairnRecorder.Tests\CairnRecorder.Tests.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'recorder t0: unit tests FAILED'; exit 1 }
Write-Host 'recorder t0: OK'
