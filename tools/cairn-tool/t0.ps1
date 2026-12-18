# cairn-tool's tests (README.md), run by tools\t0.ps1: the tool and its tests build warning-free, and the CLI reads the
# format's vectors, and a copy Cairn.Tape.Check has just written again, as their expectations say.
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path (Split-Path $here -Parent) -Parent
dotnet build (Join-Path $here 'tests\cairn-tool.tests.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'cairn-tool: build failed'; exit 1 }
if (-not $env:CAIRN_TAPE_CHECK_BUILT) {   # tools\check-touched.ps1 has built it already
    dotnet build (Join-Path $root 'src\Cairn.Tape.Check\Cairn.Tape.Check.csproj') -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Host 'cairn-tool: Cairn.Tape.Check build failed'; exit 1 }
}

$made = Join-Path ([IO.Path]::GetTempPath()) ("cairn-tool-t0-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $made | Out-Null
try {
    Copy-Item (Join-Path $root 'format\vectors\*.json') $made
    $check = Join-Path $root 'src\Cairn.Tape.Check\bin\Release\net9.0\Cairn.Tape.Check.dll'
    dotnet $check vectors gen $made | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host 'cairn-tool: Cairn.Tape.Check vectors gen failed'; exit 1 }
    dotnet (Join-Path $here 'tests\bin\Release\net9.0\cairn-tool.tests.dll') (Join-Path $root 'format\vectors') $made
    if ($LASTEXITCODE -ne 0) { Write-Host 'cairn-tool: tests FAILED'; exit 1 }
}
finally { Remove-Item -Recurse -Force $made }
