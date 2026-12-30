# Cairn Server: database (draft 1)

Written by Claude on 2026-12-28, for version 1. It proposes the tables behind [the API](claude-server-api-1.md). The tables are in [`database/schema.sql`](database/schema.sql).

**This is internal.** Clients only see the API, so the tables can change at any time. In the code they come from EF Core's migrations. The SQL file is the plan they are checked against.

## 1. Tables

| Table | One row is | From the files again? |
|---|---|---|
| `server_state` | The server's ID, and whether cleaning up is paused | No |
| `users` | A user, by the provider's address and their ID there | No |
| `computers`, `tokens` | A computer, and a token as a hash | No |
| `sign_ins` | A sign-in under way | Not needed |
| `files` | A file on disk | No |
| `user_files` | "This user sent this file" | No |
| `runs` | One user's entry for one run | Yes, except the trash and the change number |
| `tapes`, `run_files` | A registered file, and what was read from it | Partly: not the name, the "not mine" mark and the upload time |
| `run_details`, `run_items`, `run_rooms` (plan 2) | What the game's own account of a run says: the user's own seat, each card, relic, potion and choice, each room. For search and statistics | Yes |
| `purged_runs`, `purge_marks` | What was deleted for good: for syncing, and for refusing new uploads | No |
| `upload_problems` | A refused upload, kept for 30 days | No |
| `links` (1.1) | A public link | No |

```mermaid
erDiagram
    users ||--o{ computers : has
    users ||--o{ tokens : has
    users ||--o{ user_files : sent
    files ||--o{ user_files : "sent by"
    users ||--o{ runs : has
    runs ||--o{ tapes : has
    runs ||--o| run_files : has
    user_files ||--o| tapes : "registered as"
    user_files ||--o| run_files : "registered as"
    runs ||--o{ runs : "taken over from"
    users ||--o{ purged_runs : deleted
    users ||--o{ purge_marks : deleted
    tapes ||--o{ links : "shared by"
```

**The database itself enforces same-user isolation:** a tape, `.run` file, branch link, or public link can only point to a run, tape, or file belonging to the same user. A mistake in the code can't mix up users there.

## 2. The counter

`ListChanges` relies on `users.change_counter`:

1. A change first raises the counter of its user. This locks the user's row, so a user's changes happen one after another.
2. It writes the new number into the run, or into `purged_runs`, in the same transaction.
3. `ListChanges` reads both tables in number order.

**Every run whose answer changes gets a new number,** not only the one the user touched: a teammate's run when a seat appears, goes into the trash or is marked "not mine", and a branch when its source arrives, is deleted or is merged. The database clears
`branch_source_run` by itself when a source is deleted, but doesn't raise the number, so the code does both before deleting.

If a change affects several users, as when a teammate uploads their seat, their rows are locked in the order of their IDs. Otherwise two such changes could block each other.

## 3. Matching

`match_key` is a hash, so that runs can be found quickly:

| Run | In the key | Compared as well |
|---|---|---|
| Solo | Seed, character, start time (to the second, which the game writes into tape and `.run` alike) | – |
| Co-op | Seed, characters, ascension, number of players | Start times at most 15 minutes apart, and the acts if both name them |

- **Teammates' seats aren't stored.** They are looked up when a run is read, so changing the 15 minutes needs no work on old data. For a user's own files, "work it all out again" does it. *(Note for v4 public instances: gate `other_seats` behind mutual trust or omit it so matching Daily seeds can't enumerate other users.)*
- **Two `.run` files are one run only with the same start time,** as every computer writes one per run. So two entries that each have one are never joined.
- "Not mine" tapes and runs in the trash never show up as a teammate's seat.
- If a new file shows that two entries are one run, they are joined. The surviving run gets its updated `change_number` *first*, then the merged ID goes into `purged_runs` with `merged_into` at the next `change_number` so a client usually reads them in that order. It can't rely on it, as a later change moves the surviving run behind. So a client never deletes files because of a merge ([API](claude-server-api-1.md), section 6). If only one of the two was in the trash, the joined run isn't.
- **Branch chains:** when a source run is uploaded *after* its branch, `runs_by_branch_source_hash` lets registration backfill `branch_source_run` and `branch_root_run`. The hash covers the source as it was when the player took over, so it doesn't match if that tape grew afterwards. Then the source's file name together with the seed decides. When a root run is purged, direct child branches are reparented as the new `branch_root_run` of their descendants so multi-level chains stay intact. `ListRuns(trash=false)` filters trashed branches out of `branches`, and surfaces untrashed branches as top-level runs whenever their root is in the trash.

## 4. Files on disk

- **Order:** when uploading, first the bytes, then the row. When cleaning up, first check that no user has the file, then delete the bytes and the row.
- **Both take the same lock on the hash.** Otherwise a clean-up could delete a file that is just being sent again.
- Storage used is the sum of a user's files. It is checked under the same lock on the user's row as the counter, so two uploads at once can't pass the limit together. Retrying a file already present in `user_files` renews `sent_at` and returns 204 before the limit check, so retries never fail at full storage. When `RegisterTapes` or `RegisterRunFiles` replaces a lesser copy (`REPLACED`), the superseded `user_files` row is deleted in the same transaction (if unreferenced by the user's other rows) so quota frees immediately.
- **Removing a user:** first runs, then tokens, then the user. The database refuses any other order.

**For EF Core:** `on delete set null (one column)` needs Postgres 15, and I found no way to express it in EF Core's model. Those two foreign keys probably need hand-written SQL in the migration.

## 5. Later versions

- **Search and statistics (2),** phase 6 built on 2026-12-30: `run_details`, `run_items` and `run_rooms` hold the user's own seat only. A worker fills them from the stored files, beside the calls.
  `runs.details_by` says which version of the reader did it; a change to a run's files or marks sets it to 0. None of it is part of what clients sync, so it never raises a change number.
  `run_files.players` holds the players as keyed hashes, sorted by their account IDs, and `server_state.player_key` the key. Which of them a user is isn't stored: it is worked out from the runs with a tape of their own.
  Phase 7 added `tapes.floors`, and `runs.starred` and `runs.note`. **The last two are in no file,** so only a backup keeps them.
- **Sharing with teammates (2):** tables for Steam accounts, trust and single permissions.
- **Game versions and mods (3):** they use `files` and `user_files` as they are.

## 6. What was tried

I ran the file in a Postgres 19 that works inside Node.js, with made-up rows. All checks passed, among them:

- a co-op seat is found 4 minutes apart, and another group with the same seed 8 hours later isn't
- the same recording twice, another user's run and another user's file are refused
- deleting for good leaves the teammate's files and the branches
- with 20,000 runs, the list and the changes use their indexes

After Gemini's review I ran the changed file again: branches and links to another user's rows are refused, chains of branches survive when their first run is deleted, and removing a user still works.

**Since phase 2,** the real tables are EF Core's, and the server's tests check them with an ordinary Postgres 18, locks and counter under load included.

## 7. To confirm

- **Postgres version:** Ship `postgres:18` in `docker-compose.yml` (recommended baseline). Everything in `schema.sql` uses standard Postgres 15+ SQL, so existing PG 16/17 instances also work unless a later change explicitly adopts a Postgres 18-only feature.
