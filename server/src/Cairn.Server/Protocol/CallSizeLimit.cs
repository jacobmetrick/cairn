using Microsoft.AspNetCore.Http.Features;

namespace Cairn.Server.Protocol;

/// <summary>
/// Answers a call past the size limit with 413 and a reason. JSON calls have no limit by themselves. A body that doesn't say its length, as
/// gRPC-Web clients send it, is read up to the limit first: found out later, it would look like broken JSON. Addresses for files set their own limit.
/// </summary>
public sealed class CallSizeLimit(RequestDelegate next, CairnOptions options)
{
    public async Task InvokeAsync(HttpContext http)
    {
        long max = options.Limits.MaxCallBytes;
        if (http.GetEndpoint()?.Metadata.GetMetadata<IOwnBodyLimit>() == null)
        {
            if (http.Request.ContentLength > max || !await ReadWithoutLengthAsync(http, max))
            {
                await CairnError.CallTooBig(max).WriteAsync(http);
                return;
            }
        }
        await next(http);
    }

    /// <summary>False: the body is past the limit.</summary>
    private static async Task<bool> ReadWithoutLengthAsync(HttpContext http, long max)
    {
        if (http.Request.ContentLength != null || http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true) return true;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = null; // counted here
        var body = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        for (int read; (read = await http.Request.Body.ReadAsync(buffer, http.RequestAborted)) > 0;)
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
