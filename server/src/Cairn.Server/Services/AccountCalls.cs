using Cairn.Server.Accounts;
using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Services;

public sealed class AccountCalls(IDbContextFactory<CairnDb> databases, Tokens tokens, CairnOptions options) : AccountService.AccountServiceBase
{
    [NeedsToken]
    public override async Task<GetMeResponse> GetMe(GetMeRequest request, ServerCallContext context)
    {
        var caller = Caller.Of(context.GetHttpContext());
        await using var db = await databases.CreateDbContextAsync(context.CancellationToken);
        var user = await db.Users.Where(u => u.UserId == caller.UserId).Select(u => new { u.DisplayName, u.LimitBytes }).SingleAsync(context.CancellationToken);
        long used = await UserFiles.UsedAsync(db, caller.UserId, context.CancellationToken);
        return new GetMeResponse
        {
            User = new User { UserId = caller.UserId.ToString(), DisplayName = user.DisplayName },
            Storage = new Storage { UsedBytes = used, TrashBytes = await RunReader.TrashBytesAsync(db, caller.UserId, context.CancellationToken), LimitBytes = user.LimitBytes ?? options.Limits.DefaultUserBytes },
            Token = await tokens.GetAsync(caller.UserId, caller.TokenId, context.CancellationToken),
        };
    }

    [NeedsToken]
    public override async Task<SignOutResponse> SignOut(SignOutRequest request, ServerCallContext context)
    {
        var caller = Caller.Of(context.GetHttpContext());
        await tokens.RevokeAsync(caller.UserId, caller.TokenId, context.CancellationToken);
        return new SignOutResponse();
    }

    [NeedsRight(Right.Tokens)]
    public override async Task<ListTokensResponse> ListTokens(ListTokensRequest request, ServerCallContext context) =>
        new() { Tokens = { await tokens.ListAsync(Caller.Of(context.GetHttpContext()).UserId, context.CancellationToken) } };

    [NeedsRight(Right.Tokens)]
    public override async Task<CreateTokenResponse> CreateToken(CreateTokenRequest request, ServerCallContext context)
    {
        var caller = Caller.Of(context.GetHttpContext());
        string name = request.Name.Trim();
        if (name.Length is 0 or > 100 || name.Any(char.IsControl)) throw CairnError.BadRequest("A token needs a name of 1 to 100 characters.");
        if (request.Rights.Count == 0) throw CairnError.BadRequest("A token needs at least one right.");
        foreach (var right in request.Rights)
        {
            if (right == Right.Unspecified || !Enum.IsDefined(right)) throw CairnError.BadRequest("This server doesn't know one of the rights.");
            if (right == Right.Admin) throw CairnError.BadRequest("A personal token can't have admin rights.");
            // Else a token could give itself more than it was given.
            if (!caller.May(right)) throw CairnError.RightMissing(right);
        }
        var (token, info) = await tokens.CreatePersonalAsync(caller.UserId, name, request.Rights, context.CancellationToken);
        return new CreateTokenResponse { Token = token, TokenInfo = info };
    }

    [NeedsRight(Right.Tokens)]
    public override async Task<RevokeTokenResponse> RevokeToken(RevokeTokenRequest request, ServerCallContext context)
    {
        var caller = Caller.Of(context.GetHttpContext());
        if (!Guid.TryParse(request.TokenId, out var id) || !await tokens.RevokeAsync(caller.UserId, id, context.CancellationToken)) throw CairnError.NotFound("There is no such token.");
        return new RevokeTokenResponse();
    }
}
