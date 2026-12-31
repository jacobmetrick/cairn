using Cairn.Client;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace Cairn.Cli;

/// <summary>What the tool can do. Exit code 0: done, 1: the server, the network or a file said no, 2: wrong use.</summary>
public sealed class Commands
{
    private const string Help = """
        cairn-cli: the command-line tool for a Cairn Server.

          cairn-cli login [ADDRESS]             Sign in, in the browser. Later commands use this server
          cairn-cli logout                      Sign this computer out
          cairn-cli info [ADDRESS]              What the server is, and its limits
          cairn-cli version                     Which version this tool is
          cairn-cli me                          Who you are, and how much you store

          cairn-cli import PATH...              Send tapes (.cairn) and run files (.run), whole folders too
          cairn-cli list [--trash]              Your runs, newest first
          cairn-cli list WORD...                Those that fit, such as: char:ironclad result:win relic:burning_blood -card:bash
                                                cairn-cli list help shows what can be asked for
          cairn-cli stats [WHAT] [WORD...]      Win rates, cards, fights. cairn-cli stats help shows more
          cairn-cli star RUN...                 Mark runs, to find them again with star:yes. unstar takes it back
          cairn-cli note RUN TEXT               A note to a run, for you alone. Without TEXT, it goes
          cairn-cli get RUN FOLDER              Download a run's files
          cairn-cli trash RUN...                Put runs in the trash
          cairn-cli restore RUN...              Take them out again
          cairn-cli purge RUN... --yes          Delete runs for good
          cairn-cli empty-trash --yes           Delete everything in the trash for good
          cairn-cli export FILE.zip             Download everything you store

          cairn-cli share RUN [--days N]        Make a public link to a run's tape, which works until you withdraw it, or for N days
          cairn-cli links                       Your public links
          cairn-cli unshare LINK                Withdraw one, by its ID or its address

          cairn-cli tokens                      Your connected computers, programs and tokens
          cairn-cli tokens new NAME             A token for a script. With --purge it may delete for good
          cairn-cli tokens revoke TOKEN-ID      End one

          cairn-cli admin ...                   For the server's admins: see cairn-cli admin help

        --server ADDRESS    Another server than the last one, or set CAIRN_SERVER
        --no-browser        login: only show the address, to open it elsewhere
        --admin             login: also ask for admin rights, for one day
        --not-mine          import: somebody else played these
        --again             import: also what you once deleted for good
        --allow-http        Also use a server without HTTPS. For testing only: everything can be read on the way.

        In scripts, set CAIRN_TOKEN instead of signing in. A token is never a word of the command: other programs can see those.
        """;

    private const string SearchHelp = """
        cairn-cli list WORD...  All words must fit. A comma means or, a minus in front means not, a star at the end stands for anything.

          char:ironclad         Your character. anychar: anybody's in the run
          result:win            Or loss, abandoned
          asc:15-20             Ascension. Also asc:15 or asc:15-, and the same for players: floor: score: time: (minutes)
          date:2026-12          Also a year, a day, or date:2026-12-01..2026-12-24
          mode:daily            Or standard, blitz, dread, custom
          version:v0.115*  seed:ABC  modifier:NAME

          card:bash             In your deck at the end. card:bash+ is upgraded. Also relic: potion: badge: rest:
          badge:elite+silver    Silver or better. badge:elite+gold: only gold
          picked:bash           Taken or bought on the way. Also skipped: bought: removed: upgraded: used: had: (at any time)
          endedby:NAME          The fight or event that ended the run
          met:NAME              A fight or event on the way

          star:yes  note:TEXT  tape:yes  branch:yes  mine:no  computer:NAME

        Names are the game's own, such as BURNING_BLOOD. In quotes, spaces are fine: relic:"burning blood"

        --sort WHAT           date, time, floor, score, cards, relics or badges, the largest or newest first
        --ascending           The other way round
        --limit N             At most so many runs
        --json, --csv         For other programs
        """;

    private const string StatisticsHelp = """
        cairn-cli stats [WHAT] [WORD...]

        WHAT: characters, ascensions, modes, versions, months, players, cards, relics, potions, fights, choices (in events), rest (sites), teammates
        WORD: only runs that fit, as in cairn-cli list help: cairn-cli stats cards char:ironclad asc:20
              Both together break down twice: cairn-cli stats ascensions mode:daily

        Only your own finished runs count, solo and co-op apart. Left out: runs made by Take over, custom games and other people's runs, unless a WORD asks
        for them (branch:yes, mode:custom, mine:no). "modes" always shows custom games. Abandoned runs are no part of a win rate.
        "Won when skipped" counts runs in which it was offered and never taken. Skipped once and taken later counts as taken.
        33% of 120 (25-42): 40 of 120 runs were won, and the true rate lies between 25 and 42%. Few runs say little.

        --all                 Count every kind of run
        --sort WHAT           runs, rate, offered, damage or ended, the largest first
        --ascending           The other way round
        --least N             Only with at least N runs
        --limit N             So many lines instead of 25
        --json, --csv         For other programs, all lines
        """;

    private const string AdminHelp = """
        For admins. Sign in with cairn-cli login --admin first. USER is a user ID, or a name only one user has.

          cairn-cli admin users                 All users, and what they store
          cairn-cli admin limit USER SIZE       What a user may store, such as 500M or 20G, or: default
          cairn-cli admin block USER            End their tokens and keep them out
          cairn-cli admin unblock USER
          cairn-cli admin revoke USER           End their tokens. They can sign in again
          cairn-cli admin remove USER --yes     Delete a user and everything they store
          cairn-cli admin problems              Refused uploads, and tapes not read yet
        """;

