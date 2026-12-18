# Proves the binding check itself: a mod with one fault of each kind (selftest\mod) against a stand-in game in two versions.
# Every fault must be reported on the older one, nothing else, and nothing on the newer.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
if (-not (Find-GameBuilds)) { Write-Warning 'binding-check T0: SKIPPED, no sts2-envs game builds (their 0Harmony.dll is needed)'; exit 0 }
$data = Join-Path (Resolve-CompileGame) 'data_sts2_windows_x86_64'
$tool = Build-BindingCheck $data
$out = Join-Path ([IO.Path]::GetTempPath()) "cairn-binding-check-$PID"
try {
    foreach ($v in @{ n = 'newer'; p = 'true' }, @{ n = 'older'; p = 'false' }) {
        dotnet build (Join-Path $PSScriptRoot 'selftest\game\Game.csproj') -c Release --nologo -v q "-p:Newer=$($v.p)" "-p:OutputPath=$out\$($v.n)\" "-p:IntermediateOutputPath=$out\obj-$($v.n)\" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "the stand-in game ($($v.n)) does not build" }
        Copy-Item (Join-Path $data '0Harmony.dll') "$out\$($v.n)"
    }
    dotnet build (Join-Path $PSScriptRoot 'selftest\mod\Mod.csproj') -c Release --nologo -v q "-p:FakeGame=$out\newer" "-p:GameData=$data" "-p:OutputPath=$out\mod\" "-p:IntermediateOutputPath=$out\obj-mod\" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'the seeded mod does not build' }
    $newer = @(Invoke-BindingCheck $tool "$out\newer" '0.115' "$out\mod\SeededMod.dll" "$out\newer")
    $newerExit = $LASTEXITCODE
    $older = @(Invoke-BindingCheck $tool "$out\older" '0.114' "$out\mod\SeededMod.dll" "$out\newer")
    $olderExit = $LASTEXITCODE
} finally { Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue }

$expected = @(
    'load: the whole mod: .*Receipt'
    'compile: SeededMod\.UntakenBranch::Call'
    'compile: SeededMod\.AsyncOverMissing::Call'
    'reference: SeededMod\.InGenericCode::Call'
    'access: SeededMod\.PrivateThere::Call: .*Shop\.Open is not public'
    'name: SeededMod\.FieldByName::.*_inFlight'
    'name: SeededMod\.RefByName::.*_inFlight'
    'name: SeededMod\.TypeName::.*no type MegaCrit\.Fake\.Receipt'
    'patch: SeededMod\.ParameterRenamed: .*entry'
    'patch: SeededMod\.PatchOfMissing: '
    'enum: MegaCrit\.Fake\.ShopMode: .*3 is Custom, not Dread'
)
$faults = @($older | Where-Object { $_ -like 'FAULT *' })
$bad = @()
if ($newerExit -ne 0) { $bad += "faults on the game the mod was built for: $($newer -join ' | ')" }
if ($olderExit -ne 1) { $bad += "exit code $olderExit on the older game, not 1" }
foreach ($e in $expected) { if (-not ($faults | Where-Object { $_ -match "^FAULT $e" })) { $bad += "not reported: $e" } }
foreach ($f in $faults) { if (-not ($expected | Where-Object { $f -match "^FAULT $_" })) { $bad += "reported, but not a seeded fault: $f" } }
if ($bad) { $bad | ForEach-Object { Write-Host "binding-check T0: $_" }; $older | ForEach-Object { Write-Host "    $_" }; exit 1 }
Write-Host "binding-check T0: OK ($($expected.Count) kinds of fault reported, none on the matching game)"
