# Back time with the new Playback (design 11.4 and 12.1, "Back time"), game v0.114.0, headless and muted, in sts2-envs
# envs of the new world (-World cairn). One check launch per row of the cases file (new-back-cases.tsv): the row's tape
# replays from its start with --cairn-check-back=SPEC (playback/CLAUDE.md "Back"), makes its Backs, and plays on, every
# check on, to its end. Solo rows run one after another in env NAME (timed); co-op rows in NAME-coop (not timed: their
# teammate messages replay slowly). Each env's checks\back-*.tsv has one row per Back; parse_new_back.py reads NAME's.
# Run by measures.ps1 -Measure newback, or by hand with -Only ID[,ID] for a test.
param(
    [Parameter(Mandatory)][string]$Mods,      # a folder holding the new CairnPlayback build (playback\build.ps1 -OutDir)
    [Parameter(Mandatory)][string]$Tapes,     # the .cairn route-A re-records (a row's tape: the first file of its seed)
    [Parameter(Mandatory)][string]$Sts2Envs,
    [string]$Cases = (Join-Path $PSScriptRoot 'new-back-cases.tsv'),
    [string]$Name = 'cn-back',
    [string[]]$Only = @()
)
$ErrorActionPreference = 'Stop'
$rows = @(Get-Content $Cases | Where-Object { $_ -and -not $_.StartsWith('#') } | ConvertFrom-Csv -Delimiter "`t")
if ($Only) { $rows = @($rows | Where-Object { $_.id -in $Only }) }
$fail = 0
Push-Location $Sts2Envs
try {
    $fresh = @{}
    foreach ($row in $rows) {
        $envName = if ($row.coop -eq '1') { "$Name-coop" } else { $Name }
        if (-not $fresh.ContainsKey($envName)) {
            if (-not (Test-Path "envs\$envName")) {
                & .\sts2env.ps1 new $envName -World cairn -Version v0.114.0 -Lean -CairnMods $Mods -Purpose 'Migration measures: the new Playback''s Back time' | Out-Null
            } else {
                & .\sts2env.ps1 mods $envName -CairnMods $Mods | Out-Null
            }
            # One sweep's results per env: the parser reads every back-*.tsv there.
            Get-ChildItem "envs\$envName" -Recurse -Filter 'back-*.tsv' -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match 'cairn-playback|cairnplayback-' } | Remove-Item
            $fresh[$envName] = $true
        }
        $tape = Get-ChildItem $Tapes -Filter "$($row.tape)*.cairn" | Sort-Object Name | Select-Object -First 1
        if (-not $tape) { Write-Warning "$($row.id): no $($row.tape)*.cairn in $Tapes"; $fail++; continue }
        $global:LASTEXITCODE = 0
        $envTapes = Join-Path "envs\$envName" 'tapes'
        Get-ChildItem $envTapes -File | Remove-Item
        Copy-Item $tape.FullName $envTapes
        if (Test-Path "$($tape.FullName).tail") { Copy-Item "$($tape.FullName).tail" $envTapes }
        & .\sts2env.ps1 check $envName -PlaybackArgs "--cairn-check-back=$($row.spec)" | Out-Null
        $check = Get-ChildItem "envs\$envName" -Recurse -Filter 'check-*.txt' | Where-Object { $_.FullName -match 'cairn-playback|cairnplayback-' } |
            Sort-Object LastWriteTime | Select-Object -Last 1
        $line = if ($check) { Get-Content $check.FullName | Select-Object -Skip 2 -First 1 } else { 'no check file' }
        if ($line -notlike 'clean*') { $fail++ }
        Write-Host "$($row.id): $line"
    }
} finally { Pop-Location }
if ($fail) { Write-Warning "$fail Back case(s) not clean"; exit 1 }
