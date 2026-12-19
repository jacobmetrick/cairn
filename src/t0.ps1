# src/ T0: Cairn.Tape builds warning-free as a library and as source, passes its self-tests (CBOR, CRC, writer and
# reader, crash recovery, fuzzed torn and damaged files) and the format's vectors (src/CLAUDE.md).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tapeCsproj = [xml](Get-Content (Join-Path $root 'src\Cairn.Tape\Cairn.Tape.csproj') -Raw)
if (($tapeCsproj.Project.PropertyGroup.AllowUnsafeBlocks | Where-Object { $_ -match 'true' })) { Write-Host 'src t0: Cairn.Tape AllowUnsafeBlocks must be false'; exit 1 }
$sharedCs = Get-ChildItem (Join-Path $root 'src\Cairn.Tape'), (Join-Path $root 'src\Cairn.Mods') -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
$badRule = $sharedCs | Select-String -Pattern 'DllImport|LibraryImport|NativeLibrary|\bProcess\.|ShellOpen|Assembly\.Load|Reflection\.Emit|\bDynamicMethod\b|\bAssemblyBuilder\b|\bTypeBuilder\b|\bDynamicMethodDefinition\b|\bHttpClient\b|\bWebClient\b|\bTcpClient\b|\bUdpClient\b|\bSocket\b|(?-i:\bUnsafe\.|\bMemoryMarshal\.)|\bunsafe[\s{]'
if ($badRule) { Write-Host "src t0: Workshop rule check failed:"; $badRule | ForEach-Object { Write-Host "  $($_.Filename):$($_.LineNumber): $($_.Line.Trim())" }; exit 1 }
dotnet build (Join-Path $root 'src\Cairn.Tape\Cairn.Tape.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'src t0: Cairn.Tape build failed'; exit 1 }
if (-not $env:CAIRN_TAPE_CHECK_BUILT) {   # tools\check-touched.ps1 has built it already
    dotnet build (Join-Path $root 'src\Cairn.Tape.Check\Cairn.Tape.Check.csproj') -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Host 'src t0: Cairn.Tape.Check build failed'; exit 1 }
}
$dll = Join-Path $root 'src\Cairn.Tape.Check\bin\Release\net9.0\Cairn.Tape.Check.dll'
dotnet $dll selftest
if ($LASTEXITCODE -ne 0) { Write-Host 'src t0: selftest FAILED'; exit 1 }
dotnet $dll vectors check (Join-Path $root 'format\vectors')
if ($LASTEXITCODE -ne 0) { Write-Host 'src t0: vectors FAILED'; exit 1 }
Write-Host 'src t0: OK'
