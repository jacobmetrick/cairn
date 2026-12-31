<#
A Workshop release of the mods: the scripted steps of docs\RELEASE-CHECKLIST.md, which says what else to do.

  powershell -ExecutionPolicy Bypass -File tools\release.ps1 [-Mod recorder|playback|sync|history] [-Upload [-Rehearse]] [-Review]
                                                             [-SkipRegression REASON]

Without a switch it only checks: the commit is on origin/main, the versions and change notes are new, every T0 passes,
the last regression on solomon passed on this code, and both packages build (tools\stage-workshop.ps1). It ends with what
would go up.

-Upload: the same checks, then for each mod with a new version: uploads it, tags the commit (<mod>-v<version>, pushed),
  saves the package as a GitHub release (a draft while the item is not public), sets the Chinese text and compares both languages on Steam. ASK THE USER FIRST, each time.
-Rehearse: with -Upload, prints those steps in place of doing them.
-Review: only asks Mega Crit's review result of the last uploads.
-SkipRegression: release without a passed regression on this code; the reason goes into the tag.

A mod whose version has a tag already is left out, so after a failure half way the same command goes on with the rest.
The workspaces and the uploader are in the main checkout's workshop-upload\ (git-ignored), whichever worktree this runs in.
#>
param([ValidateSet('recorder', 'playback', 'sync', 'history')][string[]]$Mod = @('recorder', 'playback', 'sync', 'history'), [switch]$Upload, [switch]$Rehearse,
    [switch]$Review, [string]$SkipRegression)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# A new mod takes part once it has a thumbnail; asked for by name, it is an error without one.
foreach ($new in @($Mod | Where-Object { -not (Test-Path (Join-Path $root "$_\workshop\image.png")) })) {
    if ($PSBoundParameters.ContainsKey('Mod')) { throw "No thumbnail yet: $new\workshop\image.png" }
    $Mod = @($Mod | Where-Object { $_ -ne $new })
}
$space = Join-Path (Split-Path (git -C $root rev-parse --path-format=absolute --git-common-dir) -Parent) 'workshop-upload'
$uploader = Join-Path $space 'uploader-v0.4.0\ModUploader.exe'
$uploaderHash = 'e4ea133ccd20f6ee0ecd9bf1618d6f75c0bcdc98ff03566fa9bad93f87e4018d'   # in v0.4.0's ModUploader-win-x64.zip
$repo = 'jacobmetrick/cairn'
$envsRepo = 'jacobmetrick/sts2-envs'
$problems = @()

function Invoke-Script([string]$File, [string[]]$Arguments) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot $File) @Arguments | Out-Host
    $LASTEXITCODE -eq 0
}
function Invoke-Uploader([string]$Command, [string]$Name) {
    Push-Location $space   # it writes its log into the current folder
    try { & $uploader $Command -w (Join-Path $space $Name) | Out-Host; $LASTEXITCODE } finally { Pop-Location }
}

