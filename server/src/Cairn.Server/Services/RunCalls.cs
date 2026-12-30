using Cairn.Server.Accounts;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Grpc.Core;

namespace Cairn.Server.Services;

public sealed class RunCalls(RunStore store, RunReader reader, OneAtATime turns, CairnOptions options) : RunService.RunServiceBase
{
    private static Caller Me(ServerCallContext context) => Caller.Of(context.GetHttpContext());

    private static void AtMost(int items, int most)
    {
        if (items > most) throw CairnError.BadRequest($"At most {most} items in one call.");
    }

    [NeedsRight(Right.Runs)]
    public override Task<CheckFilesResponse> CheckFiles(CheckFilesRequest request, ServerCallContext context)
    {
        AtMost(request.Files.Count, options.Limits.MaxCheckItems);
        return reader.CheckAsync(Me(context).UserId, request.Files, context.CancellationToken);
    }

    [NeedsRight(Right.Runs)]
    public override async Task<RegisterFilesResponse> RegisterTapes(RegisterTapesRequest request, ServerCallContext context)
    {
        AtMost(request.Tapes.Count, options.Limits.MaxRegisterItems);
        var (me, answer) = (Me(context), new RegisterFilesResponse());
        using var turn = await turns.RegisterAsync(me.UserId, context.CancellationToken);
        foreach (var tape in request.Tapes) answer.Results.Add(await store.RegisterTapeAsync(me.UserId, me.ComputerId, tape, context.CancellationToken));
        return answer;
    }

    [NeedsRight(Right.Runs)]
    public override async Task<RegisterFilesResponse> RegisterRunFiles(RegisterRunFilesRequest request, ServerCallContext context)
    {
        AtMost(request.RunFiles.Count, options.Limits.MaxRegisterItems);
        var (me, answer) = (Me(context), new RegisterFilesResponse());
        using var turn = await turns.RegisterAsync(me.UserId, context.CancellationToken);
        foreach (var file in request.RunFiles) answer.Results.Add(await store.RegisterRunFileAsync(me.UserId, file, context.CancellationToken));
        return answer;
    }

    [NeedsRight(Right.Runs)]
    public override Task<ListRunsResponse> ListRuns(ListRunsRequest request, ServerCallContext context) => reader.ListAsync(Me(context).UserId, request, context.CancellationToken);

    [NeedsRight(Right.Runs)]
    public override async Task<GetRunResponse> GetRun(GetRunRequest request, ServerCallContext context) =>
        new() { Run = await reader.GetAsync(Me(context).UserId, request.RunId, context.CancellationToken) ?? throw CairnError.NotFound("There is no such run.") };

    [NeedsRight(Right.Runs)]
    public override Task<ListChangesResponse> ListChanges(ListChangesRequest request, ServerCallContext context) => reader.ChangesAsync(Me(context).UserId, request.After, request.PageSize, context.CancellationToken);

    [NeedsRight(Right.Runs)]
    public override async Task<SetMineResponse> SetMine(SetMineRequest request, ServerCallContext context)
    {
        AtMost(request.TapeIds.Count + request.RunFileIds.Count, options.Limits.MaxCheckItems);
        return new SetMineResponse { NotFoundIds = { await store.SetMineAsync(Me(context).UserId, request.TapeIds, request.RunFileIds, request.NotMine, context.CancellationToken) } };
    }

    [NeedsRight(Right.Runs)]
    public override async Task<AnnotateRunResponse> AnnotateRun(AnnotateRunRequest request, ServerCallContext context)
    {
        var me = Me(context).UserId;
        bool there = await store.AnnotateAsync(me, request.RunId, request.HasStarred ? request.Starred : null, request.HasNote ? request.Note : null, context.CancellationToken);
        return new AnnotateRunResponse { Run = there ? await reader.GetAsync(me, request.RunId, context.CancellationToken) : throw CairnError.NotFound("There is no such run.") };
    }

    [NeedsRight(Right.Runs)]
    public override async Task<TrashRunsResponse> TrashRuns(TrashRunsRequest request, ServerCallContext context)
    {
        AtMost(request.RunIds.Count, options.Limits.MaxCheckItems);
        return new TrashRunsResponse { NotFoundIds = { await store.SetTrashAsync(Me(context).UserId, request.RunIds, true, context.CancellationToken) } };
    }

    [NeedsRight(Right.Runs)]
    public override async Task<RestoreRunsResponse> RestoreRuns(RestoreRunsRequest request, ServerCallContext context)
    {
        AtMost(request.RunIds.Count, options.Limits.MaxCheckItems);
        return new RestoreRunsResponse { NotFoundIds = { await store.SetTrashAsync(Me(context).UserId, request.RunIds, false, context.CancellationToken) } };
    }

    [NeedsRight(Right.Purge)]
    public override async Task<PurgeRunsResponse> PurgeRuns(PurgeRunsRequest request, ServerCallContext context)
    {
        AtMost(request.RunIds.Count, options.Limits.MaxCheckItems);
        return new PurgeRunsResponse { NotFoundIds = { await store.PurgeAsync(Me(context).UserId, request.RunIds, context.CancellationToken) } };
    }

    [NeedsRight(Right.Purge)]
    public override async Task<EmptyTrashResponse> EmptyTrash(EmptyTrashRequest request, ServerCallContext context)
    {
        if (request.TrashedBefore == null) throw CairnError.BadRequest("Say up to when, with trashed_before: only what the user has seen is deleted.");
        return new EmptyTrashResponse { PurgedRuns = await store.EmptyTrashAsync(Me(context).UserId, request.TrashedBefore.ToDateTime(), context.CancellationToken) };
    }
}
