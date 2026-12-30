using System.Diagnostics;
using Cairn.Server.Accounts;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace Cairn.Server.Services;

/// <summary>The addresses for files, which are plain HTTP (API document, section 4). The rules, errors and log line are those of the calls.</summary>
public static class FileCalls
{
    public static void Map(WebApplication app)
    {
        var files = app.MapGroup("/v1/files").AddEndpointFilter(AroundAsync);
        files.MapPut("/{sha256}", PutAsync).WithMetadata(new OwnBodyLimit());
        files.MapGet("/{sha256}", GetAsync);
        app.MapGet("/v1/me/export", ExportAsync).AddEndpointFilter(AroundAsync);
    }

    private sealed class OwnBodyLimit : IOwnBodyLimit;

    [NeedsRight(Right.Runs)]
    private static async Task<IResult> PutAsync(string sha256, HttpContext http, UserFiles files)
    {
        await files.ReceiveAsync(Caller.Of(http).UserId, Hash(sha256), http.Request, http.RequestAborted);
        return Results.NoContent();
    }

    [NeedsRight(Right.Runs)]
    private static async Task<IResult> GetAsync(string sha256, HttpContext http, UserFiles files)
    {
        var hash = Hash(sha256);
        var bytes = await files.OpenAsync(Caller.Of(http).UserId, hash, http.RequestAborted) ?? throw CairnError.NotFound("There is no such file.");
        http.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(bytes, "application/octet-stream", hash.Text, entityTag: new EntityTagHeaderValue($"\"{hash.Text}\""), enableRangeProcessing: true);
    }

    /// <summary>Written while it is sent: it can be larger than the memory. One export at a time per user. If it breaks off, so does the download.</summary>
    [NeedsRight(Right.Runs)]
    private static async Task<IResult> ExportAsync(HttpContext http, Export export, OneAtATime turns)
    {
        var user = Caller.Of(http).UserId;
        var turn = await turns.ExportAsync(user, http.RequestAborted);
        http.Response.RegisterForDispose(turn);
        // .NET's zip writer still writes a few bytes directly, which Kestrel refuses otherwise.
        http.Features.GetRequiredFeature<IHttpBodyControlFeature>().AllowSynchronousIO = true;
        return Results.Stream(async output =>
        {
            using (turn) await export.WriteAsync(user, output, http.RequestAborted);
        }, "application/zip", "cairn-runs.zip");
    }

    private static FileHash Hash(string text) => FileHash.TryParse(text, out var hash) ? hash : throw CairnError.BadRequest("A file's address ends in its SHA-256: 64 lower-case hexadecimal characters.");

    internal static async ValueTask<object?> AroundAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var log = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(FileCalls));
        long start = Stopwatch.GetTimestamp();
        string outcome = "OK";
        try
        {
            await http.RequestServices.GetRequiredService<CallRules>().CheckAsync(http);
            return await next(context);
        }
        catch (CairnError e)
        {
            outcome = e.Reason;
            // Only for users: a stranger's bytes aren't worth waiting for.
            if (http.Features.Get<Caller>() != null) await http.RequestServices.GetRequiredService<UserFiles>().TakeRestAsync(http.Request, http.RequestAborted);
            await e.WriteAsync(http);
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            var err = CairnError.FileTooBig(http.RequestServices.GetRequiredService<CairnOptions>().Limits.MaxFileBytes);
            outcome = err.Reason;
            await err.WriteAsync(http);
        }
        catch (Exception e) when (http.RequestAborted.IsCancellationRequested || e is BadHttpRequestException)
        {
            outcome = "Cancelled"; // the client went away in the middle of its upload
            http.Abort();
        }
        catch (Exception e)
        {
            outcome = "INTERNAL";
            log.LogError(e, "{Method} a file failed", http.Request.Method);
            await CairnError.Internal().WriteAsync(http);
        }
        finally
        {
            log.LogInformation("{Method} a file {Outcome} {Milliseconds:0} ms", http.Request.Method, outcome, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        return Results.Empty;
    }
}
