# recorder/ T0 (recorder/CLAUDE.md): the mod builds warning-free against the v0.114.0 game in sts2-envs\builds and,
# through build.ps1, against every later game build there (v0.115 on), and its unit tests pass (records, the background
# tape sink with crash and resume, resume planning, the CBOR bridge).
$ErrorActionPreference = 'Stop'
$csprojVer = (([xml](Get-Content (Join-Path $PSScriptRoot 'src\CairnRecorder\CairnRecorder.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifestVer = (Get-Content (Join-Path $PSScriptRoot 'content\CairnRecorder\CairnRecorder.json') -Raw -Encoding utf8 | ConvertFrom-Json).version
if ($csprojVer -ne $manifestVer) { Write-Host "recorder t0: version mismatch (csproj $csprojVer != manifest $manifestVer)"; exit 1 }
$modCs = Get-ChildItem (Join-Path $PSScriptRoot 'src\CairnRecorder') -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
$badRule = $modCs | Select-String -Pattern 'DllImport|LibraryImport|NativeLibrary|\bProcess\.|ShellOpen|Assembly\.Load|Reflection\.Emit|\bDynamicMethod\b|\bAssemblyBuilder\b|\bTypeBuilder\b|\bDynamicMethodDefinition\b|\bHttpClient\b|\bWebClient\b|\bTcpClient\b|\bUdpClient\b|\bSocket\b|\bunsafe\s'
if ($badRule) { Write-Host "recorder t0: Workshop rule check failed:"; $badRule | ForEach-Object { Write-Host "  $($_.Filename):$($_.LineNumber): $($_.Line.Trim())" }; exit 1 }
dotnet build (Join-Path $PSScriptRoot 'src\CairnRecorder\CairnRecorder.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'recorder t0: mod build failed'; exit 1 }
dotnet test (Join-Path $PSScriptRoot 'tests\CairnRecorder.Tests\CairnRecorder.Tests.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'recorder t0: unit tests FAILED'; exit 1 }

$envs = $env:STS2_ENVS
if (-not $envs) {
    $d = Split-Path $PSScriptRoot -Parent
    while ($d -and -not (Test-Path (Join-Path $d 'sts2-envs\builds'))) { $d = Split-Path $d -Parent }
    if ($d) { $envs = Join-Path $d 'sts2-envs' }
}
$builds = @()
if ($envs -and (Test-Path (Join-Path $envs 'builds'))) {
    $builds = @(Get-ChildItem (Join-Path $envs 'builds') -Directory | Where-Object {
        $_.Name -match '^v(\d+)\.(\d+)\.\d+$' -and ([int]$Matches[1] -gt 0 -or [int]$Matches[2] -ge 115) -and
        (Test-Path (Join-Path $_.FullName 'data_sts2_windows_x86_64\sts2.dll'))
    })
}
$out = Join-Path ([IO.Path]::GetTempPath()) "cairn-recorder-t0-$PID"
try {
    foreach ($b in $builds) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1') -GamePath $b.FullName -OutDir (Join-Path $out $b.Name)
        if ($LASTEXITCODE -ne 0) { Write-Host "recorder t0: build for $($b.Name) FAILED"; exit 1 }
        foreach ($f in 'CairnRecorder.dll', 'CairnRecorder.json') {
            if (-not (Test-Path (Join-Path $out "$($b.Name)\CairnRecorder\$f"))) { Write-Host "recorder t0: $($b.Name) package has no $f"; exit 1 }
        }
    }
} finally { Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue }
Write-Host "recorder t0: OK (also built for $(@($builds | ForEach-Object Name) -join ', '))"
