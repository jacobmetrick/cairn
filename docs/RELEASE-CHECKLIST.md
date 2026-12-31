# Release checklist

For every upload of Cairn Recorder, Cairn Playback, Cairn Sync or Cairn History to the Steam Workshop, private or public. A mod's first upload
makes its item and is done by hand (`docs/WORKSHOP-READINESS.md`, "A new item"). `tools\release.ps1` does
the steps that can be scripted; this list is what makes a release complete. Background on the uploader, the review and the
item pages: `docs/WORKSHOP-READINESS.md`. **Every upload needs the user's yes, each time.**

**Cairn History finds the other two by their doors** (`playback/docs/TAPE-DOOR.md` from Playback 0.61.0, `sync/docs/SYNC-DOOR.md` from Sync 0.2.0). Upload Playback and Sync before it, or on the same day.

## 1. Prepare (in a worktree, then merged to main)

- [ ] What goes in is decided, and no session is in the middle of a fix that should be part of it.
- [ ] `<Version>` raised in the `.csproj` of each mod that goes up (a mod whose version is released already is left out).
- [ ] `changeNote` in that mod's `workshop\workshop.json` says what changed, for players.
- [ ] `description.txt` still true: features, game versions, numbers. Screenshots and video too, when the look changed.
- [ ] After any change to it: `description.schinese.txt` updated to match, checked by a back-translation that has not seen
      the English, then `tools\workshop-text\workshop-text.ps1 -Reviewed`. T0 fails until this is done.
- [ ] The mods' own texts are translated (T0's `tools\texts-check.ps1` fails on a new or changed one that is not). Big changes to
      them: read back by someone, or an agent, who has not seen the English.
- [ ] Merged to `main` and pushed.

## 2. Check

- [ ] The scripted checks end with "ready":
      ```powershell
      powershell -ExecutionPolicy Bypass -File tools\release.ps1
      ```
      It checks the commit, versions, change notes, every T0, the last solomon regression and both packages, and lists the
      commits since the last release. When the regression is older than the code, it prints the command that runs it on this
      commit (about 40 minutes).
- [ ] The regression runs the Linux game v0.114 only. What else changed has had its own game test: the other game versions,
      co-op, the overlay's looks, controller, the Chinese interface when texts or the layout changed (root `CLAUDE.md`, "Game tests").
- [ ] For a bigger change: played once in the real game, with the user.
- [ ] The user has read the change notes and said yes to this upload.

## 3. Upload

- [ ] Steam is running and signed in on this PC, and no game is open on the account on another computer.
- [ ] The upload:
      ```powershell
      powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Upload
      ```
      For each mod it uploads, tags the commit and saves the package on GitHub (below), sets the Chinese text and compares both languages on Steam. If it
      stops half way, fix what it names and run it again: mods already tagged are left out. `-Upload -Rehearse` prints the
      steps without doing them.

## 4. After the upload

- [ ] The review result is "Approved" for each mod (under an hour on 2026-12-18); if not, it names the rules:
      ```powershell
      powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Review
      ```
- [ ] Each item page looked at, in English and with `&l=schinese`: title, description, change note, pictures, and the
      visibility as intended.
- [ ] The subscribed copy loads in the real game and shows the new version.
- [ ] The GitHub release is there with its zip, and a draft unless the item is public.
- [ ] Once every mod of the release is approved: the Discord server told. First a preview, then with `post=true`; the user's yes to
      the upload covers it when they were told so, otherwise ask (`tools/announce/README.md`):
      ```powershell
      gh workflow run announce.yml -R jacobmetrick/cairn -f tags="recorder-v1.29.0 playback-v0.59.0"
      ```
- [ ] Bug reports fixed in this version answered.

A text change alone (`workshop-text.ps1 -Apply`) also sends the item back to "Waiting to be checked" (2026-12-19), so let text
changes wait for the next upload where they can.

## Cairn Server

The server and `cairn-cli` are released together, on GitHub instead of the Workshop: the image `ghcr.io/jacobmetrick/cairn-server`, and
a GitHub release with `cairn-cli` for Windows, Linux and Mac and the setup files. `.github/workflows/server-release.yml` does it all when
a tag is pushed. **Every such tag needs the user's yes, each time.**

- [ ] `<Version>` raised in `server/Directory.Build.props`, a part for it in `server/CHANGELOG.md` (written for hosts; it says so when they must
      change their setup files), and the download addresses in `server/deploy/README.md` changed to it.
- [ ] The workflow "Server release" passed on the branch. It builds and tries everything there and publishes nothing.
- [ ] Merged to `main` and pushed, with the user's yes to the release. From then on the guide names files that aren't there yet, so go on at once.
- [ ] The tag, on that commit of `main`:
      ```powershell
      git tag -a server-vX.Y.Z -m "Cairn Server X.Y.Z"
      git push origin server-vX.Y.Z
      ```
- [ ] The workflow passed, its last job too. If that one failed half way, run it again; a release that is there already has to be deleted first
      (only the release, never the tag).
- [ ] The first time only: the image's package is private at first. The user makes it public in the package's settings on GitHub.
- [ ] The guide followed as a stranger: the setup files and a `cairn-cli` download, and `docker pull` without being signed in.

## The code of a release


Each released version is a tag on the commit it was built from, pushed to origin: `recorder-v1.26.0`, `playback-v0.49.0`.
The tag's message holds the change note, the item, the upload time, the DLL's SHA-256 and the regression behind it.

```powershell
git tag --list "recorder-v*" "playback-v*"
git show --no-patch playback-v0.49.0
git worktree add .claude\worktrees\playback-0.49.0 playback-v0.49.0
```

The uploaded package is a zip on that tag's GitHub release (`gh release download playback-v0.49.0`), with a copy in the main
checkout's `workshop-upload\releases\`. This repository is public, so while a Workshop item is not, its releases are **drafts**:
only those who can write to the repository see them. Once the item's `visibility` is `public`, the script publishes them. The
drafts from before that are cleaned up when going public (next section).

Never move or delete a release tag. To undo a bad release, upload a new, higher version built from the old code.

## Going public: clean up the old releases (the user, 2026-12-19)

- [x] (done 2026-12-19) Before the items go public, delete every GitHub release but the newest of each mod. List them, show the user which ones
      go, and delete after their yes (it can't be undone; the local copies in `workshop-upload\releases\` stay):
      ```powershell
      gh release list -R jacobmetrick/cairn
      gh release delete <tag> -R jacobmetrick/cairn
      ```
      Without `--cleanup-tag`: the git tags stay, so the code of every release can still be found.
- [x] (done 2026-12-20) The newest one of each mod is published when its item is public: `gh release edit <tag> -R jacobmetrick/cairn --draft=false`.
- [ ] On Steam, keep both items and tidy the old entries on each item's "Change Notes" tab: reword any note that means nothing
      to players. An old version can't be deleted there, as far as we know (a Steam forum thread; Valve's docs name no way):
      its note can be edited, or the item reverted to it. **Don't press revert.** Subscribers get the latest version. Deleting the
      items for new ones was considered and turned down: new IDs, links, texts, pictures and review.

## Once per computer

`ModUploader-win-x64.zip` v0.4.0 from Mega Crit's GitHub releases, its SHA-256 compared with the release page, unpacked to
`workshop-upload\uploader-v0.4.0\` in the main checkout. `release.ps1` refuses any other build: for a newer uploader, read what
changed in its source, then change the path and hash there. The workspaces are beside it, and `uploaded_content.txt` in
them is what the review result is asked with, so don't delete that folder. `gh` must be signed in.
