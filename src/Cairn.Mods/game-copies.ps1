# Dot-source this: the game versions one build of each mod runs on (Cairn.Mods.props, CairnGameLines) and where copies of
# those games are (sts2-envs\builds\vX.Y.Z beside the checkout, or $env:STS2_ENVS). Never the installed game.

function Get-CairnGameLines {
    $props = [xml](Get-Content (Join-Path $PSScriptRoot 'Cairn.Mods.props') -Raw)
    @(($props.Project.PropertyGroup.CairnGameLines | Where-Object { $_ } | Select-Object -First 1).Trim() -split '\s+')
}

# The sts2-envs\builds folder, or $null.
function Find-GameBuilds {
    $envs = $env:STS2_ENVS
    if (-not $envs) {
        $d = $PSScriptRoot
        while ($d -and -not (Test-Path (Join-Path $d 'sts2-envs\builds'))) { $d = Split-Path $d -Parent }
        if ($d) { $envs = Join-Path $d 'sts2-envs' }
    }
    if ($envs -and (Test-Path (Join-Path $envs 'builds'))) { Join-Path $envs 'builds' }
}

# The complete game copies of one line (or all lines) in a builds folder, newest patch first.
function Get-GameCopies([string]$Builds, [string]$Line) {
    $lines = if ($Line) { @($Line) } else { Get-CairnGameLines }
    foreach ($l in $lines) {
        Get-ChildItem $Builds -Directory | Where-Object {
            $_.Name -match "^v$([regex]::Escape($l))\.\d+$" -and (Test-Path (Join-Path $_.FullName 'data_sts2_windows_x86_64\sts2.dll'))
        } | Sort-Object { [int]($_.Name -split '\.')[-1] } -Descending | ForEach-Object {
            [pscustomobject]@{ Line = $l; Name = $_.Name; Path = $_.FullName; Data = Join-Path $_.FullName 'data_sts2_windows_x86_64' }
        }
    }
}

# The game copy the mods compile against: the newest line's. GamePath is any copy in a builds folder: itself when it is of
# that line, else the newest line's copy beside it (an env of an older game takes the same build).
function Resolve-CompileGame([string]$GamePath) {
    $newest = (Get-CairnGameLines)[-1]
    if ($GamePath) {
        $GamePath = (Resolve-Path $GamePath).Path
        if ((Split-Path $GamePath -Leaf) -match "^v$([regex]::Escape($newest))\.\d+$") {
            if (-not (Test-Path (Join-Path $GamePath 'data_sts2_windows_x86_64\sts2.dll'))) { throw "No data_sts2_windows_x86_64\sts2.dll in $GamePath" }
            return $GamePath
        }
        $builds = Split-Path $GamePath -Parent
    } else { $builds = Find-GameBuilds }
    $copy = if ($builds) { Get-GameCopies $builds $newest | Select-Object -First 1 }
    if (-not $copy) { throw "The mods compile against game v$newest, and there is no copy of it (vX.Y.Z) in $(if ($builds) { $builds } else { 'sts2-envs\builds (not found)' })." }
    $copy.Path
}
