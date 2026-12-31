<#
Builds the mods and lays out one workspace each for Mega Crit's ModUploader, then checks them. It never uploads.

  powershell -ExecutionPolicy Bypass -File tools\stage-workshop.ps1 [-OutDir DIR]

-OutDir: default workshop-upload\ in the checkout (git-ignored). Each run remakes <OutDir>\recorder,
<OutDir>\playback, <OutDir>\sync and <OutDir>\history (each once it has a thumbnail): content\<ModId>\ (DLL, manifest, license), workshop.json, description.txt, image.png, and mod_id.txt
when <mod>\workshop\mod_id.txt is in git, so an upload updates the existing item. uploaded_content.txt (which the
uploader's status command reads) is kept from the last upload.

Exit code 1 if a check fails. tools\release.ps1 runs this; docs\RELEASE-CHECKLIST.md has every step.
#>
param([string]$OutDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $OutDir) { $OutDir = Join-Path $root 'workshop-upload' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$problems = @()

if (git -C $root status --porcelain) { $problems += 'uncommitted changes: the build would match no commit' }
foreach ($mod in @(@{ Folder = 'recorder'; Id = 'CairnRecorder' }, @{ Folder = 'playback'; Id = 'CairnPlayback' }, @{ Folder = 'sync'; Id = 'CairnSync' }, @{ Folder = 'history'; Id = 'CairnHistory' })) {
    $source = Join-Path $root "$($mod.Folder)\workshop"
    if (-not (Test-Path (Join-Path $source 'image.png'))) { Write-Host "$($mod.Id): left out, it has no thumbnail yet ($($mod.Folder)\workshop\image.png)"; continue }
    $space = Join-Path $OutDir $mod.Folder
    $content = Join-Path $space 'content'
    New-Item -ItemType Directory -Force $space | Out-Null
    if (Test-Path $content) { Remove-Item $content -Recurse -Force }
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "$($mod.Folder)\build.ps1") -OutDir $content
    if ($LASTEXITCODE) { throw "$($mod.Id): the build failed" }
    foreach ($name in 'workshop.json', 'description.txt', 'image.png') { Copy-Item (Join-Path $source $name) $space -Force }
    $idFile = Join-Path $source 'mod_id.txt'
    if (Test-Path $idFile) { Copy-Item $idFile $space -Force }

    # The uploader sends everything in content\, and the game reads every .json in it as a manifest.
    $files = @(Get-ChildItem $content -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($content.Length + 1) } | Sort-Object)
    $want = @("$($mod.Id)\$($mod.Id).dll", "$($mod.Id)\$($mod.Id).json", "$($mod.Id)\LICENSE.txt")
    if (($files -join '|') -ne ($want -join '|')) { $problems += "$($mod.Id): content holds $($files -join ', ')" }
    $dll = Join-Path $content $want[0]
    $bytes = [IO.File]::ReadAllBytes($dll)
    foreach ($text in [Text.Encoding]::ASCII.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes)) {
        if ($text -match '(?i)[a-z]:\\users\\|/home/|/Users/') { $problems += "$($mod.Id): the DLL holds a path of this computer" }
    }
    $manifest = Get-Content (Join-Path $content $want[1]) -Raw -Encoding utf8 | ConvertFrom-Json
    $dllVersion = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
    if ($dllVersion -ne $manifest.version) { $problems += "$($mod.Id): the DLL is $dllVersion, the manifest $($manifest.version)" }

    $page = Get-Content (Join-Path $space 'workshop.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $known = 'title', 'description', 'visibility', 'changeNote', 'tags', 'dependencies', 'contentDescriptors', 'minBranch', 'maxBranch'
    foreach ($key in $page.PSObject.Properties.Name) { if ($known -cnotcontains $key) { $problems += "$($mod.Id): the uploader has no workshop.json key $key" } }
    if ('private', 'public', 'unlisted', 'friends_only' -cnotcontains $page.visibility) { $problems += "$($mod.Id): visibility $($page.visibility)" }
    # Steam's limits: 8000 bytes of description; the uploader's README: an image under 1 MB.
    $description = (Get-Item (Join-Path $space 'description.txt')).Length
    if ($description -ge 8000) { $problems += "$($mod.Id): description.txt is $description bytes, Steam takes under 8000" }
    $image = (Get-Item (Join-Path $space 'image.png')).Length
    if ($image -ge 1000000) { $problems += "$($mod.Id): image.png is $image bytes, not under 1 MB" }

    $item = if (Test-Path (Join-Path $space 'mod_id.txt')) { "item $((Get-Content (Join-Path $space 'mod_id.txt') -Raw).Trim())" } else { 'a NEW item' }
    Write-Host "$($page.title) $($manifest.version), min game $($manifest.min_game_version): $($page.visibility), $item, tags $($page.tags -join ', '), branches '$($page.minBranch)'..'$($page.maxBranch)'"
    Write-Host "  $space"
    foreach ($f in $files) { Write-Host "  content\$f  $((Get-Item (Join-Path $content $f)).Length) bytes  $((Get-FileHash (Join-Path $content $f)).Hash.Substring(0, 16))" }
}
Write-Host "commit $(git -C $root rev-parse HEAD)"
foreach ($p in $problems) { Write-Host "PROBLEM: $p" }
if ($problems) { exit 1 }
Write-Host 'stage-workshop: OK (nothing uploaded)'
