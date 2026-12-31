<#
The repository's T0: runs the fast check of every top-level folder a change touches, and only those. A folder's check
is its own t0.ps1 (for example recorder\t0.ps1); folders without one have nothing to check. A change to src\ runs every
folder's check, since the shared reader is compiled into each. A change to a mod's workshop\ also runs tools'.

The checks run side by side, each one's output printed when it ends (-Serial: one after the other). A folder that passed
is remembered (in the worktree's git folder, for a day): the same committed files, with nothing uncommitted and the same
game builds, are not checked again, so the pre-push hook right after a run here is quick. -Force checks again.

The change is Base..Head (default: origin/main..HEAD), plus uncommitted changes when Head is HEAD. The checks run on
the working tree, so commit everything first. -All runs every check, -List prints what would run. The root
.githooks\pre-push calls this on a push to main (git config core.hooksPath .githooks turns it on).

  powershell -ExecutionPolicy Bypass -File tools\check-touched.ps1 [-Base REF] [-Head REF] [-All] [-List] [-Force] [-Serial]

Exit code 1 if any check fails.
#>
param([string]$Base = 'origin/main', [string]$Head = 'HEAD', [switch]$All, [switch]$List, [switch]$Force, [switch]$Serial)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$total = [Diagnostics.Stopwatch]::StartNew()

$changed = @(git -C $root diff --name-only "$Base...$Head")
if ($Head -eq 'HEAD') { $changed += @(git -C $root diff --name-only HEAD); $changed += @(git -C $root ls-files --others --exclude-standard) }
$top = $changed | Where-Object { $_ -match '/' } | ForEach-Object { ($_ -split '/')[0] } | Sort-Object -Unique
# The Workshop texts are checked by tools\workshop-text, in tools' T0.
if ($changed -match '^(recorder|playback|sync|history)/workshop/') { $top = @($top) + 'tools' }
$withCheck = Get-ChildItem $root -Directory | Where-Object { Test-Path (Join-Path $_.FullName 't0.ps1') } | ForEach-Object Name
$run = if ($All -or ($top -contains 'src')) { $withCheck } else { $withCheck | Where-Object { $top -contains $_ } }

if (-not $run) { Write-Host 'check-touched: no folder with a t0.ps1 touched; nothing to check'; exit 0 }
if ($List) { $run | ForEach-Object { Write-Host "$_\t0.ps1" }; exit 0 }

# What a pass holds for: the committed files (HEAD's tree), the .NET SDK and the game builds the mods compile against.
# $null with uncommitted files: their checks are never remembered.
function Get-PassKey {
    if (git -C $root status --porcelain) { return $null }
    $envs = $env:STS2_ENVS
    for ($d = Split-Path $root -Parent; -not $envs -and $d; $d = Split-Path $d -Parent) { if (Test-Path (Join-Path $d 'sts2-envs\builds')) { $envs = Join-Path $d 'sts2-envs' } }
    $games = if ($envs) { Get-ChildItem (Join-Path $envs 'builds\*\data_sts2_windows_x86_64\sts2.dll') -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName) $($_.Length) $($_.LastWriteTimeUtc.Ticks)" } }
    $text = (@(git -C $root rev-parse 'HEAD^{tree}') + @(dotnet --version) + @($games)) -join "`n"
    $sha = [Security.Cryptography.SHA256]::Create()
    try { -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text)) | ForEach-Object { $_.ToString('x2') }) } finally { $sha.Dispose() }
}
$passFile = git -C $root rev-parse --path-format=absolute --git-path cairn-t0-passed
$key = Get-PassKey
if ($key -and -not $Force -and (Test-Path $passFile)) {
    $fresh = @(Get-Content $passFile | ForEach-Object { , ($_ -split ' ') } | Where-Object { $_[0] -eq $key -and [datetime]::UtcNow.Ticks - [long]$_[2] -lt [TimeSpan]::TicksPerDay } | ForEach-Object { $_[1] })
    $run = @($run | Where-Object { if ($fresh -contains $_) { Write-Host "== $_ passed already on these files (-Force checks again)"; $false } else { $true } })
    if (-not $run) { Write-Host "check-touched: OK ($([int]$total.Elapsed.TotalSeconds) s)"; exit 0 }
}

# format, src and tools all use Cairn.Tape.Check: built once here, so no two of them write its output at the same time.
if (@($run | Where-Object { $_ -in 'format', 'src', 'tools' }).Count -gt 1) {
    dotnet build (Join-Path $root 'src\Cairn.Tape.Check\Cairn.Tape.Check.csproj') -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Host "check-touched: FAILED: Cairn.Tape.Check does not build ($([int]$total.Elapsed.TotalSeconds) s)"; exit 1 }
    $env:CAIRN_TAPE_CHECK_BUILT = '1'
}
$failed = @()
$logs = Join-Path ([IO.Path]::GetTempPath()) "cairn-t0-$PID"
New-Item -ItemType Directory -Force $logs | Out-Null
try {
    $todo = [Collections.Generic.Queue[string]][string[]]@($run)
    $running = @()
    while ($todo.Count -or $running) {
        while ($todo.Count -and (-not $Serial -or -not $running)) {
            $f = $todo.Dequeue()
            $p = Start-Process powershell.exe -NoNewWindow -PassThru -RedirectStandardOutput "$logs\$f.txt" -RedirectStandardError "$logs\$f.err.txt" `
                -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join-Path $root "$f\t0.ps1")`""
            $null = $p.Handle   # without it the process object has no exit code later
            $running += [pscustomobject]@{ Name = $f; Process = $p; Clock = [Diagnostics.Stopwatch]::StartNew() }
        }
        Start-Sleep -Milliseconds 200
        foreach ($r in @($running | Where-Object { $_.Process.HasExited })) {
            $running = @($running | Where-Object { $_ -ne $r })
            $r.Process.WaitForExit()
            Write-Host "== $($r.Name)"
            foreach ($log in "$logs\$($r.Name).txt", "$logs\$($r.Name).err.txt") { if ((Get-Item $log).Length) { Get-Content $log | Write-Host } }
            if ($r.Process.ExitCode -ne 0) { $failed += $r.Name; Write-Host "== $($r.Name) FAILED ($([int]$r.Clock.Elapsed.TotalSeconds) s)" }
            else {
                Write-Host "== $($r.Name) OK ($([int]$r.Clock.Elapsed.TotalSeconds) s)"
                # Only if nothing was edited or committed while it ran.
                if ($key -and (Get-PassKey) -eq $key) { Add-Content $passFile "$key $($r.Name) $([datetime]::UtcNow.Ticks)" -Encoding ascii }
            }
        }
    }
} finally {
    $env:CAIRN_TAPE_CHECK_BUILT = $null
    Remove-Item -Recurse -Force $logs -ErrorAction SilentlyContinue
}
if ($failed) { Write-Host "check-touched: FAILED: $($failed -join ', ') ($([int]$total.Elapsed.TotalSeconds) s)"; exit 1 }
Write-Host "check-touched: OK ($([int]$total.Elapsed.TotalSeconds) s)"
