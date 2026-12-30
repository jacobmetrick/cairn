using Cairn.Server.Accounts;
using Cairn.Server.Runs;
using Cairn.V1;
using Grpc.Core;

namespace Cairn.Server.Services;

public sealed class InfoCalls(CairnOptions options, ServerIdentity identity, Links links) : InfoService.InfoServiceBase
{
    [NeedsNothing]
    public override Task<GetInfoResponse> GetInfo(GetInfoRequest request, ServerCallContext context)
    {
        var limits = options.Limits;
        return Task.FromResult(new GetInfoResponse
        {
            ServerVersion = CairnServer.Version,
            ServerId = identity.Id.ToString(),
            DisplayName = options.DisplayName,
            MinClientVersions = { options.MinClientVersions },
            Features = { links.On ? [Links.Feature, RunSearch.Feature, RunStatistics.Feature] : [RunSearch.Feature, RunStatistics.Feature] },
            Limits = new Limits
            {
                MaxFileBytes = limits.MaxFileBytes,
                MaxRegisterItems = limits.MaxRegisterItems,
                MaxCheckItems = limits.MaxCheckItems,
                MaxPageSize = limits.MaxPageSize,
            },
        });
    }
}
