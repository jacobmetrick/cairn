# sync/ T0 (sync/CLAUDE.md): the versions agree, the Workshop rules hold (network code in one file), the texts fit, the unit tests pass, and the mod's one
# build is warning-free and fits every game version it is for (tools\binding-check).
$ErrorActionPreference = 'Stop'
$csprojXml = [xml](Get-Content (Join-Path $PSScriptRoot 'src\CairnSync\CairnSync.csproj') -Raw)
$csprojVer = ($csprojXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifestVer = (Get-Content (Join-Path $PSScriptRoot 'content\CairnSync\CairnSync.json') -Raw -Encoding utf8 | ConvertFrom-Json).version
if ($csprojVer -ne $manifestVer) { Write-Host "sync t0: version mismatch (csproj $csprojVer != manifest $manifestVer)"; exit 1 }
if (($csprojXml.Project.PropertyGroup.AllowUnsafeBlocks | Where-Object { $_ -match 'true' })) { Write-Host 'sync t0: AllowUnsafeBlocks must be false'; exit 1 }
$modCs = Get-ChildItem (Join-Path $PSScriptRoot 'src\CairnSync') -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
$forbidden = 'DllImport|LibraryImport|NativeLibrary|\bProcess\.|ShellOpen|Assembly\.Load|Reflection\.Emit|\bDynamicMethod\b|\bAssemblyBuilder\b|\bTypeBuilder\b|\bDynamicMethodDefinition\b|\bWebClient\b|\bTcpClient\b|\bUdpClient\b|\bSocket\b|(?-i:\bUnsafe\.|\bMemoryMarshal\.)|\bunsafe[\s{]'
$badRule = @($modCs | Select-String -Pattern $forbidden) + @($modCs | Where-Object Name -ne 'ServerConnection.cs' | Select-String -Pattern '\bHttpClient\b')
if ($badRule) { Write-Host "sync t0: Workshop rule check failed:"; $badRule | ForEach-Object { Write-Host "  $($_.Filename):$($_.LineNumber): $($_.Line.Trim())" }; exit 1 }
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot '..\tools\texts-check.ps1') -Mod sync
if ($LASTEXITCODE -ne 0) { Write-Host 'sync t0: the texts check failed'; exit 1 }
dotnet test (Join-Path $PSScriptRoot 'tests\CairnSync.Tests\CairnSync.Tests.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'sync t0: unit tests FAILED'; exit 1 }

. (Join-Path $PSScriptRoot '..\src\Cairn.Mods\game-copies.ps1')
if (-not (Find-GameBuilds)) { Write-Warning 'sync t0: no sts2-envs game builds found; the mod was neither built nor checked against a game'; exit 0 }
$out = Join-Path ([IO.Path]::GetTempPath()) "cairn-sync-t0-$PID"
try {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1') -GamePath (Resolve-CompileGame) -OutDir $out
    if ($LASTEXITCODE -ne 0) { Write-Host 'sync t0: build FAILED'; exit 1 }
    foreach ($f in 'CairnSync.dll', 'CairnSync.json') {
        if (-not (Test-Path (Join-Path $out "CairnSync\$f"))) { Write-Host "sync t0: the package has no $f"; exit 1 }
    }
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot '..\tools\binding-check\check.ps1') -Dll (Join-Path $out 'CairnSync\CairnSync.dll')
    if ($LASTEXITCODE -ne 0) { Write-Host 'sync t0: the build does not fit every game it is for'; exit 1 }
} finally { Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue }
Write-Host "sync t0: OK (one build, checked on game $((Get-CairnGameLines) -join ', '))"
