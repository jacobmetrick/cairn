# Announcements in the Discord server

`announce.mjs` posts released versions to the Cairn Discord server's announcements channel: the change notes from the release
tags (what the user approved for the upload) and the Workshop links. It never links to GitHub and can't ping anyone.

It runs as the GitHub workflow **Announce on Discord** (`.github/workflows/announce.yml`), by hand only, **after Mega Crit has
approved every version named**; it can't check that itself. Without `post=true` it only prints the message in the run's log:

```powershell
gh workflow run announce.yml -R jacobmetrick/cairn -f tags="recorder-v1.29.0 playback-v0.59.0"
gh workflow run announce.yml -R jacobmetrick/cairn -f tags="recorder-v1.29.0 playback-v0.59.0" -f post=true
```

A mod's first version, whose change note is only "First version.", is announced as a new mod with the text in `first/MOD.txt`.

The same preview here: `node tools/announce/announce.mjs playback-v0.59.0`. Running it twice with `post=true` posts twice.
If a run says "no answer from Discord", look in the channel before running it again. In a Discord "Announcement" channel that other
servers follow, someone still has to click Publish there.

Set up once, by the server's owner: the channel's settings, Integrations, Webhooks, New Webhook, Copy Webhook URL; then save it in
this repository's settings, Secrets and variables, Actions, as `DISCORD_WEBHOOK_URL`. Whoever has that address can post in the
channel: never put it in a file, a chat or a log. If it leaks, delete the webhook in Discord and make a new one.

Test: `node tools/announce/test.mjs` (in tools' T0); it posts nothing outside this computer.
