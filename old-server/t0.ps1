# T0 of server\ (see server\CLAUDE.md): generate Cloudflare binding types, format/lint/typecheck,
# and run the Vitest suite inside the local Workers runtime (D1 + R2).
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot

# Ensure Node.js is on PATH even in shells started before installation
if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    $machinePath = [System.Environment]::GetEnvironmentVariable('Path', 'Machine')
    $userPath = [System.Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machinePath;$userPath;$env:Path"
}

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    Write-Host 'server T0: FAILED (Node.js 22+ not found on PATH)'
    exit 1
}

Push-Location $here
try {
    if (-not (Test-Path (Join-Path $here 'node_modules'))) {
        Write-Host 'server T0: installing dependencies (npm ci)...'
        & npm.cmd ci --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { exit 1 }
    }

    & npm.cmd run check
    if ($LASTEXITCODE -ne 0) { exit 1 }

    & npm.cmd test -- --run
    if ($LASTEXITCODE -ne 0) { exit 1 }
} finally {
    Pop-Location
}

Write-Host 'server T0: OK'
