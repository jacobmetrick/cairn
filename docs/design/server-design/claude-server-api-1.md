# Cairn Server: API (draft 1)

Written by Claude on 2026-12-28 for version 1 and the public links of 1.1. It follows [`gemini-server-design-3.md`](gemini-server-design-3.md) ("the design").

**The `.proto` files are the spec.** This document covers what they can't say: files, sign-in pages, errors and rules for clients. The database is described in
[`claude-server-database-1.md`](claude-server-database-1.md). Clients never depend on it.

| File | Contents |
|---|---|
| [`info.proto`](../../../server/proto/cairn/v1/info.proto) | Version, limits, server ID |
| [`sign_in.proto`](../../../server/proto/cairn/v1/sign_in.proto) | Starting a sign-in and waiting for it |
| [`account.proto`](../../../server/proto/cairn/v1/account.proto) | Who am I, storage, tokens and their rights |
| [`runs.proto`](../../../server/proto/cairn/v1/runs.proto) | Runs, uploading, deleting, syncing |
| [`admin.proto`](../../../server/proto/cairn/v1/admin.proto) | Users, limits, blocking |
| [`links.proto`](../../../server/proto/cairn/v1/links.proto) | Public links (1.1) |
| [`search.proto`](../../../server/proto/cairn/v1/search.proto) | Search and statistics (1.2) |

## 1. All calls

| Call | Address | Right |
|---|---|---|
| `GetInfo` | `GET /v1/info` | No token |
| `StartSignIn`, `PollSignIn` | `POST /v1/sign-ins`, `POST /v1/sign-ins:poll` | No token |
| `GetMe`, `SignOut` | `GET /v1/me`, `POST /v1/me:signOut` | Any token |
| `ListTokens`, `CreateToken`, `RevokeToken` | `GET`, `POST /v1/tokens`, `DELETE /v1/tokens/{id}` | Tokens |
| `CheckFiles` | `POST /v1/files:check` | Runs |
| Send, fetch a file | `PUT`, `GET /v1/files/{sha256}` | Runs |
| `RegisterTapes`, `RegisterRunFiles` | `POST /v1/tapes:register`, `POST /v1/run-files:register` | Runs |
| `ListRuns`, `GetRun` | `GET /v1/runs`, `GET /v1/runs/{id}` | Runs |
| `SetMine`, `TrashRuns`, `RestoreRuns` | `POST /v1/runs:setMine`, `:trash`, `:restore` | Runs |
| `PurgeRuns`, `EmptyTrash` | `POST /v1/runs:purge`, `POST /v1/trash:empty` | Purge |
| `ListChanges` | `GET /v1/changes` | Runs |
| Export all of my data | `GET /v1/me/export` | Runs |
| `ListUsers`, `GetUser` | `GET /v1/admin/users`, `GET /v1/admin/users/{id}` | Admin |
| `SetUserLimit`, `BlockUser`, `UnblockUser`, `RevokeUserTokens`, `RemoveUser` | `POST /v1/admin/users/{id}:setLimit`, `:block`, `:unblock`, `:revokeTokens`, `:remove` | Admin |
| `ListUploadProblems` | `GET /v1/admin/upload-problems` | Admin |
| `SearchRuns` (1.2) | `POST /v1/runs:search` | Runs |
| `GetStatistics` (1.2) | `POST /v1/runs:statistics` | Runs |
| `AnnotateRun` (1.2) | `POST /v1/runs/{id}:annotate` | Runs |
| `CreateLink`, `ListLinks`, `WithdrawLink` (1.1) | `POST`, `GET /v1/links`, `DELETE /v1/links/{id}` | Links |

The command-line tool calls the same methods over gRPC-Web. The mod's token has only the "Runs" right.

## 2. Two choices to know about

**A run ID belongs to one user.** The design says a run has no owner. Here each user has their own entry for a run, with its own ID. Two players of one co-op run get two IDs and see each other under
`other_seats`. So "delete this run" can only mean the caller's files.

**Admins can't export someone's data over the API.** The design lets admins export a user's data, but also says they can't open other users' runs. An export would be a way around that. So users export their
own data, and the host has a command on the server, where they can read the disk anyway.

## 3. Rules for every call

