using System.Security.Cryptography;
using Cairn.Cli;
using Cairn.Client;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using RegisterResult = Cairn.V1.RegisterResult;

namespace Cairn.Server.Tests.Postgres;

/// <summary>A server with users who upload made-up runs through the real client.</summary>
internal sealed class RunWorld : IAsyncDisposable
{
    public TestDatabase Database { get; private init; } = null!;
    public TestServer Server { get; private init; } = null!;

    public static async Task<RunWorld> StartAsync(params (string, string?)[] settings)
    {
        var database = await TestDatabase.CreateAsync();
        return new RunWorld { Database = database, Server = await TestServer.StartAsync(database, settings) };
    }

    public async Task<Player> PlayerAsync(string name)
    {
        string token = await Server.TokenAsync(await Server.UserAsync(name), Right.Runs, Right.Purge);
        return new Player(name, ServerConnection.Open(Server.Address, true, token), token);
    }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        await Database.DisposeAsync();
    }

    public sealed class Player(string name, ServerConnection server, string token)
    {
        public string Name => name;
        public string Token => token;
        public RunService.RunServiceClient Runs => server.Runs;
        private readonly JsonServerApi _files = new(server.Http, token, "test/1.0.0");

        public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

        public async Task<RegisterResult> TapeAsync(byte[] bytes, string fileName = "a.cairn", bool notMine = false, bool again = false)
        {
            await _files.PutFileAsync(Hash(bytes), bytes, default);
            return (await Runs.RegisterTapesAsync(new RegisterTapesRequest { Tapes = { new RegisterTape { Sha256 = Hash(bytes), FileName = fileName, NotMine = notMine, Again = again } } })).Results.Single();
        }

        public async Task<RegisterResult> RunFileAsync(byte[] bytes, RunFileOrigin origin = RunFileOrigin.Original, bool again = false)
        {
            await _files.PutFileAsync(Hash(bytes), bytes, default);
            return (await Runs.RegisterRunFilesAsync(new RegisterRunFilesRequest { RunFiles = { new RegisterRunFile { Sha256 = Hash(bytes), FileName = "1.run", Origin = origin, Again = again } } })).Results.Single();
        }

        public Task PutAsync(byte[] bytes) => _files.PutFileAsync(Hash(bytes), bytes, default);
        public async Task<Run> RunAsync(string id) => (await Runs.GetRunAsync(new GetRunRequest { RunId = id })).Run;
        public async Task<ListedRun[]> ListAsync(bool trash = false) => (await Runs.ListRunsAsync(new ListRunsRequest { Trash = trash })).Runs.ToArray();
        public async Task<ListChangesResponse> ChangesAsync(long after = 0, int size = 0) => await Runs.ListChangesAsync(new ListChangesRequest { After = after, PageSize = size });
        public Task TrashAsync(params string[] runs) => Runs.TrashRunsAsync(new TrashRunsRequest { RunIds = { runs } }).ResponseAsync;
        public Task RestoreAsync(params string[] runs) => Runs.RestoreRunsAsync(new RestoreRunsRequest { RunIds = { runs } }).ResponseAsync;
        public Task PurgeAsync(params string[] runs) => Runs.PurgeRunsAsync(new PurgeRunsRequest { RunIds = { runs } }).ResponseAsync;
        public async Task<Cairn.V1.FileState> StateAsync(byte[] bytes, bool tape = true)
        {
            var file = new CheckFile { Sha256 = Hash(bytes) };
            if (tape && Cairn.Tape.TapeReader.ReadSummary(bytes).index is { } index) (file.ContentHash, file.Recompressed) = (Convert.ToHexStringLower(index.Sha256), index.Repacked);
            return (await Runs.CheckFilesAsync(new CheckFilesRequest { Files = { file } })).States.Single();
        }
    }
}
