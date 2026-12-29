using Microsoft.AspNetCore.Http.Features;

namespace Cairn.Server.Protocol;

/// <summary>
/// Answers a body past the limit with 413 and a reason. JSON calls have no limit by themselves. Kestrel enforces the same number while it
/// reads, which stops a body without a length, or with a wrong one. Addresses for files set their own limit.
/// </summary>
public sealed class CallSizeLimit(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http)
    {
        long? limit = http.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize;
        if (http.GetEndpoint()?.Metadata.GetMetadata<IOwnBodyLimit>() == null && limit is long max && http.Request.ContentLength > max)
        {
            await CairnError.CallTooBig(max).WriteAsync(http);
            return;
        }
        await next(http);
    }
}

/// <summary>Marks an address that checks its body's size itself.</summary>
public interface IOwnBodyLimit;
