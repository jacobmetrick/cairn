# server/: Cairn Server and cairn-cli

A server people host themselves to keep and sync their runs. Design: `docs/design/server-design/` (`gemini-server-design-3.md` the
design, `claude-server-plan-1.md` the plan, `claude-server-plan-2.md` the plan for version 2, `claude-server-api-1.md` the API, `claude-server-database-1.md` the database). Hosts follow `deploy/README.md`.

- `proto/`: the API. **It is the contract with released mods:** within `v1` only add; never reuse or change a number or a name.
- `src/Cairn.Api/`: C# generated from it, nothing else.
- `src/Cairn.Server/`: the server. `Protocol/` holds what is around every call (rules, errors, limits), `Services/` the calls,
  `Accounts/` tokens, rights and what admins do, `SignIn/` the sign-in, `Files/` the bytes and the clean-up,
  `Runs/` reading tapes and run files, grouping, the trash and syncing, `Data/` the tables. After a change to them: `dotnet ef migrations add NAME --project src/Cairn.Server --output-dir Data/Migrations`.
- `src/Cairn.Cli/`: `cairn-cli`, over gRPC-Web. It must ask for HTTP/1.1.
- `tests/`: they start the real server on a free port.
- `CHANGELOG.md`: for hosts, one part per version. `THIRD-PARTY-NOTICES.txt`: the licences of the libraries that ship; a new package reference goes in there too.
- A release: `docs/RELEASE-CHECKLIST.md`, "Cairn Server". `.github/workflows/server-release.yml` makes it from a tag, and only tries it on branches.

## Rules

- **.NET 10** here (`global.json`), .NET 9 in the rest of the repository. `dotnet` picks by the current folder, so run it from here.
- **Every call says what it needs** with `[NeedsNothing]`, `[NeedsToken]` or `[NeedsRight(...)]` (`Accounts/Caller.cs`). Without one it is refused.
- **Settings** are in `CairnOptions.cs` (section `Cairn`, or `Cairn__Name` as an environment variable). `Database` and `DataFolder` are needed.
- **Files:** an upload and the clean-up take the same database lock on the hash, and an upload the user's row before it. Keep that order.
- **A change to runs** goes through `RunChange`, which takes the locks in one order and gives every run whose answer changes a new number. Teammates' runs count too.
- **When the readers learn more,** raise `TapeInspector.Version`: stored files are then read again at the next start. Clients only hear of runs whose answer changed.
- **Cards, relics and floors** (`../src/Cairn.Runs/RunEntry.cs`, shared with Cairn History, reads them, `RunDetails.cs` stores them, in the background): only the user's own seat. If it reads more, raise `RunEntry.Version`. Whatever changes a run's files or marks sets `DetailsBy` to 0.
  With each new game version, look at the game's `RunHistory` migrations for renamed IDs (`RunEntry.Names`).
- **Search** (`RunSearch.cs`; `SearchText.cs` reads what people type): a condition becomes an expression with its values as parameters, never SQL text. A new one goes into `search.proto`, `Fits`, `Needs` (what must be known for it), the API document's section 10 and the tool's help.
- **Statistics** (`RunStatistics.cs`): which runs count is a search question. `StatisticsTests` counts the same slowly from the files; with `CAIRN_RUN_FILES` set to a folder of `.run` files, also over real ones.
- **Custom games** are the mode `custom` to search and statistics (`RunSearch.CustomMode`), though `RunFacts` has the mode they are based on and a mark.
- **Steam IDs** are in the database only as `ServerIdentity.PlayerHash`.
- **Sign-in** (`SignIn/`): the server is the provider's client, and its pages at `/connect` ask before a computer is connected. Settings: `SignInOptions.cs`. ASP.NET Core drops the `iss` claim
  unless told to keep it, and users are recognised by it. The tests bring a small provider (`TestProvider`).
- **The pages** have no scripts and escape everything a client says. Whatever they accept needs the form's own secret.
- **Public links** (`Runs/Links.cs`, `GET /s/…`) are the only thing a stranger gets. Whether one works is looked up at each request: the tape still promises no account IDs, its run isn't in the trash, its
  user isn't blocked. Nothing about the user goes out with it, and no answer may be kept on the way. A restored backup ends them all, as it could bring withdrawn ones back.
- **Assume every caller means harm.** Strangers may send 16 KB at most; larger bodies need a token before they are read. One file is read at a time (`FileReading`), and `OneAtATime` limits what a user has under way.
  A file counts as at least 4 KB. Whatever ends tokens also ends approved sign-ins (`Administration.EndAllAsync`).
- **Host commands** (`HostCommands.cs`): `cairn-server help`. Without a provider, `dotnet run --project src/Cairn.Server -- dev-token NAME` makes a user and a token (Debug builds only).
- **Errors:** throw `CairnError`, one method per reason; a new reason also goes into the API document, section 7. Its message holds no name, ID or token.
- **Logs** never hold tokens, Steam IDs, player names or file names.
- The server speaks plain HTTP/1.1; a proxy in front handles HTTPS.

## Checks

- `t0.ps1`: builds and runs the tests that need nothing but .NET.
- `deploy/` is the hosting example. `.github/workflows/server-deploy.yml` uses it as a host would: image, `setup.sh`, real Authelia, a scripted browser, backup and restore. `deploy/test/run.sh` is only for a throwaway computer.
- Tests marked `[Trait("Needs", "Postgres")]` run on GitHub (`.github/workflows/server.yml`), or here with `CAIRN_TEST_POSTGRES` set to a
  connection string whose user may create schemas. How long things take with many runs: `gh workflow run server.yml --ref BRANCH -f measure=20000`.
