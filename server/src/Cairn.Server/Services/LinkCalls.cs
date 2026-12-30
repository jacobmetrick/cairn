using Cairn.Server.Accounts;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Grpc.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;

namespace Cairn.Server.Services;

/// <summary>Making and withdrawing public links, and the address itself: the only one that gives a stranger something a user stored.</summary>
public sealed class LinkCalls(Links links) : LinkService.LinkServiceBase
{
    private static Guid Me(ServerCallContext context) => Caller.Of(context.GetHttpContext()).UserId;

    [NeedsRight(Right.Links)]
    public override async Task<CreateLinkResponse> CreateLink(CreateLinkRequest request, ServerCallContext context) =>
        new() { Link = await links.CreateAsync(Me(context), request.TapeId, End(request), context.CancellationToken) };

    [NeedsRight(Right.Links)]
    public override async Task<ListLinksResponse> ListLinks(ListLinksRequest request, ServerCallContext context) =>
        new() { Links = { await links.ListAsync(Me(context), context.CancellationToken) } };

    [NeedsRight(Right.Links)]
    public override async Task<WithdrawLinkResponse> WithdrawLink(WithdrawLinkRequest request, ServerCallContext context) =>
        await links.WithdrawAsync(Me(context), request.LinkId, context.CancellationToken) ? new WithdrawLinkResponse() : throw CairnError.NotFound("There is no such link.");

    private static DateTime? End(CreateLinkRequest request)
    {
        try { return request.ExpireTime?.ToDateTime(); }
        catch (InvalidOperationException) { throw CairnError.BadRequest("The end is no time."); }
    }

    public static void Map(WebApplication app) => app.MapMethods(Links.Path + "/{token}/{name}", [HttpMethods.Get, HttpMethods.Head], OpenAsync).AddEndpointFilter(FileCalls.AroundAsync);

    [NeedsNothing]
    private static async Task<IResult> OpenAsync(string token, string name, HttpContext http, Links links, RequestLimits limits)
    {
        limits.Check(http, "link");
        // Withdrawn means withdrawn: nobody on the way may keep a copy to hand out. And it is for those it was sent to, not for search engines.
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Robots-Tag"] = "noindex";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        if (!name.EndsWith(".cairn", StringComparison.OrdinalIgnoreCase) || await links.OpenAsync(token, http.RequestAborted) is not var (bytes, fileName)) throw CairnError.NotFound("This link doesn't work, or not any more.");
        // A stranger who hardly reads can't keep a connection for hours.
        if (http.Features.Get<IHttpMinResponseDataRateFeature>() is { } rate) rate.MinDataRate = new MinDataRate(bytesPerSecond: 8 * 1024, gracePeriod: TimeSpan.FromSeconds(15));
        return Results.File(bytes, "application/octet-stream", fileName);
    }
}