    private static readonly string[] Switches = ["--not-mine", "--again", "--allow-http", "--trash", "--yes", "--no-browser", "--admin", "--purge", "--ascending", "--json", "--csv", "--all"];

    private static readonly Dictionary<string, RunSort> Sorts = new()
    {
        ["date"] = RunSort.Date, ["time"] = RunSort.RunTime, ["floor"] = RunSort.Floor, ["score"] = RunSort.Score, ["cards"] = RunSort.Cards, ["relics"] = RunSort.Relics, ["badges"] = RunSort.Badges,
    };

    private readonly HashSet<string> _switches = [];
    private readonly List<string> _words = [];
    private readonly int? _days;
    private readonly int _limit = int.MaxValue;
    private readonly string? _sort;
    private readonly int _least = 1;
    private readonly string _address;
    private readonly string _token;
    private readonly TextWriter _output;
    private readonly Settings _settings;
    private readonly string? _folder;
    private readonly Func<string, bool> _browser;

    private Commands(string[] args, IReadOnlyDictionary<string, string> environment, TextWriter output, Func<string, bool> browser)
    {
        string? address = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--server") address = i + 1 < args.Length ? args[++i] : throw new UsageException("--server needs an address.");
            else if (args[i] == "--days") _days = i + 1 < args.Length && int.TryParse(args[++i], System.Globalization.NumberStyles.None, null, out int days) && days is > 0 and <= 3650 ? days : throw new UsageException("--days needs a number of days, up to 3650.");
            else if (args[i] == "--limit") _limit = i + 1 < args.Length && int.TryParse(args[++i], System.Globalization.NumberStyles.None, null, out int most) && most > 0 ? most : throw new UsageException("--limit needs a number of runs.");
            else if (args[i] == "--sort") _sort = i + 1 < args.Length ? args[++i] : "";
            else if (args[i] == "--least") _least = i + 1 < args.Length && int.TryParse(args[++i], System.Globalization.NumberStyles.None, null, out int least) ? least : throw new UsageException("--least needs a number of runs.");
            else if (Switches.Contains(args[i])) _switches.Add(args[i]);
            else if (args[i].StartsWith("--", StringComparison.Ordinal) && args[i] is not ("--help" or "--version")) throw new UsageException($"There is no {args[i]}. See cairn-cli help.");
            else _words.Add(args[i]);
        }
        (_output, _browser, _folder) = (output, browser, environment.GetValueOrDefault("CAIRN_CONFIG"));
        _settings = Settings.Load(_folder);
        // login ADDRESS and info ADDRESS
        if (address == null && _words is ["login" or "info", var word]) { address = word; _words.RemoveAt(1); }
        _address = ServerConnection.Plain(address ?? environment.GetValueOrDefault("CAIRN_SERVER") ?? _settings.Server);
        _token = environment.GetValueOrDefault("CAIRN_TOKEN")?.Trim() ?? _settings.Tokens.GetValueOrDefault(_address, "");
    }

    public static async Task<int> RunAsync(string[] args, IReadOnlyDictionary<string, string> environment, TextWriter output, TextWriter error, Func<string, bool>? browser = null, CancellationToken cancel = default)
    {
        try { return await new Commands(args, environment, output, browser ?? (_ => false)).RunAsync(cancel); }
        catch (UsageException e)
        {
            await error.WriteLineAsync(e.Message);
            return 2;
        }
        catch (RpcException e)
        {
            await error.WriteLineAsync(ServerConnection.Explain(e));
            return 1;
        }
        catch (ServerException e)
        {
            await error.WriteLineAsync(e.Message);
            return 1;
        }
    }

    private Task<int> RunAsync(CancellationToken cancel) => _words switch
    {
        [] or ["help"] or ["--help"] => SayAsync(Help),
        ["version"] or ["--version"] => SayAsync($"cairn-cli {ServerConnection.Version}"),
        ["login"] => LoginAsync(cancel),
        ["logout"] => LogoutAsync(cancel),
        ["me"] => MeAsync(cancel),
        ["info"] => InfoAsync(cancel),
        ["import", _, ..] => ImportAsync(_words[1..], cancel),
        ["list", "help"] => SayAsync(SearchHelp),
        ["list", ..] => ListAsync(_words[1..], cancel),
        ["stats", "help"] => SayAsync(StatisticsHelp),
        ["stats", ..] => StatisticsAsync(_words[1..], cancel),
        ["star" or "unstar", _, ..] => StarAsync(_words[0] == "star", cancel),
        ["note", var run, ..] => NoteAsync(run, string.Join(' ', _words[2..]), cancel),
        ["get", var run, var folder] => GetAsync(run, folder, cancel),
        ["trash", _, ..] => ChangeAsync(async (s, ids) => (await s.Runs.TrashRunsAsync(new TrashRunsRequest { RunIds = { ids } }, cancellationToken: cancel)).NotFoundIds, "in the trash"),
        ["restore", _, ..] => ChangeAsync(async (s, ids) => (await s.Runs.RestoreRunsAsync(new RestoreRunsRequest { RunIds = { ids } }, cancellationToken: cancel)).NotFoundIds, "restored"),
        ["purge", _, ..] => Sure("This deletes the runs for good, on the server and on your computers that sync.", () => ChangeAsync(async (s, ids) => (await s.Runs.PurgeRunsAsync(new PurgeRunsRequest { RunIds = { ids } }, cancellationToken: cancel)).NotFoundIds, "deleted for good")),
        ["export", var file] => ExportAsync(file, cancel),
        ["share", var run] => LinkAsync(s => ShareAsync(s, run, cancel)),
        ["links"] => LinkAsync(s => LinksAsync(s, cancel)),
        ["unshare", var link] => LinkAsync(s => UnshareAsync(s, link, cancel)),
        ["tokens"] => TokensAsync(cancel),
        ["tokens", "new", var name] => NewTokenAsync(name, cancel),
        ["tokens", "revoke", var id] => RevokeAsync(id, cancel),
        ["admin"] or ["admin", "help"] => SayAsync(AdminHelp),
        ["admin", ..] => AdminAsync(cancel),
        ["empty-trash"] => Sure("This deletes everything in the trash for good.", () => EmptyTrashAsync(cancel)),
        _ => throw new UsageException("That isn't a command. See cairn-cli help."),
    };

    private async Task<int> SayAsync(string text)
    {
        await _output.WriteLineAsync(text);
        return 0;
    }

    private Task<int> Sure(string warning, Func<Task<int>> act) => _switches.Contains("--yes") ? act() : throw new UsageException($"{warning} Add --yes if you want that.");

    private ServerConnection Connect(bool withToken = true)
    {
        if (_address.Length == 0) throw new UsageException("Which server? Sign in first: cairn-cli login ADDRESS");
        if (withToken && _token.Length == 0) throw new UsageException($"You are not signed in to {_address}. Sign in first: cairn-cli login");
        return ServerConnection.Open(_address, _switches.Contains("--allow-http"), withToken ? _token : "");
    }

    // ---- Signing in, and tokens ----

    private async Task<int> LoginAsync(CancellationToken cancel)
    {
        using var server = Connect(withToken: false);
        var request = new StartSignInRequest { Client = new V1.Client { Name = "cairn-cli", Version = ServerConnection.Version }, Computer = new Computer { Id = _settings.ComputerId, Name = Environment.MachineName }, ProfileKey = "", Rights = { Right.Runs, Right.Purge, Right.Tokens } };
        if (_switches.Contains("--admin")) request.Rights.Add(Right.Admin);
        // An older server refuses rights it doesn't know.
        if ((await server.Info.GetInfoAsync(new GetInfoRequest(), cancellationToken: cancel)).Features.Contains("links")) request.Rights.Add(Right.Links);
        var start = await server.SignIn.StartSignInAsync(request, cancellationToken: cancel);
        // The server names the page. Another scheme, or another site's address, must not be opened.
        if (!ServerAddress.MayOpen(start.SignInUrl, _switches.Contains("--allow-http"), _address)) throw new UsageException(ServerAddress.Refusal(start.SignInUrl, _switches.Contains("--allow-http")) is { Reason: ServerException.OtherAddress } other ? other.Message : "The server gave an address that can't be opened. Its host should check PublicUrl.");
        var page = new Uri(start.SignInUrl);
        bool opened = !_switches.Contains("--no-browser") && _browser(page.AbsoluteUri);
        await _output.WriteLineAsync($"{(opened ? "Your browser opens" : "Open this address in a browser, here or elsewhere")}: {page}");
        await _output.WriteLineAsync($"Connect only if it shows this code: {start.UserCode}");
        var wait = TimeSpan.FromSeconds(Math.Clamp(start.PollIntervalSeconds, 1, 30));
        for (var until = DateTime.UtcNow.AddSeconds(start.ExpiresInSeconds); DateTime.UtcNow < until;)
        {
            await Task.Delay(wait, cancel);
            PollSignInResponse answer;
            try { answer = await server.SignIn.PollSignInAsync(new PollSignInRequest { PollSecret = start.PollSecret }, cancellationToken: cancel); }
            catch (RpcException e) when (e.StatusCode is StatusCode.Unavailable or StatusCode.ResourceExhausted) { continue; } // a moment without network, or too fast
            switch (answer.State)
            {
                case SignInState.Pending: continue;
                case SignInState.Refused: throw new ServerException("", 0, "The sign-in was cancelled or refused.");
                case SignInState.Done:
                    _settings.Server = _address;
                    _settings.Tokens[_address] = answer.Token;
                    _settings.Save(_folder);
                    await _output.WriteLineAsync($"You are signed in as {answer.User.DisplayName}.");
                    if (_switches.Contains("--admin") && !answer.TokenInfo.Rights.Contains(Right.Admin)) await _output.WriteLineAsync("It has no admin rights: you are no admin of this server, or you didn't tick the box.");
                    return 0;
            }
            break;
        }
        throw new ServerException("", 0, "The code ran out. Please try again.");
    }

    private async Task<int> LogoutAsync(CancellationToken cancel)
    {
        using var server = Connect();
        try { await server.Account.SignOutAsync(new SignOutRequest(), cancellationToken: cancel); }
        catch (RpcException e) when (e.StatusCode == StatusCode.Unauthenticated) { } // it had ended already
        _settings.Tokens.Remove(_address);
        _settings.Save(_folder);
        return await SayAsync("Signed out.");
    }

    private async Task<int> MeAsync(CancellationToken cancel)
    {
        using var server = Connect();
        var me = await server.Account.GetMeAsync(new GetMeRequest(), cancellationToken: cancel);
        await _output.WriteLineAsync($"{me.User.DisplayName} on {_address}");
        return await SayAsync($"{Size(me.Storage.UsedBytes)} of {Size(me.Storage.LimitBytes)} used, {Size(me.Storage.TrashBytes)} of it in the trash");
    }

    private async Task<int> TokensAsync(CancellationToken cancel)
    {
        using var server = Connect();
        var mine = (await server.Account.GetMeAsync(new GetMeRequest(), cancellationToken: cancel)).Token.TokenId;
        foreach (var token in (await server.Account.ListTokensAsync(new ListTokensRequest(), cancellationToken: cancel)).Tokens)
        {
            string what = token.Client == null ? $"token \"{token.Name}\"" : string.Join(", ", new[] { token.Client.Name, token.Computer?.Name, token.ProfileLabel }.Where(t => !string.IsNullOrEmpty(t)));
            await _output.WriteLineAsync($"{token.TokenId}  {what}, last used {Day(token.LastUsedTime)}{(token.TokenId == mine ? " (this one)" : "")}");
        }
        return 0;
    }

    private async Task<int> NewTokenAsync(string name, CancellationToken cancel)
    {
        using var server = Connect();
        var request = new CreateTokenRequest { Name = name, Rights = { Right.Runs } };
        if (_switches.Contains("--purge")) request.Rights.Add(Right.Purge);
        var made = await server.Account.CreateTokenAsync(request, cancellationToken: cancel);
        await _output.WriteLineAsync("Keep this token safe. It is shown only now:");
        return await SayAsync(made.Token);
    }

    private async Task<int> RevokeAsync(string id, CancellationToken cancel)
    {
        using var server = Connect();
        await server.Account.RevokeTokenAsync(new RevokeTokenRequest { TokenId = id }, cancellationToken: cancel);
        await _output.WriteLineAsync("Ended. It stops working at its next call.");
        // Whoever had that token could have made others with it.
        var scripts = (await server.Account.ListTokensAsync(new ListTokensRequest(), cancellationToken: cancel)).Tokens.Where(t => t.Client == null).ToList();
        if (scripts.Count == 0) return 0;
        await _output.WriteLineAsync("Was that computer lost or stolen? Then look at these too, which could have been made with it:");
        foreach (var token in scripts) await _output.WriteLineAsync($"{token.TokenId}  token \"{token.Name}\", made {Day(token.CreateTime)}");
        return 0;
    }

    private async Task<int> ExportAsync(string file, CancellationToken cancel)
    {
        if (File.Exists(file)) throw new UsageException($"{file} is there already.");
        using var server = Connect();
        string part = file + ".part";
        try
        {
            await using (var output = new FileStream(part, FileMode.Create)) await new JsonServerApi(server.Http, server.Token, ServerConnection.ClientName).ExportAsync(output, cancel);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(part)) await _output.WriteLineAsync($"{zip.Entries.Count - 1} files"); // whole, or this throws
            File.Move(part, file);
        }
        catch (InvalidDataException) { throw new ServerException("", 0, "The download broke off. Please try again."); }
        finally { File.Delete(part); }
        return await SayAsync(file);
    }

    // ---- Public links ----

    private async Task<int> LinkAsync(Func<ServerConnection, Task<int>> act)
    {
        using var server = Connect();
        try { return await act(server); }
        catch (RpcException e) when (e.StatusCode == StatusCode.Unimplemented) { throw new ServerException("", 0, "This server is too old for public links."); }
        catch (RpcException e) when (ServerConnection.ReasonOf(e) == "RIGHT_MISSING") { throw new ServerException("", 0, "This sign-in may not make public links. Sign in again: cairn-cli login"); }
    }

    /// <param name="what">A run's ID, or a tape's if the run has several.</param>
    private async Task<int> ShareAsync(ServerConnection server, string what, CancellationToken cancel)
    {
        string tape = what;
        bool coop = false;
        try
        {
            var run = (await server.Runs.GetRunAsync(new GetRunRequest { RunId = what }, cancellationToken: cancel)).Run;
            coop = run.Facts?.PlayerCount > 1;
            if (run.Tapes.Count == 0) throw new UsageException("This run has no tape, only the game's .run file. That one can't be shared, as it holds Steam IDs.");
            if (run.Tapes.Count > 1)
            {
                await _output.WriteLineAsync("This run has several tapes. Share one of them, by its ID:");
                foreach (var t in run.Tapes) await _output.WriteLineAsync($"{t.TapeId}  {t.FileName}{(t.HasSeat ? $", seat {t.Seat}" : "")}{(t.WithoutAccountIds ? "" : " (can't be shared: it may hold account IDs)")}");
                return 2;
            }
            tape = run.Tapes[0].TapeId;
        }
        catch (RpcException e) when (e.StatusCode == StatusCode.NotFound) { } // then it is a tape's

        var request = new CreateLinkRequest { TapeId = tape };
        if (_days is { } days) request.ExpireTime = Timestamp.FromDateTime(DateTime.UtcNow.AddDays(days));
        var link = (await server.Links.CreateLinkAsync(request, cancellationToken: cancel)).Link;
        await _output.WriteLineAsync(link.Url);
        await _output.WriteLineAsync($"Anybody with this address can watch the run, {(link.ExpireTime == null ? "until you withdraw it" : $"until {Day(link.ExpireTime)}")}: in Cairn Playback, Run History, \"Open from link\". It works only if this server can be reached from the internet.");
        if (coop) await _output.WriteLineAsync("It shows what your teammates did too, so ask them first.");
        return await SayAsync($"To withdraw it: cairn-cli unshare {link.LinkId}");
    }

    private async Task<int> LinksAsync(ServerConnection server, CancellationToken cancel)
    {
        var links = (await server.Links.ListLinksAsync(new ListLinksRequest(), cancellationToken: cancel)).Links;
        if (links.Count == 0) return await SayAsync("You have no public links.");
        foreach (var link in links) await _output.WriteLineAsync($"{link.LinkId}  {link.Url}  made {Day(link.CreateTime)}, {(link.ExpireTime == null ? "no end" : $"until {Day(link.ExpireTime)}")}");
        return 0;
    }

    private async Task<int> UnshareAsync(ServerConnection server, string what, CancellationToken cancel)
    {
        // The address is what people have at hand.
        if (what.Contains("://")) what = (await server.Links.ListLinksAsync(new ListLinksRequest(), cancellationToken: cancel)).Links.FirstOrDefault(l => l.Url == what.Trim())?.LinkId ?? throw new UsageException("You have no link with this address. See cairn-cli links.");
        await server.Links.WithdrawLinkAsync(new WithdrawLinkRequest { LinkId = what }, cancellationToken: cancel);
        return await SayAsync("Withdrawn. The address doesn't work any more. Whoever downloaded the tape before still has it.");
    }

    // ---- For admins ----

    private async Task<int> AdminAsync(CancellationToken cancel)
    {
        using var server = Connect();
        switch (_words[1..])
        {
            case ["users"]:
                foreach (var u in await UsersAsync())
                    await _output.WriteLineAsync($"{u.User.UserId}  {u.User.DisplayName}{(u.Admin ? " (admin)" : "")}{(u.Blocked ? " (blocked)" : "")}: {u.RunCount} runs, {Size(u.Storage.UsedBytes)} of {Size(u.Storage.LimitBytes)}{(u.OwnLimit ? " (own limit)" : "")}, last sign-in {Day(u.LastSignInTime)}");
                return 0;
            case ["limit", var who, var size]:
                var limit = new SetUserLimitRequest { UserId = await IdAsync(who) };
                if (size != "default") limit.LimitBytes = Bytes(size);
                var set = (await server.Admin.SetUserLimitAsync(limit, cancellationToken: cancel)).User;
                return await SayAsync($"{set.User.DisplayName} may store {Size(set.Storage.LimitBytes)}.");
            case ["block", var who]:
                await server.Admin.BlockUserAsync(new BlockUserRequest { UserId = await IdAsync(who) }, cancellationToken: cancel);
                return await SayAsync("Blocked. Their computers are signed out.");
            case ["unblock", var who]:
                await server.Admin.UnblockUserAsync(new UnblockUserRequest { UserId = await IdAsync(who) }, cancellationToken: cancel);
                return await SayAsync("They can sign in again.");
            case ["revoke", var who]:
                var ended = await server.Admin.RevokeUserTokensAsync(new RevokeUserTokensRequest { UserId = await IdAsync(who) }, cancellationToken: cancel);
                return await SayAsync($"{ended.RevokedTokens} tokens ended. They can sign in again.");
            case ["remove", var who]:
                string id = await IdAsync(who);
                var user = (await server.Admin.GetUserAsync(new GetUserRequest { UserId = id }, cancellationToken: cancel)).User;
                if (!_switches.Contains("--yes")) throw new UsageException($"This deletes {user.User.DisplayName} and their {user.RunCount} runs for good. Add --yes if you want that.");
                await server.Admin.RemoveUserAsync(new RemoveUserRequest { UserId = id, ConfirmDisplayName = user.User.DisplayName }, cancellationToken: cancel);
                return await SayAsync($"{user.User.DisplayName} is removed. If they sign in again, they start anew: block them at the sign-in provider to keep them out.");
            case ["problems"]:
                var ask = new ListUploadProblemsRequest();
                do
                {
                    var page = await server.Admin.ListUploadProblemsAsync(ask, cancellationToken: cancel);
                    foreach (var p in page.Problems) await _output.WriteLineAsync($"{Day(p.Time)}  {p.User.DisplayName}  {Size(p.SizeBytes)}  {(p.Reason == "ADDED_NOT_READ" ? "from a newer Recorder, not read yet" : p.Message)}");
                    ask.PageToken = page.NextPageToken;
                } while (ask.PageToken.Length > 0);
                return 0;
            default:
                throw new UsageException("That isn't a command. See cairn-cli admin help.");
        }

        async Task<List<AdminUser>> UsersAsync()
        {
            var all = new List<AdminUser>();
            var request = new ListUsersRequest { PageSize = 200 };
            do
            {
                var page = await server.Admin.ListUsersAsync(request, cancellationToken: cancel);
                all.AddRange(page.Users);
                request.PageToken = page.NextPageToken;
            } while (request.PageToken.Length > 0);
            return all;
        }

        async Task<string> IdAsync(string who)
        {
            if (Guid.TryParse(who, out _)) return who;
            var found = (await UsersAsync()).Where(u => string.Equals(u.User.DisplayName, who, StringComparison.OrdinalIgnoreCase)).ToList();
            return found.Count == 1 ? found[0].User.UserId : throw new UsageException(found.Count == 0 ? $"There is no user {who}." : $"{found.Count} users are called {who}. Use the ID.");
        }
    }

    private static string Day(Timestamp? time) => time == null ? "never" : time.ToDateTime().ToLocalTime().ToString("yyyy-MM-dd");

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.#} MB",
        _ => $"{(bytes + 1023) / 1024} KB",
    };

    private static long Bytes(string size)
    {
        long unit = char.ToUpperInvariant(size[^1]) switch { 'G' => 1L << 30, 'M' => 1L << 20, _ => throw new UsageException("Give a size such as 500M or 20G, or: default") };
        return double.TryParse(size[..^1], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out double n) && n < 1e6 ? (long)(n * unit) : throw new UsageException("Give a size such as 500M or 20G, or: default");
    }

    private async Task<int> InfoAsync(CancellationToken cancel)
    {
        using var server = Connect(withToken: false);
        var info = await server.Info.GetInfoAsync(new GetInfoRequest(), cancellationToken: cancel);
        await _output.WriteLineAsync($"{info.DisplayName}, version {info.ServerVersion}");
        await _output.WriteLineAsync($"Server ID:    {info.ServerId}");
        await _output.WriteLineAsync($"Largest file: {info.Limits.MaxFileBytes / 1024.0 / 1024.0:0.#} MiB");
        foreach (var (client, version) in info.MinClientVersions.OrderBy(p => p.Key, StringComparer.Ordinal)) await _output.WriteLineAsync($"Needs {client} {version} or newer");
        if (info.Features.Count > 0) await _output.WriteLineAsync($"Extras:       {string.Join(", ", info.Features)}");
        return 0;
    }

    private async Task<int> ImportAsync(IEnumerable<string> paths, CancellationToken cancel)
    {
        var files = paths.SelectMany(FilesIn).ToList();
        if (files.Count == 0) throw new UsageException("There are no .cairn or .run files.");
        using var server = Connect();
        int done = 0;
        var results = await new Uploader(new GrpcServerApi(server)).UploadAsync(files, r =>
        {
            done++;
            if (r.Outcome is UploadOutcome.Refused or UploadOutcome.Unreadable) _output.WriteLine($"{r.File.Name}: {r.Message}");
            if (done % 100 == 0) _output.WriteLine($"{done} of {files.Count}…");
        }, cancel);

        foreach (var (outcome, text) in new[]
        {
            (UploadOutcome.Added, "added"), (UploadOutcome.AlreadyThere, "already on the server"), (UploadOutcome.InTrash, "in the trash on the server"), (UploadOutcome.Purged, "left out, as you once deleted them for good (--again sends them)"),
            (UploadOutcome.Unfinished, "not finished yet"), (UploadOutcome.Refused, "refused"), (UploadOutcome.Unreadable, "not readable here"), (UploadOutcome.StorageFull, "not sent: your storage on the server is full"),
        })
            if (results.Count(r => r.Outcome == outcome) is > 0 and var count) await _output.WriteLineAsync($"{count} {text}");
        return results.Any(r => r.Outcome is UploadOutcome.Refused or UploadOutcome.Unreadable or UploadOutcome.StorageFull) ? 1 : 0;
    }

    private IEnumerable<LocalFile> FilesIn(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) throw new UsageException($"There is no {path}.");
        var found = Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Order(StringComparer.Ordinal) : (IEnumerable<string>)[path];
        foreach (string file in found)
        {
            FileKind? kind = Path.GetExtension(file) switch { ".cairn" => FileKind.Tape, ".run" => FileKind.RunFile, _ => null };
            if (kind != null) yield return new LocalFile { Kind = kind.Value, Name = Path.GetFileName(file), Read = () => File.ReadAllBytes(file), NotMine = _switches.Contains("--not-mine"), Again = _switches.Contains("--again") };
        }
    }

    private async Task<int> ListAsync(List<string> words, CancellationToken cancel)
    {
        using var server = Connect();
        bool plain = words.Count == 0 && _sort == null && _limit == int.MaxValue && !_switches.Overlaps(["--json", "--csv", "--ascending"]);
        if (!plain) return await SearchAsync(server, words, cancel);
        var request = new ListRunsRequest { Trash = _switches.Contains("--trash"), PageSize = 200 };
        do
        {
            var page = await server.Runs.ListRunsAsync(request, cancellationToken: cancel);
            foreach (var listed in page.Runs)
            {
                await _output.WriteLineAsync(Line(listed.Run));
                foreach (var branch in listed.Branches) await _output.WriteLineAsync("  taken over: " + Line(branch));
            }
            request.PageToken = page.NextPageToken;
        } while (request.PageToken.Length > 0);
        return 0;
    }

    private async Task<int> SearchAsync(ServerConnection server, List<string> words, CancellationToken cancel)
    {
        if (_switches.Contains("--trash")) throw new UsageException("The trash can't be searched. cairn-cli list --trash shows it.");
        bool json = _switches.Contains("--json"), csv = _switches.Contains("--csv");
        if (json && csv) throw new UsageException("--json or --csv, not both.");
        var sort = _sort == null ? RunSort.Unspecified : Sorts.TryGetValue(_sort, out var known) ? known : throw new UsageException($"--sort needs one of: {string.Join(", ", Sorts.Keys)}.");
        await NeedsAsync(server, "search", cancel);
        var request = new SearchRunsRequest
        {
            Query = string.Join(' ', words.Select(Quoted)), Sort = sort, Ascending = _switches.Contains("--ascending"), PageSize = Math.Min(_limit, 200),
            UtcOffsetMinutes = OffsetMinutes,
        };
        int count = 0;
        (int Read, int All) runs = default;
        if (csv) await _output.WriteLineAsync(Table.Head);
        do
        {
            var page = await server.Search.SearchRunsAsync(request, cancellationToken: cancel);
            runs = (page.RunsRead, page.RunsTotal);
            foreach (var found in page.Runs.Take(_limit - count))
            {
                count++;
                // One run a line, so that a script can read them as they come.
                await _output.WriteLineAsync(json ? Google.Protobuf.JsonFormatter.Default.Format(found) : csv ? Table.Line(found) : Line(found.Run) + Floors(found));
            }
            request.PageToken = page.NextPageToken;
        } while (request.PageToken.Length > 0 && count < _limit);
        if (!json && !csv)
        {
            await _output.WriteLineAsync(count == 1 ? "1 run" : $"{count} runs");
            if (runs.Read < runs.All) await _output.WriteLineAsync($"The server has read {runs.Read} of your {runs.All} runs so far. Search again later for the rest.");
        }
        return 0;

        static string Floors(FoundRun found) => found.Floors.Count == 0 ? "" : "  on floor " + string.Join(", ", found.Floors.Select(f => f.Floor));
    }

    private static int OffsetMinutes => (int)TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now).TotalMinutes;

    private async Task<int> StatisticsAsync(List<string> words, CancellationToken cancel)
    {
        string? what = words.Count > 0 && !words[0].Contains(':') ? words[0] : null;
        if (what != null && !StatisticsTable.Kinds.ContainsKey(what)) throw new UsageException($"There are no statistics of {what}. What there is: {string.Join(", ", StatisticsTable.Kinds.Keys)}.");
        if (_sort != null && !StatisticsTable.Sorts.ContainsKey(_sort)) throw new UsageException($"--sort needs one of: {string.Join(", ", StatisticsTable.Sorts.Keys)}.");
        bool json = _switches.Contains("--json"), csv = _switches.Contains("--csv");
        if (json && csv) throw new UsageException("--json or --csv, not both.");
        using var server = Connect();
        await NeedsAsync(server, "statistics", cancel);
        if (csv) await _output.WriteLineAsync(StatisticsTable.Head);
        string query = string.Join(' ', words.Skip(what == null ? 0 : 1).Select(Quoted));
        // Without a word: everything together, then by character.
        GetStatisticsResponse? answer = null;
        foreach (var (name, (by, title)) in what == null ? [("all", (StatisticsBy.All, "")), ("characters", StatisticsTable.Kinds["characters"])] : new[] { (what, StatisticsTable.Kinds[what]) })
        {
            answer = await server.Search.GetStatisticsAsync(new GetStatisticsRequest { By = by, Query = query, UtcOffsetMinutes = OffsetMinutes, EveryKind = _switches.Contains("--all") }, cancellationToken: cancel);
            var groups = StatisticsTable.Sorted(answer.Groups.Where(g => StatisticsTable.Runs(g) >= _least), _sort, _switches.Contains("--ascending")).ToList();
            if (json || csv)
            {
                foreach (var group in groups.Take(_limit)) await _output.WriteLineAsync(json ? Google.Protobuf.JsonFormatter.Default.Format(group) : StatisticsTable.Csv(name, group));
                continue;
            }
            int most = _limit == int.MaxValue ? 25 : _limit;
            foreach (var game in groups.GroupBy(g => g.Coop).OrderBy(g => g.Key))
            {
                var lines = game.ToList();
                await _output.WriteLineAsync(game.Key ? "Co-op" : "Solo");
                foreach (string line in StatisticsTable.Lines(title, lines[..Math.Min(most, lines.Count)])) await _output.WriteLineAsync(line);
                if (lines.Count > most) await _output.WriteLineAsync($"  {lines.Count - most} more: --limit {lines.Count}");
                await _output.WriteLineAsync();
            }
        }
        if (json || csv) return 0;
        await _output.WriteLineAsync($"{answer!.Runs} {(answer.Runs == 1 ? "run" : "runs")} counted" + (answer.KnownRuns < answer.Runs ? $". Of {answer.Runs - answer.KnownRuns}, the server doesn't know your cards and choices" : ""));
        if (answer.RunsRead < answer.RunsTotal) await _output.WriteLineAsync($"The server has read {answer.RunsRead} of your {answer.RunsTotal} runs so far. Ask again later for the rest.");
        return 0;
    }

    /// <summary>The shell takes the quotation marks away: <c>relic:"burning blood"</c> arrives as one word with a space.</summary>
    private static string Quoted(string word)
    {
        int colon = word.IndexOf(':');
        return colon < 0 || word.Contains('"') || !word.Any(char.IsWhiteSpace) ? word : $"{word[..(colon + 1)]}\"{word[(colon + 1)..]}\"";
    }

    private static async Task NeedsAsync(ServerConnection server, string feature, CancellationToken cancel)
    {
        if (!(await server.Info.GetInfoAsync(new GetInfoRequest(), cancellationToken: cancel)).Features.Contains(feature)) throw new UsageException("This server is too old for that. Its host can update it.");
    }

    private async Task<int> StarAsync(bool star, CancellationToken cancel)
    {
        using var server = Connect();
        await NeedsAsync(server, "search", cancel);
        foreach (string run in _words[1..].Distinct()) await _output.WriteLineAsync(Line((await server.Runs.AnnotateRunAsync(new AnnotateRunRequest { RunId = run, Starred = star }, cancellationToken: cancel)).Run));
        return 0;
    }

    private async Task<int> NoteAsync(string run, string note, CancellationToken cancel)
    {
        using var server = Connect();
        await NeedsAsync(server, "search", cancel);
        await _output.WriteLineAsync(Line((await server.Runs.AnnotateRunAsync(new AnnotateRunRequest { RunId = run, Note = note }, cancellationToken: cancel)).Run));
        return 0;
    }

    /// <summary>Runs as a table for a spreadsheet.</summary>
    private static class Table
    {
        public const string Head = "date,character,characters,players,ascension,mode,result,floor,ended_by,run_time_seconds,score,cards,relics,badges,seed,game_version,starred,note,tapes,floors,run_id";

        public static string Line(FoundRun found)
        {
            var (run, facts, details) = (found.Run, found.Run.Facts ?? new RunFacts(), found.Details ?? new RunDetails());
            return string.Join(',', new object?[]
            {
                (run.Branch?.BranchTime ?? facts.StartTime)?.ToDateTime().ToLocalTime().ToString("yyyy-MM-dd HH:mm"), Name(details.Character), string.Join(" + ", facts.Characters.Select(Name)), facts.PlayerCount, facts.Ascension,
                facts.GameMode + (facts.Custom ? " custom" : ""), Result(facts), facts.HasFloor ? facts.Floor : null, Name(details.EndedBy), facts.HasRunTimeSeconds ? facts.RunTimeSeconds : null, facts.HasScore ? facts.Score : null,
                details.HasCards ? details.Cards : null, details.HasRelics ? details.Relics : null, details.HasBadges ? details.Badges : null, facts.Seed, facts.GameVersion, run.Starred ? "yes" : "", run.Note, run.Tapes.Count,
                string.Join(' ', found.Floors.Select(f => f.Floor)), run.RunId,
            }.Select(Cell));
        }
    }

    /// <summary>Texts come from files that anybody can make: one that begins like a formula would be run by a spreadsheet.</summary>
    internal static string Cell(object? value)
    {
        string text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        if (value is string && text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return text.AsSpan().IndexOfAny(",\"\n\r") < 0 ? text : $"\"{text.Replace("\"", "\"\"")}\"";
    }

    private static string Result(RunFacts facts) => facts.Result switch { RunResult.Victory => "victory", RunResult.Defeat => "defeat", RunResult.Abandoned => "abandoned", _ => "ended" };

    private static string Line(Run run)
    {
        var parts = new List<string>();
        if (run.Facts is { } f)
        {
            parts.Add((run.Branch?.BranchTime ?? f.StartTime).ToDateTime().ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            parts.Add(string.Join(" + ", f.Characters.Select(Name)) + (f.Ascension > 0 ? $" A{f.Ascension}" : ""));
            parts.Add(Result(f) + (f.HasFloor ? $", floor {f.Floor}" : ""));
            parts.Add(f.Seed);
        }
        else parts.Add("not read yet: the server is older than the Recorder");
        if (run.Tapes.Count > 0) parts.Add(run.Tapes.Count == 1 ? "1 tape" : $"{run.Tapes.Count} tapes");
        if (run.RunFile != null) parts.Add(".run");
        if (run.Tapes.Any(t => t.NotMine) || run.RunFile is { NotMine: true }) parts.Add("not mine");
        if (run.Starred) parts.Add("starred");
        if (run.Note.Length > 0) parts.Add($"\"{run.Note.ReplaceLineEndings(" / ")}\"");
        parts.AddRange(run.OtherSeats.Select(s => $"also {s.User.DisplayName}'s seat"));
        return string.Join("  ", parts) + "  " + run.RunId;
    }

    /// <summary><c>CHARACTER.THE_FOOL</c> as <c>The Fool</c>.</summary>
    internal static string Name(string id) => string.Join(' ', id[(id.LastIndexOf('.') + 1)..].Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));

    private async Task<int> GetAsync(string id, string folder, CancellationToken cancel)
    {
        using var server = Connect();
        var run = (await server.Runs.GetRunAsync(new GetRunRequest { RunId = id }, cancellationToken: cancel)).Run;
        Directory.CreateDirectory(folder);
        var files = run.Tapes.Select(t => (t.FileName, t.File)).ToList();
        if (run.RunFile != null) files.Add((run.RunFile.FileName, run.RunFile.File));
        foreach (var (name, file) in files)
        {
            // The server checks names when they come in, and this does again: it is about to write one here.
            if (Path.GetFileName(name) != name || !(name.EndsWith(".cairn", StringComparison.Ordinal) || name.EndsWith(".run", StringComparison.Ordinal)) || name.StartsWith('.') || name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || name.Any(char.IsControl)) throw new UsageException("The server sent a file name that can't be used.");
            string path = Path.Combine(folder, name);
            if (File.Exists(path)) { await _output.WriteLineAsync($"{path} is there already"); continue; }
            byte[] bytes = await new JsonServerApi(server.Http, server.Token, ServerConnection.ClientName).GetFileAsync(file.Sha256, cancel);
            await File.WriteAllBytesAsync(path, bytes, cancel);
            await _output.WriteLineAsync(path);
        }
        return 0;
    }

    private async Task<int> ChangeAsync(Func<ServerConnection, IReadOnlyList<string>, Task<IEnumerable<string>>> change, string what)
    {
        string[] ids = _words[1..].Distinct().ToArray();
        using var server = Connect();
        string[] missing = (await change(server, ids)).ToArray();
        foreach (string id in missing) await _output.WriteLineAsync($"There is no run {id}");
        await _output.WriteLineAsync($"{ids.Length - missing.Length} {what}");
        return missing.Length > 0 ? 1 : 0;
    }

    private async Task<int> EmptyTrashAsync(CancellationToken cancel)
    {
        using var server = Connect();
        var answer = await server.Runs.EmptyTrashAsync(new EmptyTrashRequest { TrashedBefore = Timestamp.FromDateTime(DateTime.UtcNow) }, cancellationToken: cancel);
        return await SayAsync($"{answer.PurgedRuns} deleted for good");
    }
}

/// <summary>The user called the tool in a way it can't work with. The message says what to do.</summary>
public sealed class UsageException(string message) : Exception(message);
