<#
The repository's T0: runs the fast check of every top-level folder a change touches, and only those. A folder's check
is its own t0.ps1 (for example recorder\t0.ps1); folders without one have nothing to check. A change to src\ runs every
folder's check, since the shared reader is compiled into each.

The change is Base..Head (default: origin/main..HEAD), plus uncommitted changes when Head is HEAD. The checks run on
the working tree, so commit everything first. -All runs every check, -List prints what would run. The root
.githooks\pre-push calls this on a push to main (git config core.hooksPath .githooks turns it on).

  powershell -ExecutionPolicy Bypass -File tools\check-touched.ps1 [-Base REF] [-Head REF] [-All] [-List]

Exit code 1 if any check fails.
#>
param([string]$Base = 'origin/main', [string]$Head = 'HEAD', [switch]$All, [switch]$List)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$total = [Diagnostics.Stopwatch]::StartNew()

$changed = @(git -C $root diff --name-only "$Base...$Head")
if ($Head -eq 'HEAD') { $changed += @(git -C $root diff --name-only HEAD); $changed += @(git -C $root ls-files --others --exclude-standard) }
$top = $changed | Where-Object { $_ -match '/' } | ForEach-Object { ($_ -split '/')[0] } | Sort-Object -Unique
$withCheck = Get-ChildItem $root -Directory | Where-Object { Test-Path (Join-Path $_.FullName 't0.ps1') } | ForEach-Object Name
$run = if ($All -or ($top -contains 'src')) { $withCheck } else { $withCheck | Where-Object { $top -contains $_ } }

if (-not $run) { Write-Host 'check-touched: no folder with a t0.ps1 touched; nothing to check'; exit 0 }
if ($List) { $run | ForEach-Object { Write-Host "$_\t0.ps1" }; exit 0 }
$failed = @()
foreach ($f in $run) {
    Write-Host "== $f"
    $sw = [Diagnostics.Stopwatch]::StartNew()
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "$f\t0.ps1")
    if ($LASTEXITCODE -ne 0) { $failed += $f; Write-Host "== $f FAILED ($([int]$sw.Elapsed.TotalSeconds) s)" }
    else { Write-Host "== $f OK ($([int]$sw.Elapsed.TotalSeconds) s)" }
}
if ($failed) { Write-Host "check-touched: FAILED: $($failed -join ', ') ($([int]$total.Elapsed.TotalSeconds) s)"; exit 1 }
Write-Host "check-touched: OK ($([int]$total.Elapsed.TotalSeconds) s)"
