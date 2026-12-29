using Cairn.Server.Accounts;
using Cairn.Server.Protocol;
using Cairn.Server.SignIn;
using Cairn.V1;
using Grpc.Core;

namespace Cairn.Server.Services;

public sealed class SignInCalls(SignIns signIns, RequestLimits limits, CallRules rules) : SignInService.SignInServiceBase
{
    [NeedsNothing]
    public override Task<StartSignInResponse> StartSignIn(StartSignInRequest request, ServerCallContext context)
    {
        var http = context.GetHttpContext();
        limits.Check(http, "start");
        rules.CheckClient(http);
        return signIns.StartAsync(request, RequestLimits.Who(http), context.CancellationToken);
    }

    [NeedsNothing]
    public override Task<PollSignInResponse> PollSignIn(PollSignInRequest request, ServerCallContext context)
    {
        limits.Check(context.GetHttpContext(), "poll");
        return signIns.PollAsync(request.PollSecret, context.CancellationToken);
    }
}
