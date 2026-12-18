# Checks one built mod DLL against every copy in sts2-envs\builds of the game versions the mods support
# (Cairn.Mods.props, CairnGameLines). Each supported version needs a copy: one missing is a failure, as nothing then says
# the mod fits it. Without sts2-envs at all it says SKIPPED.
#   powershell -ExecutionPolicy Bypass -File tools\binding-check\check.ps1 -Dll <mod>.dll
param([Parameter(Mandatory = $true)][string]$Dll)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$builds = Find-GameBuilds
if (-not $builds) { Write-Warning 'binding check: SKIPPED, no sts2-envs game builds found'; exit 0 }
$failed = $false
$tool = Build-BindingCheck (Join-Path (Resolve-CompileGame) 'data_sts2_windows_x86_64')
foreach ($line in Get-CairnGameLines) {
    $copies = @(Get-GameCopies $builds $line)
    if (-not $copies) { Write-Host "binding check: no copy of game v$line in $builds"; $failed = $true; continue }
    foreach ($copy in $copies) {
        Invoke-BindingCheck $tool $copy.Data $line (Resolve-Path $Dll).Path | ForEach-Object { Write-Host "  $($copy.Name): $_" }
        if ($LASTEXITCODE -ne 0) { $failed = $true }
    }
}
if ($failed) { Write-Host 'binding check: FAILED'; exit 1 }
Write-Host 'binding check: OK'