if (-not (Test-Path $uploader)) { throw "no uploader at $uploader (docs\RELEASE-CHECKLIST.md, `"Once per computer`")" }
if ((Get-FileHash $uploader).Hash -ne $uploaderHash) { throw "$uploader is not the v0.4.0 this script knows" }
if ($Review) { foreach ($m in $Mod) { [void](Invoke-Uploader status $m) }; exit 0 }

# The commit.
git -C $root fetch -q --tags origin
if ($LASTEXITCODE) { throw 'git fetch failed' }
if (git -C $root status --porcelain) { $problems += 'uncommitted changes' }
git -C $root merge-base --is-ancestor HEAD origin/main
if ($LASTEXITCODE) { $problems += 'HEAD is not on origin/main: merge and push first' }
$commit = git -C $root rev-parse HEAD

# The versions: a mod goes up when its version has no tag yet.
$going = @()
foreach ($m in $Mod) {
    $name = @{ recorder = 'CairnRecorder'; playback = 'CairnPlayback'; sync = 'CairnSync'; history = 'CairnHistory' }[$m]
    $version = [string](@(([xml](Get-Content (Join-Path $root "$m\src\$name\$name.csproj") -Raw)).Project.PropertyGroup.Version) -ne $null)[0]
    $tag = "$m-v$version"
    $last = @(git -C $root tag --list "$m-v*" --sort=-v:refname)[0]
    $page = Get-Content (Join-Path $root "$m\workshop\workshop.json") -Raw -Encoding utf8 | ConvertFrom-Json
    $note = $page.changeNote
    Write-Host "== $name $version (last released: $(if ($last) { $last } else { 'none' }))"
    if ($last) {
        $paths = "$m/src", "$m/build.ps1", "$m/content", "$m/workshop", 'src'
        $log = @(git -C $root log --oneline "$last..HEAD" -- $paths)
        if ($last -eq $tag) {
            Write-Host "  left out: $tag is released already$(if ($log) { "; $($log.Count) commits touched its files since, raise its <Version> to release them" })"
            continue
        }
        if ([version]$version -lt [version]($last -replace '^.*-v')) { $problems += "${name}: $version is older than $last" }
        Write-Host "  $($log.Count) commits since $last touched its files:"
        $log | ForEach-Object { Write-Host "    $_" }
        $oldNote = ((git -C $root show "${last}:$m/workshop/workshop.json") -join "`n" | ConvertFrom-Json).changeNote
        if ($note -eq $oldNote) { $problems += "${name}: changeNote in $m\workshop\workshop.json is still the one of $last" }
    }
    if (-not "$note".Trim()) { $problems += "${name}: no changeNote in $m\workshop\workshop.json" }
    Write-Host "  change note: $note"
    $going += [pscustomobject]@{ Mod = $m; Name = $name; Version = $version; Tag = $tag; Note = $note; Visibility = $page.visibility }
}
if (-not $going) { Write-Host 'release: nothing to release'; exit 0 }

# The last full regression on solomon (a schedule on main's tip), and whether the mods' code is newer than what it ran.
Write-Host '== the last regression on solomon'
$regression = 'none'
try {
    $run = gh run list -R $envsRepo --workflow solomon-cairn.yml --branch master --status completed -L 1 --json databaseId,conclusion,url | ConvertFrom-Json
    if ($LASTEXITCODE -or -not $run) { throw 'no finished run found' }
    $got = Join-Path ([IO.Path]::GetTempPath()) "cairn-release-$PID"
    try {
        gh run download $run.databaseId -R $envsRepo -n solomon-cairn-result -D $got
        if ($LASTEXITCODE) { throw "no result in $($run.url)" }
        $result = Get-Content (Join-Path $got 'result.json') -Raw -Encoding utf8 | ConvertFrom-Json
    } finally { Remove-Item -Recurse -Force $got -ErrorAction SilentlyContinue }
    if ("$($result.builds)" -notmatch 'cairn ([0-9a-f]{7,40})') { throw "no cairn commit named in $($run.url)" }
    $tested = $Matches[1]
    Write-Host "  $($result.when), $($result.tier), $(if ($result.pass) { 'passed' } else { 'FAILED' }): $($result.builds)"
    Write-Host "  $($run.url)"
    $newer = @(git -C $root log --oneline "$tested..HEAD" -- src recorder/src playback/src sync/src history/src)
    if ($LASTEXITCODE) { throw "commit $tested is not in this repository" }
    if ($run.conclusion -ne 'success' -or -not $result.pass -or $result.tier -ne 'cairn-full') { throw 'the last run is not a passed full one' }
    if ($newer) { throw "$($newer.Count) commits to the mods' code since it. Run it on this one: gh workflow run solomon-cairn.yml -R $envsRepo -f sha=$commit" }
    $regression = "passed on $tested, $($run.url)"
} catch {
    if ($SkipRegression) { $regression = "skipped: $SkipRegression ($($_.Exception.Message))"; Write-Host "  $regression" }
    else { $problems += "regression: $($_.Exception.Message)" }
}

Write-Host '== every T0'
if (-not (Invoke-Script 'check-touched.ps1' '-All')) { $problems += 'a T0 failed' }
Write-Host '== the packages'
if (-not (Invoke-Script 'stage-workshop.ps1' '-OutDir', $space)) { $problems += 'the packages: see stage-workshop above' }

