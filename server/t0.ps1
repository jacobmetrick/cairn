# server/ T0: the server and cairn-cli build warning-free and pass the tests that need nothing but .NET (server/CLAUDE.md).
# It needs the .NET 10 SDK, which server\global.json pins: dotnet picks it by the current folder.
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet --version | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host 'server t0: FAILED: the .NET 10 SDK is missing (winget install Microsoft.DotNet.SDK.10)'; exit 1 }
    dotnet build Cairn.Server.slnx -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Host 'server t0: build failed'; exit 1 }
    dotnet test Cairn.Server.slnx -c Release --no-build --nologo -v q --filter 'Needs!=Postgres'
    if ($LASTEXITCODE -ne 0) { Write-Host 'server t0: tests FAILED'; exit 1 }
    Write-Host 'server t0: OK'
} finally { Pop-Location }
