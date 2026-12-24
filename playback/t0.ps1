# playback/ T0 (playback/CLAUDE.md): the core's self-tests (tools\Playback.Check, synthetic tapes, no game), then the
# mod's one build through build.ps1, warnings as errors, checked on every game version it is for (tools\binding-check).
# sts2-envs is found beside this repository's checkout (or $env:STS2_ENVS); without it the build and check are skipped with
# a warning.
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$csprojVer = (([xml](Get-Content (Join-Path $here 'src\CairnPlayback\CairnPlayback.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$manifestVer = (Get-Content (Join-Path $here 'content\CairnPlayback\CairnPlayback.json') -Raw -Encoding utf8 | ConvertFrom-Json).version
if ($csprojVer -ne $manifestVer) { Write-Host "playback t0: version mismatch (csproj $csprojVer != manifest $manifestVer)"; exit 1 }
$modCs = Get-ChildItem (Join-Path $here 'src\CairnPlayback') -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
$forbidden = 'DllImport|LibraryImport|NativeLibrary|\bProcess\.|ShellOpen|Assembly\.Load|\bDynamicMethod\b|\bAssemblyBuilder\b|\bTypeBuilder\b|\bDynamicMethodDefinition\b|\bHttpClient\b|\bWebClient\b|\bTcpClient\b|\bUdpClient\b|\bSocket\b|\bSocketsHttpHandler\b|\bHttpMessageInvoker\b|\bHttpWebRequest\b|\bWebRequest\b|\bClientWebSocket\b|\bHttpRequest\b|\bHTTPClient\b|\bStreamPeerTcp\b|(?-i:\bUnsafe\.|\bMemoryMarshal\.)|\bunsafe[\s{]'
$badRule = $modCs | Select-String -Pattern $forbidden -AllMatches
# One method may be unsafe (the user's decision, 2026-12-18): it pins a Godot wrapper while the engine destroys its value, which
# the collector would else move (docs/HEADLESS-CRASH.md). Exactly that 4-line method of that file (signature and body); any other
# unsafe/Unsafe./MemoryMarshal. line, or any extra line inside ReleasePinned, is refused.
$pinnedMethod = @(
    'private static unsafe void ReleasePinned(object wrapper, MethodInvoker release)'
    '{'
    'fixed (byte* _ = &Unsafe.As<FirstField>(wrapper).Value) release.Invoke(wrapper, BoxedFalse);'
    '}'
)
$allowedSig = @($badRule | Where-Object { $_.Filename -eq 'ReleasedOnMainThread.cs' -and $_.Line.Trim() -ceq $pinnedMethod[0] })
$allowedBody = @($badRule | Where-Object { $_.Filename -eq 'ReleasedOnMainThread.cs' -and $_.Line.Trim() -ceq $pinnedMethod[2] })
if ($allowedSig.Count -eq 1 -and $allowedBody.Count -eq 1 -and $allowedBody[0].LineNumber -eq ($allowedSig[0].LineNumber + 2)) {
    $lines = Get-Content $allowedSig[0].Path
    $i = $allowedSig[0].LineNumber - 1
    if ($i + 3 -lt $lines.Count -and
        $lines[$i].Trim() -ceq $pinnedMethod[0] -and
        $lines[$i + 1].Trim() -ceq $pinnedMethod[1] -and
        $lines[$i + 2].Trim() -ceq $pinnedMethod[2] -and
        $lines[$i + 3].Trim() -ceq $pinnedMethod[3]) {
        $badRule = $badRule | Where-Object { $_ -ne $allowedSig[0] -and $_ -ne $allowedBody[0] }
    }
}
# The network: one file may use it, the download of a link the player pastes (docs/design/tape-downloads.md; the user's yes, 2026-12-24).
# Only HttpClient, its handler and Socket, and only there; every other refused name still counts in it.
$badRule = $badRule | Where-Object { -not ($_.Path -eq (Join-Path $here 'src\CairnPlayback\Core\TapeDownload.cs') -and
    @($_.Line | Select-String -AllMatches -Pattern $forbidden | ForEach-Object { $_.Matches.Value } | Where-Object { $_ -notin 'HttpClient', 'SocketsHttpHandler', 'Socket' }).Count -eq 0) }
if ($badRule) { Write-Host "playback t0: Workshop rule check failed:"; $badRule | ForEach-Object { Write-Host "  $($_.Filename):$($_.LineNumber): $($_.Line.Trim())" }; exit 1 }
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here '..\tools\texts-check.ps1') -Mod playback
if ($LASTEXITCODE -ne 0) { Write-Host 'playback t0: the texts check failed'; exit 1 }
$check = Join-Path $here 'tools\Playback.Check\Playback.Check.csproj'
dotnet build $check -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'playback t0: Playback.Check build failed'; exit 1 }
dotnet (Join-Path $here 'tools\Playback.Check\bin\Release\net9.0\Playback.Check.dll') selftest
if ($LASTEXITCODE -ne 0) { Write-Host 'playback t0: selftest FAILED'; exit 1 }

. (Join-Path $here '..\src\Cairn.Mods\game-copies.ps1')
if (-not (Find-GameBuilds)) { Write-Warning 'playback t0: no sts2-envs game builds found; the mod was neither built nor checked against a game'; exit 0 }
$out = Join-Path ([IO.Path]::GetTempPath()) "cairn-playback-t0-$PID"
try {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'build.ps1') -GamePath (Resolve-CompileGame) -OutDir $out
    if ($LASTEXITCODE -ne 0) { Write-Host 'playback t0: build FAILED'; exit 1 }
    foreach ($f in 'CairnPlayback.dll', 'CairnPlayback.json') {
        if (-not (Test-Path (Join-Path $out "CairnPlayback\$f"))) { Write-Host "playback t0: the package has no $f"; exit 1 }
    }
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here '..\tools\binding-check\check.ps1') -Dll (Join-Path $out 'CairnPlayback\CairnPlayback.dll')
    if ($LASTEXITCODE -ne 0) { Write-Host 'playback t0: the build does not fit every game it is for'; exit 1 }
} finally { Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue }
Write-Host "playback t0: OK (one build, checked on game $((Get-CairnGameLines) -join ', '))"
