using Cairn.Server.Accounts;
using Microsoft.AspNetCore.Http.Features;

namespace Cairn.Server.Protocol;

/// <summary>
/// Answers a call past the size limit with 413 and a reason. JSON calls have no limit by themselves. A body that doesn't say its length, as gRPC-Web
/// clients send it, is read up to the limit first: found out later, it would look like broken JSON. A stranger's calls are all small, so theirs may only
/// be small: larger ones need a token before anything is read. Addresses for files check their bodies themselves.
/// </summary>
public sealed class CallSizeLimit(RequestDelegate next, CairnOptions options, CallRules rules)
{
    private const long MostForStrangers = 16 * 1024;
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(30);

    public async Task InvokeAsync(HttpContext http)
    {
        // No address, no body: it gets its 404 unread.
        if (http.GetEndpoint() is not { } endpoint || endpoint.Metadata.GetMetadata<IOwnBodyLimit>() != null || http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true)
        {
            await next(http);
            return;
        }
        long max = options.Limits.MaxCallBytes;
        if (http.Request.ContentLength > max) { await CairnError.CallTooBig(max).WriteAsync(http); return; }
        if (http.Request.ContentLength is null or > MostForStrangers)
        {
            bool open = endpoint.Metadata.GetMetadata<NeedsNothingAttribute>() != null;
            bool known = !open && await rules.FindCallerAsync(http) != null;
            if (http.Request.ContentLength != null && !known)
            {
                await (open ? CairnError.CallTooBig(Math.Min(max, MostForStrangers)) : CairnError.TokenEnded()).WriteAsync(http);
                return;
            }
            if (http.Request.ContentLength == null && !await ReadWithoutLengthAsync(http, known ? max : Math.Min(max, MostForStrangers))) { await CairnError.CallTooBig(known ? max : MostForStrangers).WriteAsync(http); return; }
        }
        await next(http);
    }

    /// <summary>False: the body is past the limit.</summary>
    private static async Task<bool> ReadWithoutLengthAsync(HttpContext http, long max)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = null; // counted here
        using var time = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        time.CancelAfter(MostTime);
        var body = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        for (int read; (read = await http.Request.Body.ReadAsync(buffer, time.Token)) > 0;)
        {
            if (body.Length + read > max) return false;
            body.Write(buffer, 0, read);
        }
        body.Position = 0;
        http.Request.Body = body;
        return true;
    }
}

/// <summary>Marks an address that checks its body's size itself.</summary>
public interface IOwnBodyLimit;
