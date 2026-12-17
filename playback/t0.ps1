# playback/ T0 (playback/CLAUDE.md): the core's self-tests (tools\Playback.Check, synthetic tapes, no game), then the
# mod built through build.ps1 against every game build in sts2-envs\builds it supports (v0.114 and later), warnings as
# errors. sts2-envs is found beside this repository's checkout (or $env:STS2_ENVS); without it the game builds are
# skipped with a warning.
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$csprojVer = (([xml](Get-Content (Join-Path $here 'src\CairnPlayback\CairnPlayback.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifestVer = (Get-Content (Join-Path $here 'content\CairnPlayback\CairnPlayback.json') -Raw -Encoding utf8 | ConvertFrom-Json).version
if ($csprojVer -ne $manifestVer) { Write-Host "playback t0: version mismatch (csproj $csprojVer != manifest $manifestVer)"; exit 1 }
$modCs = Get-ChildItem (Join-Path $here 'src\CairnPlayback') -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
$badRule = $modCs | Select-String -Pattern 'DllImport|LibraryImport|NativeLibrary|\bProcess\.|ShellOpen|Assembly\.Load|\bDynamicMethod\b|\bAssemblyBuilder\b|\bTypeBuilder\b|\bDynamicMethodDefinition\b|\bHttpClient\b|\bWebClient\b|\bTcpClient\b|\bUdpClient\b|\bSocket\b|\bunsafe\s'
if ($badRule) { Write-Host "playback t0: Workshop rule check failed:"; $badRule | ForEach-Object { Write-Host "  $($_.Filename):$($_.LineNumber): $($_.Line.Trim())" }; exit 1 }
$check = Join-Path $here 'tools\Playback.Check\Playback.Check.csproj'
dotnet build $check -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'playback t0: Playback.Check build failed'; exit 1 }
dotnet (Join-Path $here 'tools\Playback.Check\bin\Release\net9.0\Playback.Check.dll') selftest
if ($LASTEXITCODE -ne 0) { Write-Host 'playback t0: selftest FAILED'; exit 1 }

$envs = $env:STS2_ENVS
if (-not $envs) {
    $d = Split-Path $here -Parent
    while ($d -and -not (Test-Path (Join-Path $d 'sts2-envs\builds'))) { $d = Split-Path $d -Parent }
    if ($d) { $envs = Join-Path $d 'sts2-envs' }
}
$builds = @()
if ($envs -and (Test-Path (Join-Path $envs 'builds'))) {
    $builds = @(Get-ChildItem (Join-Path $envs 'builds') -Directory | Where-Object {
        $_.Name -match '^v(\d+)\.(\d+)\.\d+$' -and ([int]$Matches[1] -gt 0 -or [int]$Matches[2] -ge 114) -and
        (Test-Path (Join-Path $_.FullName 'data_sts2_windows_x86_64\sts2.dll'))
    })
}
if (-not $builds) { Write-Warning 'playback t0: no sts2-envs game builds found; the mod was not built against the game' }
$out = Join-Path ([IO.Path]::GetTempPath()) "cairn-playback-t0-$PID"
try {
    foreach ($b in $builds) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'build.ps1') -GamePath $b.FullName -OutDir (Join-Path $out $b.Name)
        if ($LASTEXITCODE -ne 0) { Write-Host "playback t0: build for $($b.Name) FAILED"; exit 1 }
        foreach ($f in 'CairnPlayback.dll', 'CairnPlayback.json') {
            if (-not (Test-Path (Join-Path $out "$($b.Name)\CairnPlayback\$f"))) { Write-Host "playback t0: $($b.Name) package has no $f"; exit 1 }
        }
    }
} finally { Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue }
Write-Host "playback t0: OK (built for $(@($builds | ForEach-Object Name) -join ', '))"
