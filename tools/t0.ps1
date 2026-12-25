# T0 of tools\ (see tools\CLAUDE.md): the migration measures' scripts parse, the docs match their data, cairn-tool's
# tests pass, the binding check reports its seeded faults, the Workshop's Chinese texts fit the English
# ones, and the Discord announcement's tests pass.
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$failed = $false
foreach ($ps in Get-ChildItem (Join-Path $here 'migration-measures') -Filter *.ps1) {
    $errs = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($ps.FullName, [ref]$null, [ref]$errs)
    if ($errs) { Write-Host "parse errors in $($ps.Name): $($errs[0])"; $failed = $true }
}
$py = @(Get-ChildItem (Join-Path $here 'migration-measures') -Filter *.py | ForEach-Object FullName)
& uv run --no-project python -I -c "import ast, sys; [ast.parse(open(p, encoding='utf-8').read(), p) for p in sys.argv[1:]]" @py
if ($LASTEXITCODE) { $failed = $true }
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'migration-measures\measures.ps1') -Check
if ($LASTEXITCODE) { $failed = $true }
# The fuzzer runs for a fixed time, beside the other tools' checks; its output comes after theirs.
$log = Join-Path ([IO.Path]::GetTempPath()) "cairn-tape-fuzz-t0-$PID.txt"
$fuzz = Start-Process powershell.exe -NoNewWindow -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err" `
    -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join-Path $here 'tape-fuzz\t0.ps1')`""
$null = $fuzz.Handle   # without it the process object has no exit code later
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'cairn-tool\t0.ps1')
if ($LASTEXITCODE) { $failed = $true }
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'binding-check\t0.ps1')
if ($LASTEXITCODE) { $failed = $true }
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'workshop-text\workshop-text.ps1') -CheckFiles
if ($LASTEXITCODE) { $failed = $true }
& node (Join-Path $here 'announce\test.mjs')
if ($LASTEXITCODE) { $failed = $true }
$fuzz.WaitForExit()
Get-Content $log, "$log.err" | Write-Host
if ($fuzz.ExitCode) { $failed = $true }
Remove-Item $log, "$log.err" -ErrorAction SilentlyContinue
if ($failed) { exit 1 }
Write-Host 'tools T0: OK'