foreach ($p in $problems) { Write-Host "PROBLEM: $p" }
if ($problems -and -not $Rehearse) { Write-Host "release: NOT ready ($($problems.Count) problems, nothing uploaded)"; exit 1 }
if (-not $Upload) { Write-Host "release: ready: $($going.Tag -join ', ') from $commit. -Upload sends them, with the user's yes."; exit 0 }

foreach ($g in $going) {
    $message = @("$($g.Name) $($g.Version) on the Steam Workshop", '', $g.Note, '',
        "Item: $((Get-Content (Join-Path $space "$($g.Mod)\mod_id.txt") -Raw).Trim())",
        "Uploaded: $([datetime]::UtcNow.ToString('yyyy-MM-dd HH:mm')) UTC",
        "$($g.Name).dll SHA-256: $((Get-FileHash (Join-Path $space "$($g.Mod)\content\$($g.Name)\$($g.Name).dll")).Hash.ToLowerInvariant())",
        "Regression: $regression")
    if ($Rehearse) {
        Write-Host "== would upload $($g.Name) $($g.Version), tag $commit as $($g.Tag), push it, save the package as a $(if ($g.Visibility -eq 'public') { 'PUBLIC' } else { 'draft' }) GitHub release, then set and compare the Steam texts. The tag:"
        $message | ForEach-Object { Write-Host "    $_" }
        continue
    }
    Write-Host "== uploading $($g.Name) $($g.Version)"
    if ((Invoke-Uploader upload $g.Mod) -ne 0) { Write-Host "release: STOPPED: the upload of $($g.Name) failed (docs\WORKSHOP-READINESS.md, `"What the uploader does`")"; exit 1 }
    $zip = Join-Path $space "releases\$($g.Name)-$($g.Version).zip"
    New-Item -ItemType Directory -Force (Split-Path $zip -Parent) | Out-Null
    & "$env:SystemRoot\System32\tar.exe" -a -c -f $zip -C (Join-Path $space "$($g.Mod)\content") $g.Name
    if ($LASTEXITCODE) { Write-Host "release: $zip was not made"; $problems += 'a package to keep' }
    $file = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllLines($file, [string[]]$message)
        git -C $root tag -a $g.Tag $commit -F $file --cleanup=verbatim
        if ($LASTEXITCODE) { Write-Host "release: STOPPED: $($g.Name) is UPLOADED but not tagged: tag $commit as $($g.Tag) before going on"; exit 1 }
        git -C $root push origin "refs/tags/$($g.Tag)"
        if ($LASTEXITCODE) { Write-Host "release: the tag is not pushed yet: git push origin refs/tags/$($g.Tag)"; $problems += 'a tag to push' }
        # The repository is public: until the item is too, its package stays in a draft, which only its writers see.
        # @() around the whole: an if hands back its one-item array as a bare string, which @draft passes letter by letter.
        $draft = @(if ($g.Visibility -ne 'public') { '--draft' })
        gh release create $g.Tag $zip -R $repo --verify-tag --title "$($g.Name) $($g.Version)" --notes-file $file @draft
        if ($LASTEXITCODE) { Write-Host "release: $zip is not on GitHub yet"; $problems += 'a GitHub release to make' }
    } finally { Remove-Item $file }
    # At once, so Mega Crit's review sees both changes together: a text change alone is reviewed again too.
    if (-not (Invoke-Script 'workshop-text\workshop-text.ps1' '-Mod', $g.Mod, '-Apply') -or
        -not (Invoke-Script 'workshop-text\workshop-text.ps1' '-Mod', $g.Mod, '-Verify')) {
        Write-Host "release: $($g.Name) is uploaded and tagged, its texts on Steam are not right: tools\workshop-text\README.md"; $problems += 'texts on Steam'
    }
}
if ($Rehearse) { Write-Host "release: rehearsed, nothing uploaded, tagged or changed on Steam ($($problems.Count) problems)"; exit ([int]($problems.Count -gt 0)) }
if ($problems) { Write-Host "release: uploaded, with work left: $($problems -join ', ')"; exit 1 }
Write-Host 'release: uploaded and tagged. Next: the steps after the upload in docs\RELEASE-CHECKLIST.md'
