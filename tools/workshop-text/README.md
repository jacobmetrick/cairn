# workshop-text

Puts the Simplified Chinese title and description on the two Workshop items, which Mega Crit's uploader can't do.

```powershell
powershell -ExecutionPolicy Bypass -File tools\workshop-text\workshop-text.ps1                        # compare, change nothing
powershell -ExecutionPolicy Bypass -File tools\workshop-text\workshop-text.ps1 -Mod recorder -Apply   # set the Chinese on one item
```

- **Source:** `<mod>/workshop/title.schinese.txt` and `description.schinese.txt`; the item is the one in `mod_id.txt`.
- **`-Apply` needs the user's yes each time.** It sends only the Chinese title and description, and only where they differ,
  then reads both languages back. It stops if the Chinese isn't what was sent or the English changed. Without `-English` it never
  sets English: the uploader does that from `workshop.json` and `description.txt`.
- **`-Apply -English`** sets the English title and description first, for a text change with no new build. Steam's own "Edit title &
  description" page failed at that on 2026-12-19 (its form sends no item ID).
- **`-Video ID`** adds the YouTube video with that ID to the items' pictures, if it isn't there, and reads it back. It needs the
  user's yes each time. Steam's own "Attach YouTube Video" form fails ("There was a problem accessing the item"), also for a public item (2026-12-20).
  **Video first, pictures after:** on 2026-12-21 pictures replaced on the website while the item waited for review were the old ones again after `-Video`. Steam then refuses the
  same file ("file upload failed: 29"): save it again so its bytes differ. Check the sizes on "Add/edit images & videos" at the end.
- **Steam** must be running and signed in as the items' owner; the tool uses that client and needs no password or key. It
  counts as running the game while it works (a few seconds), so have no game open on the account on another computer
  (`docs/WORKSHOP-READINESS.md`, "What the uploader does").
- **`-Verify`** is the comparison with exit code 1 unless Steam holds both languages as the files here (`tools\release.ps1`).
- **`-CheckFiles`** (in tools' T0) asks Steam nothing: the sizes, the machine translation note at the top, the same BBCode
  tags, links and game versions as in `description.txt`, and that the Chinese was reviewed since the English last changed.
- **`-Reviewed`** records that review, as the SHA-256 of `description.txt` in `description.schinese.reviewed`. Run it only after
  comparing the two texts and updating the Chinese.
- A language without a text reads as the default one, so "none yet" means the Chinese reads the same as the English.
- `Steamworks.NET.dll` and `steam_api64.dll` come from the newest game copy in `sts2-envs\builds`; neither is committed.
