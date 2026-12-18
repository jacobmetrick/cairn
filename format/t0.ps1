# format/ T0: the vectors read as expected and round-trip through Cairn.Tape (format/CLAUDE.md).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root 'src\Cairn.Tape.Check\Cairn.Tape.Check.csproj'
if (-not $env:CAIRN_TAPE_CHECK_BUILT) {   # tools\check-touched.ps1 has built it already
    dotnet build $proj -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Host 'format t0: build failed'; exit 1 }
}
$dll = Join-Path $root 'src\Cairn.Tape.Check\bin\Release\net9.0\Cairn.Tape.Check.dll'
dotnet $dll vectors check (Join-Path $root 'format\vectors')
if ($LASTEXITCODE -ne 0) { Write-Host 'format t0: FAILED'; exit 1 }
Write-Host 'format t0: OK'
