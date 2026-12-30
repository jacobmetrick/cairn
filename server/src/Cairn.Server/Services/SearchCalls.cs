using Cairn.Server.Accounts;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Grpc.Core;

namespace Cairn.Server.Services;

public sealed class SearchCalls(RunSearch search, OneAtATime turns) : SearchService.SearchServiceBase
{
    [NeedsRight(Right.Runs)]
    public override async Task<SearchRunsResponse> SearchRuns(SearchRunsRequest request, ServerCallContext context)
    {
        var me = Caller.Of(context.GetHttpContext()).UserId;
        using var turn = await turns.SearchAsync(me, context.CancellationToken);
        return await search.SearchAsync(me, request, context.CancellationToken);
    }
}
