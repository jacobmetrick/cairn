using Cairn.V1;
using Grpc.Core;

namespace Cairn.Cli;

/// <summary>What the tool can do. Exit code 0: done, 1: the server or the network said no, 2: wrong use.</summary>
public static class Commands
{
    private const string Help = """
        cairn-cli: the command-line tool for a Cairn Server.

          cairn-cli info <address>    What the server is, and its limits

        --allow-http    Also call a server without HTTPS. For testing only: everything can be read on the way.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        bool allowHttp = args.Contains("--allow-http");
        string[] words = args.Where(a => a != "--allow-http").ToArray();
        try
        {
            switch (words)
            {
                case ["info", var address]:
                    await InfoAsync(address, allowHttp, output);
                    return 0;
                case [] or ["help"] or ["--help"]:
                    await output.WriteLineAsync(Help);
                    return 0;
                default:
                    await error.WriteLineAsync(Help);
                    return 2;
            }
        }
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
    }

    private static async Task InfoAsync(string address, bool allowHttp, TextWriter output)
    {
        using var server = ServerConnection.Open(address, allowHttp);
        var info = await new InfoService.InfoServiceClient(server.Channel).GetInfoAsync(new GetInfoRequest());
        await output.WriteLineAsync($"{info.DisplayName}, version {info.ServerVersion}");
        await output.WriteLineAsync($"Server ID:   {info.ServerId}");
        await output.WriteLineAsync($"Largest file: {info.Limits.MaxFileBytes / 1024.0 / 1024.0:0.#} MiB");
        foreach (var (client, version) in info.MinClientVersions.OrderBy(p => p.Key, StringComparer.Ordinal)) await output.WriteLineAsync($"Needs {client} {version} or newer");
        if (info.Features.Count > 0) await output.WriteLineAsync($"Extras:      {string.Join(", ", info.Features)}");
    }
}

/// <summary>The user called the tool in a way it can't work with. The message says what to do.</summary>
public sealed class UsageException(string message) : Exception(message);
