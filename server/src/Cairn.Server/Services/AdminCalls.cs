using Cairn.Server.Accounts;
using Cairn.Server.Protocol;
using Cairn.V1;
using Grpc.Core;

namespace Cairn.Server.Services;

public sealed class AdminCalls(Administration administration, ILogger<AdminCalls> log) : AdminService.AdminServiceBase
{
    private static CairnError NoUser() => CairnError.NotFound("There is no such user.");

    private async Task<AdminUser> UserAsync(string id, ServerCallContext context) => await administration.GetAsync(id, context.CancellationToken) ?? throw NoUser();

    /// <summary>Changes by admins are in the log, by IDs. Nobody shuts themselves out by mistake.</summary>
    private void Note(ServerCallContext context, string what, string user, bool notOneself)
    {
        var admin = Caller.Of(context.GetHttpContext()).UserId;
        if (notOneself && Guid.TryParse(user, out var id) && id == admin) throw CairnError.BadRequest("You can't do that to yourself.");
        log.LogInformation("Admin {Admin}: {What} for {User}", admin, what, Guid.TryParse(user, out var known) ? known : Guid.Empty);
    }

    [NeedsRight(Right.Admin)]
    public override Task<ListUsersResponse> ListUsers(ListUsersRequest request, ServerCallContext context) => administration.ListAsync(request, context.CancellationToken);

    [NeedsRight(Right.Admin)]
    public override async Task<GetUserResponse> GetUser(GetUserRequest request, ServerCallContext context) => new() { User = await UserAsync(request.UserId, context) };

    [NeedsRight(Right.Admin)]
    public override async Task<SetUserLimitResponse> SetUserLimit(SetUserLimitRequest request, ServerCallContext context)
    {
        Note(context, "storage limit", request.UserId, false);
        if (!await administration.SetLimitAsync(request.UserId, request.HasLimitBytes ? request.LimitBytes : null, context.CancellationToken)) throw NoUser();
        return new SetUserLimitResponse { User = await UserAsync(request.UserId, context) };
    }

    [NeedsRight(Right.Admin)]
    public override async Task<BlockUserResponse> BlockUser(BlockUserRequest request, ServerCallContext context)
    {
        Note(context, "block", request.UserId, true);
        return await administration.BlockAsync(request.UserId, true, context.CancellationToken) ? new BlockUserResponse() : throw NoUser();
    }

    [NeedsRight(Right.Admin)]
    public override async Task<UnblockUserResponse> UnblockUser(UnblockUserRequest request, ServerCallContext context)
    {
        Note(context, "unblock", request.UserId, false);
        return await administration.BlockAsync(request.UserId, false, context.CancellationToken) ? new UnblockUserResponse() : throw NoUser();
    }

    [NeedsRight(Right.Admin)]
    public override async Task<RevokeUserTokensResponse> RevokeUserTokens(RevokeUserTokensRequest request, ServerCallContext context)
    {
        Note(context, "end all tokens", request.UserId, false);
        return new RevokeUserTokensResponse { RevokedTokens = await administration.RevokeTokensAsync(request.UserId, context.CancellationToken) ?? throw NoUser() };
    }

    [NeedsRight(Right.Admin)]
    public override async Task<RemoveUserResponse> RemoveUser(RemoveUserRequest request, ServerCallContext context)
    {
        Note(context, "remove", request.UserId, true);
        return await administration.RemoveAsync(request.UserId, request.ConfirmDisplayName, context.CancellationToken) ? new RemoveUserResponse() : throw NoUser();
    }

    [NeedsRight(Right.Admin)]
    public override Task<ListUploadProblemsResponse> ListUploadProblems(ListUploadProblemsRequest request, ServerCallContext context) => administration.ProblemsAsync(request, context.CancellationToken);
}
