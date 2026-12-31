<#
A mod's texts in each language (src\Cairn.Mods\Texts.cs), run by its T0: every language file has English's keys and {0} places and no
empty text, every key the code names exists and every key is named, the manifest's description is the English one, and each
translation was made from the English as it is now (zhs.from.json: key and a hash of its English).

  powershell -ExecutionPolicy Bypass -File tools\texts-check.ps1 -Mod playback|recorder|sync|history [-Reviewed]

-Reviewed: after translating new or changed texts, records that they match today's English.
#>
param([Parameter(Mandatory)][ValidateSet('playback', 'recorder', 'sync', 'history')][string]$Mod, [switch]$Reviewed)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$name = @{ playback = 'CairnPlayback'; recorder = 'CairnRecorder'; sync = 'CairnSync'; history = 'CairnHistory' }[$Mod]
$src = Join-Path $root "$Mod\src\$name"
$dir = Join-Path $src 'Texts'
$bad = New-Object Collections.Generic.List[string]

function Read-Table([string]$file) {
    $text = [IO.File]::ReadAllText($file, [Text.Encoding]::UTF8)
    $t = New-Object 'Collections.Generic.Dictionary[string,string]' ([StringComparer]::Ordinal)
    foreach ($p in ($text | ConvertFrom-Json).PSObject.Properties) { $t[$p.Name] = [string]$p.Value }
    # ConvertFrom-Json keeps the last of two equal keys without a word.
    $named = [regex]::Matches($text, '(?m)^\s*"([^"]+)"\s*:').Count
    if ($named -ne $t.Count) { $bad.Add("$(Split-Path $file -Leaf): $named lines with a key, $($t.Count) keys (one twice, or two on a line)") }
    , $t
}
function Get-Places([string]$s) { (@([regex]::Matches($s, '\{\d+\}') | ForEach-Object Value | Sort-Object -Unique)) -join ' ' }
function Get-Hash8([string]$s) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($s))[0..3] | ForEach-Object { $_.ToString('x2') }) } finally { $sha.Dispose() }
}

$eng = Read-Table (Join-Path $dir 'eng.json')
foreach ($k in $eng.Keys) { if (-not $eng[$k]) { $bad.Add("eng.json: $k is empty") } }
$others = @(Get-ChildItem $dir -Filter '???.json' | Where-Object Name -ne 'eng.json')
foreach ($f in $others) {
    $t = Read-Table $f.FullName
    $lang = $f.BaseName
    foreach ($k in $eng.Keys) {
        if (-not $t.ContainsKey($k)) { $bad.Add("${lang}: $k is missing"); continue }
        if (-not $t[$k].Trim()) { $bad.Add("${lang}: $k is empty") }
        if ((Get-Places $eng[$k]) -ne (Get-Places $t[$k])) { $bad.Add("${lang}: $k has the places $(Get-Places $t[$k]), English $(Get-Places $eng[$k])") }
    }
    foreach ($k in $t.Keys) { if (-not $eng.ContainsKey($k)) { $bad.Add("${lang}: $k is not in eng.json") } }
    $fromFile = Join-Path $dir "$lang.from.json"
    if ($Reviewed) {
        $lines = @($eng.Keys | ForEach-Object { '  "' + $_ + '": "' + (Get-Hash8 $eng[$_]) + '"' })
        [IO.File]::WriteAllText($fromFile, "{`n" + ($lines -join ",`n") + "`n}`n", (New-Object Text.UTF8Encoding $false))
        Write-Host "texts-check: ${Mod}: $lang recorded as made from today's English"
    }
    $from = if (Test-Path $fromFile) { Read-Table $fromFile } else { @{} }
    foreach ($k in $eng.Keys) {
        if (-not $from.ContainsKey($k) -or $from[$k] -ne (Get-Hash8 $eng[$k])) { $bad.Add("${lang}: the English of $k changed or is new: update the translation, then run tools\texts-check.ps1 -Mod $Mod -Reviewed") }
    }
}

# Every key the code names: a literal whose first part is one of the keys' first parts.
$heads = @{}; foreach ($k in $eng.Keys) { $heads[$k.Split('.')[0]] = $true }
$code = @(Get-ChildItem $src, (Join-Path $root 'src\Cairn.Mods') -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' })
$named = @{}
foreach ($f in $code) {
    foreach ($m in [regex]::Matches([IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8), '"([a-z_]+(?:\.[a-z0-9_]+)+)"')) {
        $k = $m.Groups[1].Value
        $named[$k] = $true
        if ($heads[$k.Split('.')[0]] -and -not $eng.ContainsKey($k) -and $k -notmatch '\.(json|log|tsv|txt|png)$') { $bad.Add("$($f.Name) names $k, which is not in eng.json") }
    }
}
foreach ($k in $eng.Keys) { if (-not $named[$k]) { $bad.Add("eng.json: no code names $k") } }
$manifest = [IO.File]::ReadAllText((Join-Path $root "$Mod\content\$name\$name.json"), [Text.Encoding]::UTF8) | ConvertFrom-Json
if ($manifest.description -cne $eng['mod.description']) { $bad.Add('eng.json: mod.description is not the manifest''s description') }

if ($bad.Count) { $bad | Select-Object -Unique | ForEach-Object { Write-Host "texts-check: ${Mod}: $_" }; exit 1 }
Write-Host "texts-check: ${Mod}: OK ($($eng.Count) texts, $(@($others | ForEach-Object BaseName) -join ', '))"
