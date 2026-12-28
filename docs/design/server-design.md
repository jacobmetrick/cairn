# Cairn Server Spec
This document serves as a high level description and specification for a backend server designed to archive, preserve, and observe Slay the Spire 2 resources. Most specifically, it manages the files related to the runs such as `.run` files and `.cairn` files, but also versions of mods and different game versions.

## High level features
- Back up all `.cairn` files from multiple different machines running Slay the Spire 2
- Multi-user; different people can all have their run files segregated on the same Cairn Server instance. A user need not be 1 to 1 with an ingame profile, and one instance of the game could have 3 (or perhaps 6 because of modded profiles) different users associated.
- Allow arbitrary numbers of active save runs, both regular and co-op. Your meta progress (epochs, stats, cards discovered, relics discovered) should also behave sanely.
- Support different mod and game loadouts, with their respective versions recorded. Certain clients may not be able to download and alter their loadout state, due to Workshop restrictions.
- User run statistics. We should enable all kinds of queries on users' data as derived from their run files.
- Self-hostable. People should be able to host this server architecture on their own. Later, we may run our own instance for many people to use publically, but this is not a first class feature.
- Modern auth. We should support auth via OIDC using an auth server firstly. Standalone auth is a secondary feature. Authelia should be used as the first supported example.
- MCP support is a nice-to-have

## Architecture
```mermaid
    flowchart LR
        U([User])
        C[Client]
        A[Auth server]
        S[Cairn server]
        D[(Postgres)]
        F[(Local file storage)]

        U --> C
        C <--> A
        C --> S
        S --> D
        S --> F
```

## Glossary
- Files
    - Run files
        - `.cairn`
        - `.run`
        - `.resume` save files
    - Loadout files. A loadout is a set of code + version pairs, where the code could represent the game itself or a mod.
        - Mods, in their entirety, with support for versioning
        - Game versions, supporting many versions and OS builds

## Clients
### Backup client
This is a headless (or headless-ish) client that is simply responsible for making sure that all run files are pushed from the Slay the Spire 2 instances into the server as new runs are created. Best for this would be either a new mod, or extending one of our existing ones, to do this. Synchronization logic likely makes sense to work in the server itself, and the server can handle pushes of duplicate data (as well as earlier/later versions of the same run) idempotently.

### In game replay viewer
Instead of needing to have all of your replays and run files on one machine, you should be able to pull them from the Cairn Server. When running a replay, we will likely need to download it. We should be able to use the existing usage pattern of simply scrolling one dimensionally, chronologically, but we should also support more nuanced ways to navigate our run and replay history. We should refer to [Run History Plus](https://github.com/MaT1g3R/sts2-mods/tree/master/run-history-plus), either as inspiration, or perhaps this should be extended or forked to provide the UI for this client.

One nice thing would be being able to launch different loadouts fluently to automatically play replays with high fidelity, pulling loadout files from the server. This would not be possible to do in Workshop since Megacrit's mod rules block starting new processes. It's also not clear what would happen to the version of the game you're currently running.

### sts2env
I think it may make sense to have sts2env, our test environment setup, interact with Cairn Server to manage all the loadouts and run files it needs to manage as part of its work testing mods. In theory perhaps sts2env could entirely or in large part be moved into Cairn Server, but perhaps there are pieces that don't make sense to move. In addition, there are pieces that wouldn't be useful for people who aren't testing mods, so I think it would be nice to build a "targetable feature/extension" system into Cairn Server so not everyone would need to have the debugging components

### TBD out-of-game client
It may make sense to at some point build a client out of game, where you could check which run files and load out files you had on the server, look at users, and browse replays. You could also launch different load outs and start replaying different replays directly.

### Agents
We should support MCP on the server. We should enable agents to answer questions about peoples' replays. It may make sense to store certain stats in our database. [Spire Codex](https://github.com/ptrlrd/spire-codex) may be a good inspiration for the data we need here. Agents will need to respect auth and user boundaries.

## Auth server
As mentioned in the high level goals, we should support OIDC for this. We may need to support a flow that delegates to a browser, similar to how Claude CLI does, and waits for the browser session to finish. That should allow us to support passkeys for instance. Then, we'll have to have a client that understands the JWT and processes it.

## Cairn server
Written in rust. Protocol choice is open, but I think something leveraging protobuf and utilizing a more compact binary format would be best.

### APIs
We'll need APIs servicing basically everything else we've discussed so far. Will likely need a robust query endpoint to look up runs, so we'll need something that covers the semantics of that. We should have parity for any of the searches we can make in Run History Plus. We'll also likely want CRUD endpoints around our basic units of runs, loadouts, files, etc. We should make an in-depth API design document. It would be nice to also allow raw HTTP download of `.cairn` files in a way that would allow for users to make public a particular run.

## Database and file storage
It would be good to be extensible around these choices, and allow for different databases and blob stores, but for now we should just support Postgres and local file storage. I wonder if there's any advantage in letting postgres manage blob storage too, but I don't usually see people going this way

## Infrastructure
Right now, the way our infrastructure should be specified is via docker compose file, that we would vend an example of, and other people can adopt and adapt. We should also ship docker images as releases of the Cairn server.