- **Token:** `Authorization: Bearer <token>`. Never in an address.
- **Client:** `Cairn-Client: cairn-sync/1.0.0`. The server refuses versions older than `min_client_versions`, except for `GetInfo`.
- **JSON:** names are written `likeThis`. Large numbers (`int64`) are text: `"43000"`. Times look like `2026-12-12T18:26:40Z`.
- **A POST always has a body,** at least `{}`.
- **Unknown fields** are ignored, both ways. A client takes an unknown value of a list of choices as "unspecified".
- **The server refuses choices it doesn't know,** with 400. So a client checks `features` before it uses something newer than version 1.
- **IDs and page tokens** are opaque. A page token only works with the same filter.
- **File names** on `RegisterTapes` and `RegisterRunFiles` must be plain base names (no `/`, `\`, `..`, control characters, or overlong names). Otherwise that one item gets `BAD_NAME`, and the rest of the call still counts. Clients also validate file names before writing to disk.
- **Repeating a call is safe,** except `CreateToken` and `CreateLink`, which make another one.

## 4. Files

| Call | Details |
|---|---|
| `PUT /v1/files/{sha256}` | The bytes as they are, with `Content-Length`, else 411 (also enforced while streaming, never trusting the header alone). Answers 204, whether or not anyone had the file before. Retrying a file the caller already uploaded renews its day and answers 204 even at full storage |
| `GET /v1/files/{sha256}` | Only the caller's own files, else 404. With `ETag`, parts (`Range`), and always as a download |
| `GET /v1/me/export` | A zip with all tapes and `.run` files, the trash included, and a list as JSON |
| `GET /s/{token}/{name}.cairn` (1.1) | The public link. No sign-in, 60 requests a minute from one address. Only the token counts, the name is for the program that saves the file. `Cache-Control: no-store`, so that withdrawing works at once. 404 when withdrawn or ended, while the run is in the trash or the user blocked, and when the host switched links off |
| `GET /healthz` | For Docker. Says nothing but whether the server and its database work |

`{sha256}` is 64 lower-case hexadecimal characters.

**Uploading:**

1. `CheckFiles` with up to `max_check_items` files. For tapes, include `content_hash` and `recompressed`, so a recording the server already holds in equal or better compression isn't sent again, while a newly recompressed copy is still requested (`NEEDED`) if the server only holds an unrecompressed one.
2. `PUT` the ones marked `NEEDED`.
3. `RegisterTapes` or `RegisterRunFiles`, within a day.
4. Look at each result. Only `NOT_SENT` is worth trying again at once.

`src/Cairn.Client` does all of this for the mod and the command-line tool.

## 5. Signing in

1. `StartSignIn` gives a code for people, an address and a secret.
2. The client shows the code and opens the address, `https://<server>/connect?code=…`. Where the game can't open a link (before v0.115), it shows `https://<server>/connect`
   for the player to type. That page asks for the code. Wrong codes are limited per address.
3. The browser goes to the provider and comes back to `/signin-oidc`. That is the address to enter at the provider.
4. The page names the client, computer, profile, user and rights, and shows the code. It warns if the sign-in was started from another internet address than the browser's, and asks for admin rights with a box of their own. The buttons are **Connect**, **Cancel** and **Use another account**. Only pressing Connect approves anything.
   **Use another account** signs the user out at the provider first, by its standard address or one from the settings, and the page says so.
5. The client calls `PollSignIn` with the secret, not faster than the server says. With `DONE` it gets the token, once.

- A sign-in ends after 10 minutes. The code is eight letters that are hard to confuse; small letters, spaces and a missing dash are fine.
- The limits per address and minute: 20 sign-ins started, 300 polls, 40 page views.
- Connecting the same profile on the same computer again replaces its token.
- A blocked user, or one the settings don't let in, sees that on the page, and the client gets `REFUSED`.
- **Admin rights** are asked for as a right, for example by `cairn-cli login --admin`. They end after a day. The rest of the token stays.

## 6. Syncing

1. `GetInfo`. If `server_id` is new, set `after` to 0.
2. `ListChanges(after)`. Check `server_id` again, as the server may have been restored in between.
3. Apply the changes, **then** remember `next_after`. If the client stops in between, it only does some work twice.
4. Repeat while `more` is true.

- **`run`:** fetch tapes that are missing here. With `trash_time`, remove the copies.
- **`purged`:** remove the copies, **unless** `merged_into_run_id` is set. Then move them to that run and delete nothing. The surviving run's own entry says which files it has. That entry usually comes first, but not always: if the run changes again before the client asks, it moves behind the `purged` one.
- **Same `content_hash`, other `sha256`:** the server now has a better compressed copy. A client that has the recording needn't fetch it again.
- **`AFTER_TOO_HIGH`:** start again from 0.
- **After a new `server_id`,** copies the server doesn't mention are kept, and the Recorder's tapes are offered again with `CheckFiles`.

## 7. Errors

JSON and plain HTTP calls answer errors in the same form:

```json
{"code": 5, "message": "No such run.", "details": [
  {"@type": "type.googleapis.com/google.rpc.ErrorInfo", "reason": "NOT_FOUND", "domain": "cairn", "metadata": {}}]}
```

A client decides by `reason`, never by `message`. If there is no reason, for example for broken JSON or an unknown address, it goes by the HTTP status.

| Reason | HTTP | gRPC | What a client does |
|---|---|---|---|
| `BAD_REQUEST` | 400 | InvalidArgument | It is a bug: write it to the log |
| `WRONG_HASH` | 400 | – | Read the file again and send it once more |
| `AFTER_TOO_HIGH` | 400 | OutOfRange | Sync from the start |
| `CLIENT_TOO_OLD` | 400 | FailedPrecondition | Tell the player to update, then stop |
| `NOT_SHAREABLE` (1.1) | 400 | FailedPrecondition | Say why: the tape may hold account IDs, can't be read yet or is in the trash, the user has 1000 links, or the host switched links off |
| `NO_SIGN_IN` | 400 | FailedPrecondition | Say that the server's host hasn't set up signing in yet |
| `TOKEN_ENDED` | 401 | Unauthenticated | Ask for a new sign-in. Also when the token was revoked or the user blocked |
| `RIGHT_MISSING` | 403 | PermissionDenied | Say which right is missing (`metadata.right`) |
| `NOT_FOUND` | 404 | NotFound | Also for things that belong to others |
| `FILE_TOO_BIG` | 413 | – | Don't try again |
| `CALL_TOO_BIG` | 413 | ResourceExhausted | Send fewer items at once |
| `TOO_SLOW` (1.2) | 503 | Unavailable | A search took too long: ask for less at once |
| `INTERNAL` | 500 | Internal | Try again later. The server's log says more |
| `TOO_MANY_REQUESTS` | 429 | ResourceExhausted | Wait as long as `Retry-After` says |
| `STORAGE_FULL` | 507 | – | Keep the file, tell the player once, try again later |
| `UNAVAILABLE` | 503 | Unavailable | Try again later, with growing pauses |

## 8. Changing the API later

- **Within `v1` things are only added.** Numbers and names are never reused or given another meaning.
- **Version 2 fits in:** search and statistics are a service of their own (section 10), as the address of `ListRuns` can't hold a filter.
- **Game versions and mods** use the same two steps, with their own `Register…` calls, and get resumable uploads.

## 9. What was tried

I compiled the files into a throwaway server on .NET 9 and called it:

- All 30 calls are reachable under the addresses above, and none gets in another's way.
- Files, JSON forms, lists, unknown fields and the error form behave as described, the error's reason also over gRPC-Web.

This gave three points for the implementation:

- **Register the error type** (`TypeRegistry` with `ErrorInfo`). Without it, an error with details becomes an empty 500.
- **The gRPC-Web client must ask for HTTP/1.1.** Otherwise it tries HTTP/2 and fails on a plain port.
- **Limits, tokens and rights** exist since phase 1, the runs since phase 2, and sign-in, admins and the export since phase 3, all with their own tests. Public links exist since phase 5. A client asks for the right `LINKS` only if `features` has `links`.

## 10. Search (1.2)

A client looks for `search` in `GetInfo`'s `features` first. `SearchRuns` takes a `filter` of conditions, a `query` as people type it, or both; all must fit. The conditions are described in
[`search.proto`](../../../server/proto/cairn/v1/search.proto).

- **Only the caller's own seat** counts for cards, relics, potions, badges and rest sites. `any_character` looks at everybody's character.
- **Not known is neither yes nor no.** A run whose cards the server doesn't know fits neither "with this card" nor "without". `runs_read` and `runs_total` say whether the server is still reading.
- **Names** are the game's model IDs, in capitals or not. Without a dot, the kind is put in front: `bash` is `CARD.BASH`. A star at the end stands for anything. Badges and rest site choices have no kind in front.
- **Cards and fights that the game renamed** are found by today's name.
- **`floors`** says where on the way it was, for conditions about items, fights and events, but not for those turned around, and names the tapes that can be played from there.
- **Limits:** 50 conditions, 50 names in each, 200 characters in a name, 1000 in the query, five seconds (`Cairn__Limits__MostSearchSeconds`), one search at a time for each user.
- **A page token** only fits the same question in the same order.

### What a query may say

Words with a space between them must all fit. A comma means "or", a minus in front "not", and quotes keep words together: `char:ironclad,silent -card:bash relic:"burning blood"`.

| Word | |
|---|---|
| `char:`, `anychar:` | The caller's character, anybody's |
| `result:` | `win`, `loss`, `abandoned` |
| `asc:`, `players:`, `floor:`, `score:`, `time:` (minutes) | `15`, `15-20`, `15-`, `-20` |
| `date:` | `2026`, `2026-12`, `2026-12-24`, or two of them with `..` between, in the time zone of `utc_offset_minutes` |
| `mode:` | `standard`, `daily`, `dread`, `blitz` or `custom`. A custom game is only `custom`, whichever mode it is based on |
| `version:`, `seed:`, `modifier:` | A name |
| `card:`, `relic:`, `potion:`, `badge:` | There at the end. `card:bash+` is upgraded at least once, `card:bash+4` at least four times. `badge:elite+silver` is silver or better |
| `rest:` | Chosen at a rest site |
| `picked:`, `skipped:`, `bought:`, `removed:`, `upgraded:`, `used:`, `had:` | A card, relic or potion on the way. Bought ones are picked too; `had:` is at any time, however it came |
| `endedby:`, `met:` | The fight or event that ended the run, or one on the way |
| `custom:`, `tape:`, `branch:`, `mine:`, `star:` | `yes` or `no` |
| `computer:`, `note:` | The name of a computer, a part of the note |

A word that isn't understood gives `BAD_REQUEST`, and the message names it and says what could stand there. It is written for the person who typed it.

**Stars and notes:** `AnnotateRun` sets them, and `Run` has them everywhere, so that they sync and are in the export. A note has at most 1000 characters; if two entries turn out to be one run, both notes stay, one below the other.

## 11. Statistics (1.2)

A client looks for `statistics` in `features`. `GetStatistics` counts the runs that fit a filter or a query, as in section 10, and groups them `by` one thing. The numbers are described in
[`search.proto`](../../../server/proto/cairn/v1/search.proto).

- **What counts:** the caller's own runs that are over. Runs made by Take over, custom games and runs marked "not mine" are left out, unless `every_kind` is set or the question itself names them, as `custom:yes` and `mode:custom` do. By mode, custom games are always counted, as a mode of their own.
- **Solo and co-op** are never counted together: each has a group of its own. **Abandoned runs** are counted, but are no part of a win rate.
- **A win rate has a range** (Wilson's, 95 %). A client should show it, or at least the number of runs: three wins of three is a rate of 100 % and a range of 44 to 100 %.
- **By card, relic or potion,** `runs` are those in which it was taken, `skipped` those in which it was offered and never taken, `at_end` those that had it at the end. A card can be taken twice in a run: `offered` and `picked` count each time.
- **`known_runs`** are those whose cards and choices the server knows. A co-op run is only known once it is clear which player the caller is.
- **By teammate:** the users of this server who uploaded their seat of the same run. Counted from the caller's runs alone.
- **Limits:** those of a search, and both share the one that a user may have under way. At most 1000 groups.

## 12. To confirm

1. The two choices in section 2.
2. **Numbers,** all changeable by the host: 8 MiB for a file (the format's own limit), 100 files per registration, 1,000 per check, 200 runs per page.
