namespace Cairn.Server.Runs;

/// <summary>After a server update: reads again what an older reader has read, tapes it couldn't read first of all. It works beside the calls, one file at a time.</summary>
public sealed class Rereading(RunStore store, ILogger<Rereading> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            int count = await store.ReadAgainAsync(stop);
            if (count > 0) log.LogInformation("Read {Count} stored file(s) again", count);
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Reading the stored files again failed; the next start tries again"); }
    }
}
