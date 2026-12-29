using Cairn.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server;

/// <summary>For Docker: whether the server and its database work, and nothing else.</summary>
internal static class Health
{
    public static async Task<IResult> CheckAsync(IDbContextFactory<CairnDb> databases, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await using var db = await databases.CreateDbContextAsync(limit.Token);
            if (await db.Database.CanConnectAsync(limit.Token)) return Results.Text("ok");
        }
        catch (OperationCanceledException) { }
        return Results.Text("no database", statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}
