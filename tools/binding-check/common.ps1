# Dot-source this: builds the binding check and runs it (CLAUDE.md here).
. (Join-Path $PSScriptRoot '..\..\src\Cairn.Mods\game-copies.ps1')

# Builds the tool; the game copy only lends its 0Harmony.dll to the compiler. Returns the dll.
function Build-BindingCheck([string]$GameData) {
    # One build at a time: recorder\, playback\ and tools\ each build it in their T0, side by side (tools\check-touched.ps1).
    # Only the first one writes the dll; for the others it is up to date.
    $turn = New-Object Threading.Mutex $false, ('cairn-binding-check-' + ($PSScriptRoot -replace '[\\/:]', '_').ToLowerInvariant())
    try { [void]$turn.WaitOne() } catch [Threading.AbandonedMutexException] { }
    try {
        dotnet build (Join-Path $PSScriptRoot 'BindingCheck.csproj') -c Release --nologo -v q "-p:GameData=$GameData" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'the binding check does not build' }
    } finally { $turn.ReleaseMutex(); $turn.Dispose() }
    Join-Path $PSScriptRoot 'bin\Release\net9.0\BindingCheck.dll'
}

# One mod DLL on one game, in a process of its own (it runs some of the game's and the mod's code). Returns the lines;
# $LASTEXITCODE is 0 only when it fits.
function Invoke-BindingCheck([string]$Tool, [string]$Data, [string]$Line, [string]$Dll, [string]$CompiledAgainst, [string]$OptionalFile, [string]$UsedOut) {
    $ErrorActionPreference = 'Continue'
    if (-not $CompiledAgainst) { $CompiledAgainst = Join-Path (Resolve-CompileGame) 'data_sts2_windows_x86_64' }
    if (-not $OptionalFile) { $OptionalFile = Join-Path $PSScriptRoot 'optional-names.txt' }
    $cli = @($Tool, $Data, $Line, $OptionalFile, (Join-Path $CompiledAgainst 'sts2.dll'), $Dll)
    if ($UsedOut) { $cli += $UsedOut }
    & dotnet @cli 2>&1 | ForEach-Object { "$_" } |
        Where-Object { $_ -match '\S' -and $_ -notmatch '^SentryGodotInitializer' }
}

# Canonical entries from an optional-names file that apply to $ModName (unscoped entries plus "$ModName: ...").
function Get-ExpectedOptionalNames([string]$OptionalFile, [string]$ModName) {
    foreach ($raw in Get-Content $OptionalFile) {
        $line = ($raw -split '#', 2)[0].Trim()
        if (-not $line) { continue }
        if ($line -match '^([^:]+):(?!:)(.+)$') {
            if ($Matches[1].Trim() -ne $ModName) { continue }
        }
        $line
    }
}
