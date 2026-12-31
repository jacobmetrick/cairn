using System.Text.RegularExpressions;
using Cairn.Cli;
using Cairn.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Cairn.Server.Tests.Postgres;

/// <summary>cairn-cli and the shared client against the real server.</summary>
[Trait("Needs", "Postgres")]
public sealed class ToolTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cairn-tool-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Save(string name, byte[] bytes)
    {
        string path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static async Task<(int Code, string Output)> RunAsync(RunWorld world, string token, params string[] args)
    {
        var text = new StringWriter();
        int code = await Commands.RunAsync([.. args, "--allow-http"], new Dictionary<string, string> { ["CAIRN_SERVER"] = world.Server.Address, ["CAIRN_TOKEN"] = token, ["CAIRN_CONFIG"] = Path.GetTempPath() }, text, text);
        return (code, text.ToString());
    }

    [PostgresFact]
    public async Task Runs_are_searched_starred_and_put_in_a_table()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        string won = (await alice.RunFileAsync(new MadeUp { Story = true, Seed = "WON" }.RunFile())).RunId;
        await alice.RunFileAsync(new MadeUp { Story = true, Seed = "=LOST()", Win = false, Start = MadeUp.Noon + 9000 }.RunFile());
        await world.Server.App.Services.GetRequiredService<Cairn.Server.Runs.RunDetails>().CatchUpAsync(default);
        var search = await RunAsync(world, alice.Token, "list", "result:win", "skipped:left one", "-card:bash");
        Assert.Equal(0, search.Code);
        Assert.Matches($@"^.* Ironclad A5  victory, floor 5  WON  \.run  {won}  on floor 2\r?\n1 run\s*$", search.Output);

        Assert.Contains("starred", (await RunAsync(world, alice.Token, "star", won)).Output);
        Assert.Contains("\"so, close\"", (await RunAsync(world, alice.Token, "note", won, "so,", "close")).Output);
        string[] table = (await RunAsync(world, alice.Token, "list", "--csv", "--sort", "date", "--ascending")).Output.ReplaceLineEndings("\n").Trim().Split('\n');
        Assert.Equal(3, table.Length);
        Assert.Contains(",Ironclad,Ironclad,1,5,standard,victory,5,,2712,,4,1,1,WON,v0.115.0,yes,\"so, close\",0,," + won, table[1]);
        Assert.Contains(",Big Boss,2712,,4,1,1,'=LOST(),", table[2]); // no spreadsheet runs it
        Assert.Equal(table[0].Count(c => c == ','), table[2].Count(c => c == ','));

        string json = (await RunAsync(world, alice.Token, "list", "star:yes", "--json", "--limit", "1")).Output;
        Assert.Equal("WON", System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("run").GetProperty("facts").GetProperty("seed").GetString());
        await RunAsync(world, alice.Token, "note", won);
        Assert.DoesNotContain("close", (await RunAsync(world, alice.Token, "unstar", won)).Output);
        Assert.Contains("0 runs", (await RunAsync(world, alice.Token, "list", "star:yes")).Output);

        Assert.Equal((1, "\"bash\" isn't understood. Say what it is, such as card:bash or char:ironclad. (BAD_REQUEST)"), await RunAsync(world, alice.Token, "list", "bash") is var (code, said) ? (code, said.Trim()) : default);
        foreach (string[] wrong in new[] { new[] { "list", "--sort", "luck" }, ["list", "--limit", "none"], ["list", "asc:1", "--trash"], ["list", "--json", "--csv"] }) Assert.Equal(2, (await RunAsync(world, alice.Token, wrong)).Code);
    }

    [PostgresFact]
    public async Task Statistics_are_shown_in_tables()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        for (int i = 0; i < 4; i++) await alice.RunFileAsync(new MadeUp { Story = true, Seed = "S" + i, Start = MadeUp.Noon + i * 9000, Win = i > 1, GivenUp = i == 0 }.RunFile());
        await alice.RunFileAsync((MadeUp.Coop(1) with { Story = true }).RunFile());
        await world.Server.App.Services.GetRequiredService<Cairn.Server.Runs.RunDetails>().CatchUpAsync(default);
        async Task<string> StatsAsync(params string[] words) => (await RunAsync(world, alice.Token, ["stats", .. words])).Output.ReplaceLineEndings("\n");
        // One space is as good as many: the columns are as wide as they have to be.
        async Task<string[]> LinesAsync(params string[] words) => (await StatsAsync(words)).Split('\n').Select(l => Regex.Replace(l.Trim(), " +", " ")).ToArray();

        string[] all = await LinesAsync();
        Assert.Equal(["Solo", "Runs Won Abandoned Best streak Now Floor Minutes", "All 4 67% of 3 (21-94) 1 2 2 5.0 45", "", "Co-op"], all[..5]);
        Assert.Contains("Character Runs Won Abandoned Best streak Now Floor Minutes", all);
        Assert.Contains("Ironclad 4 67% of 3 (21-94) 1 2 2 5.0 45", all);
        Assert.Equal("5 runs counted. Of 1, the server doesn't know your cards and choices", all[^2]);

        string[] cards = await LinesAsync("cards", "players:1", "--sort", "rate");
        Assert.Equal("Card Offered Taken Won when taken Won when skipped Won with it at the end", cards[1]);
        Assert.Contains("Mine 1 4 4 (100%) 67% of 3 (21-94) no runs 67% of 3 (21-94)", cards);
        Assert.Contains("Left One 4 0 (0%) no runs 67% of 3 (21-94) no runs", cards);
        Assert.Contains("Ambushers 4 10.0 5.0 0 4 67% of 3 (21-94) 1", await LinesAsync("fights", "players:1"));
        Assert.Contains("Ambush: Fight 4 4 67% of 3 (21-94) 1", await LinesAsync("choices", "players:1"));
        Assert.Contains("4 more: --limit 5", await LinesAsync("cards", "players:1", "--limit", "1"));

        string[] table = (await StatsAsync("relics", "--csv")).Trim().Split('\n');
        Assert.Contains("relics,RELIC.MINE_1,no,4,2,1,1,0.6667,0.2077,0.9385,4,4,0,0,,2,1,0.6667,,,,,,,,,,", table);
        Assert.All(table, l => Assert.Equal(table[0].Count(c => c == ','), l.Count(c => c == ',')));
        Assert.Equal((2, 2), ((await RunAsync(world, alice.Token, "stats", "luck")).Code, (await RunAsync(world, alice.Token, "stats", "cards", "--sort", "date")).Code));
        Assert.Contains("0 runs counted", await StatsAsync("asc:1"));
        if (Environment.GetEnvironmentVariable("SHOW") is { } file) File.WriteAllText(file, await StatsAsync() + await StatsAsync("cards", "players:1") + await StatsAsync("fights", "players:1"));
    }

    [PostgresFact]
    public async Task A_folder_is_imported_listed_downloaded_and_deleted()
    {
        await using var world = await RunWorld.StartAsync();
        string token = (await world.PlayerAsync("alice")).Token;
        byte[] tape = new MadeUp().Tape();
        Save("tapes/a.cairn", tape);
        Save("tapes/deep/b.cairn", new MadeUp { Seed = "TWO", Start = MadeUp.Noon + 9000 }.Tape());
        Save("tapes/open.cairn", new MadeUp { Seed = "OPEN" }.Tape(closed: false));
        Save("tapes/junk.cairn", [1, 2, 3]);
        Save("history/1.run", new MadeUp().RunFile());
        Save("history/readme.txt", [1]);

        var first = await RunAsync(world, token, "import", _folder);
        Assert.Equal(1, first.Code); // because of the junk
        Assert.Matches(@"junk\.cairn: This is not a tape", first.Output);
        Assert.Contains("3 added", first.Output);
        Assert.Contains("1 not finished yet", first.Output);
        Assert.Contains("1 refused", first.Output);
        Assert.Contains("3 already on the server", (await RunAsync(world, token, "import", _folder)).Output);

        string[] lines = (await RunAsync(world, token, "list")).Output.Trim().Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Contains("Ironclad A5  victory, floor 48  SEED1  1 tape  .run", lines[1]);
        string run = Regex.Match(lines[1], "[0-9a-f-]{36}").Value;

        string target = Path.Combine(_folder, "back");
        Assert.Equal(0, (await RunAsync(world, token, "get", run, target)).Code);
        Assert.Equal(tape, File.ReadAllBytes(Path.Combine(target, "a.cairn")));
        Assert.True(File.Exists(Path.Combine(target, "1.run")));

        Assert.Contains("1 in the trash", (await RunAsync(world, token, "trash", run)).Output);
        Assert.Contains(run, (await RunAsync(world, token, "list", "--trash")).Output);
        Assert.Equal(2, (await RunAsync(world, token, "purge", run)).Code); // not without --yes
        Assert.Contains("1 deleted for good", (await RunAsync(world, token, "empty-trash", "--yes")).Output);
        Assert.Contains("2 left out", (await RunAsync(world, token, "import", Path.Combine(_folder, "tapes", "a.cairn"), Path.Combine(_folder, "history", "1.run"))).Output);
        Assert.Contains("2 added", (await RunAsync(world, token, "import", "--again", Path.Combine(_folder, "tapes", "a.cairn"), Path.Combine(_folder, "history", "1.run"))).Output);
    }

    [PostgresFact]
    public async Task The_tool_says_what_is_wrong()
    {
        await using var world = await RunWorld.StartAsync();
        Assert.Equal((1, "Sign in first, or again. (TOKEN_ENDED)"), Trim(await RunAsync(world, "cairn_old", "list")));
        Assert.Equal((2, $"You are not signed in to {world.Server.Address}. Sign in first: cairn-cli login"), Trim(await RunAsync(world, "", "list")));
        Assert.Equal(2, (await RunAsync(world, "x", "lsit")).Code);
        Assert.Equal(2, (await RunAsync(world, "x", "list", "--trahs")).Code);
        static (int, string) Trim((int Code, string Output) r) => (r.Code, r.Output.Trim());
    }

    [PostgresFact]
    public async Task The_mods_way_gives_the_same_as_the_tools()
    {
        await using var world = await RunWorld.StartAsync(("Cairn:Limits:MaxRegisterItems", "2")); // several rounds
        foreach (bool json in new[] { true, false })
        {
            string token = (await world.PlayerAsync(json ? "json" : "grpc")).Token;
            using var http = new HttpClient { BaseAddress = new Uri(world.Server.Address) };
            using var server = ServerConnection.Open(world.Server.Address, true, token);
            var uploader = new Uploader(json ? new JsonServerApi(http, token, "cairn-sync/1.0.0") : new GrpcServerApi(server));
            var files = new[] { Tape("ONE"), Tape("TWO"), Tape("THREE"), Broken(), History() };
            var told = new List<UploadResult>();
            var results = await uploader.UploadAsync(files, told.Add, default);
            Assert.Equal([UploadOutcome.Added, UploadOutcome.Added, UploadOutcome.Added, UploadOutcome.Added, UploadOutcome.Refused], results.Select(r => r.Outcome).Order());
            Assert.Equal(results, told);
            Assert.All(results.Where(r => r.Outcome == UploadOutcome.Added), r => Assert.True(Guid.TryParse(r.RunId, out _)));
        }

        static LocalFile Tape(string seed) => new() { Kind = FileKind.Tape, Name = seed + ".cairn", Read = () => new MadeUp { Seed = seed }.Tape() };
        static LocalFile Broken() => new() { Kind = FileKind.Tape, Name = "junk.cairn", Read = () => [9, 9, 9] };
        static LocalFile History() => new() { Kind = FileKind.RunFile, Name = "1.run", Read = () => new MadeUp { Seed = "ONE" }.RunFile(), FromMod = true };
    }

    [PostgresFact]
    public async Task The_mod_learns_what_changed_and_fetches_it()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        using var http = new HttpClient { BaseAddress = new Uri(world.Server.Address) };
        IChangesApi mod = new JsonServerApi(http, alice.Token, "cairn-sync/1.0.0");
        byte[] tape = new MadeUp().Tape(recompressed: true);
        string run = (await alice.TapeAsync(tape, "SEED1_CHARACTER_IRONCLAD_1_1765454400.cairn")).RunId;

        var first = await mod.ListChangesAsync(0, default);
        var its = Assert.Single(first.Changes);
        Assert.Equal((run, false, false, false), (its.RunId, its.InTrash, its.Purged, first.More));
        Assert.True(Guid.TryParse(first.ServerId, out _));
        var one = Assert.Single(its.Tapes);
        Assert.Equal(("SEED1_CHARACTER_IRONCLAD_1_1765454400.cairn", RunWorld.Player.Hash(tape), Convert.ToHexStringLower(Cairn.Tape.TapeReader.ReadSummary(tape).index.Sha256)), (one.FileName, one.Sha256, one.ContentHash));
        Assert.NotEmpty(one.TapeId);
        Assert.Equal(tape, await mod.GetFileAsync(one.Sha256, default));
        Assert.Empty((await mod.ListChangesAsync(first.NextAfter, default)).Changes);

        // The run file, the star and the note come the same way.
        byte[] json = new MadeUp().RunFile();
        await alice.RunFileAsync(json);
        Assert.Contains("search", (await mod.GetLimitsAsync(default)).Features);
        Assert.Equal((true, "好 \"one\"\nline"), await mod.AnnotateAsync(run, true, "好 \"one\"\nline", default));
        var said = await mod.ListChangesAsync(first.NextAfter, default);
        var now = Assert.Single(said.Changes);
        Assert.Equal((run, new MadeUp().Start, new MadeUp().Seed, "1.run", true, "好 \"one\"\nline"), (now.RunId, now.Start, now.Seed, now.RunFileName, now.Starred, now.Note));
        Assert.Equal(json, await mod.GetFileAsync(now.RunFileSha256, default));
        Assert.Equal((false, ""), await mod.AnnotateAsync(run, false, "", default));
        first = await mod.ListChangesAsync(first.NextAfter, default);

        await alice.TrashAsync(run);
        var second = await mod.ListChangesAsync(first.NextAfter, default);
        Assert.True(Assert.Single(second.Changes).InTrash);
        await alice.PurgeAsync(run);
        var gone = Assert.Single((await mod.ListChangesAsync(second.NextAfter, default)).Changes);
        Assert.Equal((run, true, ""), (gone.RunId, gone.Purged, gone.MergedInto));
        Assert.Equal(404, (await Assert.ThrowsAsync<ServerException>(() => mod.GetFileAsync(one.Sha256, default))).Status);
    }

    [PostgresFact]
    public async Task With_full_storage_nothing_is_lost_and_uploads_go_on_once_there_is_room()
    {
        long size = Math.Max(new MadeUp { Seed = "ONE" }.Tape().Length, Files.UserFiles.LeastBytes);
        await using var world = await RunWorld.StartAsync(("Cairn:Limits:DefaultUserBytes", (size * 2 + size / 2).ToString()));
        var alice = await world.PlayerAsync("alice");
        using var http = new HttpClient { BaseAddress = new Uri(world.Server.Address) };
        var uploader = new Uploader(new JsonServerApi(http, alice.Token, "cairn-sync/1.0.0"));
        LocalFile[] files = new[] { "ONE", "TWO", "THR", "FOU" }.Select(s => new LocalFile { Kind = FileKind.Tape, Name = s + ".cairn", Read = () => new MadeUp { Seed = s }.Tape() }).ToArray();
        Assert.Equal([UploadOutcome.Added, UploadOutcome.Added, UploadOutcome.StorageFull, UploadOutcome.StorageFull], (await uploader.UploadAsync(files, null, default)).Select(r => r.Outcome).Order());

        string old = (await alice.ListAsync())[0].Run.RunId;
        await alice.TrashAsync(old);
        Assert.Equal(2, (await uploader.UploadAsync(files, null, default)).Count(r => r.Outcome == UploadOutcome.StorageFull)); // the trash still counts
        await alice.PurgeAsync(old);
        Assert.Equal(1, (await uploader.UploadAsync(files, null, default)).Count(r => r.Outcome == UploadOutcome.Added));
        Assert.Equal(2, (await alice.ListAsync()).Length);
    }

    [PostgresFact]
    public async Task A_client_knows_which_errors_are_worth_another_try()
    {
        await using var world = await RunWorld.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(world.Server.Address) };
        var ended = await Assert.ThrowsAsync<ServerException>(() => new JsonServerApi(http, "cairn_old", "x/1").CheckFilesAsync([], default));
        Assert.Equal(("TOKEN_ENDED", 401, false), (ended.Reason, ended.Status, ended.WorthRetrying));
        using var nobody = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:9") };
        Assert.True((await Assert.ThrowsAsync<ServerException>(() => new JsonServerApi(nobody, "", "x/1").GetLimitsAsync(default))).WorthRetrying);
    }
}
