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

          cairn-cli info                        What the server is, and its limits
          cairn-cli import PATH...              Send tapes (.cairn) and run files (.run), whole folders too
          cairn-cli list [--trash]              Your runs, newest first
          cairn-cli get RUN FOLDER              Download a run's files
          cairn-cli trash RUN...                Put runs in the trash
          cairn-cli restore RUN...              Take them out again
          cairn-cli purge RUN... --yes          Delete runs for good
          cairn-cli empty-trash --yes           Delete everything in the trash for good

        --server ADDRESS    The server, or set CAIRN_SERVER
        --not-mine          import: somebody else played these
        --again             import: also what you once deleted for good
        --allow-http        Also use a server without HTTPS. For testing only: everything can be read on the way.

        The token is read from CAIRN_TOKEN, as other programs can see a command's words.
        """;

    private static readonly string[] Switches = ["--not-mine", "--again", "--allow-http", "--trash", "--yes"];

    private readonly HashSet<string> _switches = [];
    private readonly List<string> _words = [];
    private readonly string _address;
    private readonly string _token;
    private readonly TextWriter _output;

    private Commands(string[] args, IReadOnlyDictionary<string, string> environment, TextWriter output)
    {
        string? address = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--server") address = i + 1 < args.Length ? args[++i] : throw new UsageException("--server needs an address.");
            else if (Switches.Contains(args[i])) _switches.Add(args[i]);
            else if (args[i].StartsWith("--", StringComparison.Ordinal) && args[i] != "--help") throw new UsageException($"There is no {args[i]}. See cairn-cli help.");
            else _words.Add(args[i]);
        }
        _address = address ?? environment.GetValueOrDefault("CAIRN_SERVER", "");
        _token = environment.GetValueOrDefault("CAIRN_TOKEN", "").Trim();
        _output = output;
    }

    public static async Task<int> RunAsync(string[] args, IReadOnlyDictionary<string, string> environment, TextWriter output, TextWriter error, CancellationToken cancel = default)
    {
        try { return await new Commands(args, environment, output).RunAsync(cancel); }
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
        ["info"] => InfoAsync(cancel),
        ["import", _, ..] => ImportAsync(_words[1..], cancel),
        ["list"] => ListAsync(cancel),
        ["get", var run, var folder] => GetAsync(run, folder, cancel),
        ["trash", _, ..] => ChangeAsync(async (s, ids) => (await s.Runs.TrashRunsAsync(new TrashRunsRequest { RunIds = { ids } }, cancellationToken: cancel)).NotFoundIds, "in the trash"),
        ["restore", _, ..] => ChangeAsync(async (s, ids) => (await s.Runs.RestoreRunsAsync(new RestoreRunsRequest { RunIds = { ids } }, cancellationToken: cancel)).NotFoundIds, "restored"),
        ["purge", _, ..] => Sure("This deletes the runs for good, on the server and on your computers that sync.", () => ChangeAsync(async (s, ids) => (await s.Runs.PurgeRunsAsync(new PurgeRunsRequest { RunIds = { ids } }, cancellationToken: cancel)).NotFoundIds, "deleted for good")),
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
        if (_address.Length == 0) throw new UsageException("Which server? Add --server ADDRESS, or set CAIRN_SERVER.");
        if (withToken && _token.Length == 0) throw new UsageException("Set CAIRN_TOKEN to your token first.");
        return ServerConnection.Open(_address, _switches.Contains("--allow-http"), withToken ? _token : "");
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

    private async Task<int> ListAsync(CancellationToken cancel)
    {
        using var server = Connect();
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

    private static string Line(Run run)
    {
        var parts = new List<string>();
        if (run.Facts is { } f)
        {
            parts.Add((run.Branch?.BranchTime ?? f.StartTime).ToDateTime().ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            parts.Add(string.Join(" + ", f.Characters.Select(Name)) + (f.Ascension > 0 ? $" A{f.Ascension}" : ""));
            parts.Add(f.Result switch { RunResult.Victory => "victory", RunResult.Defeat => "defeat", RunResult.Abandoned => "abandoned", _ => "ended" } + (f.HasFloor ? $", floor {f.Floor}" : ""));
            parts.Add(f.Seed);
        }
        else parts.Add("not read yet: the server is older than the Recorder");
        if (run.Tapes.Count > 0) parts.Add(run.Tapes.Count == 1 ? "1 tape" : $"{run.Tapes.Count} tapes");
        if (run.RunFile != null) parts.Add(".run");
        if (run.Tapes.Any(t => t.NotMine) || run.RunFile is { NotMine: true }) parts.Add("not mine");
        parts.AddRange(run.OtherSeats.Select(s => $"also {s.User.DisplayName}'s seat"));
        return string.Join("  ", parts) + "  " + run.RunId;
    }

    /// <summary><c>CHARACTER.THE_FOOL</c> as <c>The Fool</c>.</summary>
    private static string Name(string id) => string.Join(' ', id[(id.LastIndexOf('.') + 1)..].Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));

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
            if (Path.GetFileName(name) != name || name is "" or "." or "..") throw new UsageException("The server sent a file name that can't be used.");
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
