# Dot-source this: builds the binding check and runs it (CLAUDE.md here).
. (Join-Path $PSScriptRoot '..\..\src\Cairn.Mods\game-copies.ps1')

# Builds the tool; the game copy only lends its 0Harmony.dll to the compiler. Returns the dll.
function Build-BindingCheck([string]$GameData) {
    dotnet build (Join-Path $PSScriptRoot 'BindingCheck.csproj') -c Release --nologo -v q "-p:GameData=$GameData" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'the binding check does not build' }
    Join-Path $PSScriptRoot 'bin\Release\net9.0\BindingCheck.dll'
}

# One mod DLL on one game, in a process of its own (it runs some of the game's and the mod's code). Returns the lines;
# $LASTEXITCODE is 0 only when it fits.
function Invoke-BindingCheck([string]$Tool, [string]$Data, [string]$Line, [string]$Dll) {
    $ErrorActionPreference = 'Continue'
    & dotnet $Tool $Data $Line (Join-Path $PSScriptRoot 'optional-names.txt') $Dll 2>&1 | ForEach-Object { "$_" } |
        Where-Object { $_ -match '\S' -and $_ -notmatch '^SentryGodotInitializer' }
}
