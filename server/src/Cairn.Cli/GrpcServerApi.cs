using Cairn.Client;
using Cairn.V1;
using Google.Protobuf;
using Google.Rpc;
using Grpc.Core;
using FileState = Cairn.Client.FileState;
using RegisterOutcome = Cairn.Client.RegisterOutcome;
using RegisterResult = Cairn.Client.RegisterResult;

namespace Cairn.Cli;

/// <summary>The shared client's calls over gRPC-Web. Files are plain HTTP either way, so they go through <see cref="JsonServerApi"/>.</summary>
public sealed class GrpcServerApi(ServerConnection server) : IServerApi
{
    private readonly JsonServerApi _files = new(server.Http, server.Token, ServerConnection.ClientName);

    public async Task<ServerLimits> GetLimitsAsync(CancellationToken cancel)
    {
        var info = await Asked(async () => await server.Info.GetInfoAsync(new GetInfoRequest(), cancellationToken: cancel));
        return new ServerLimits { ServerId = info.ServerId, MaxFileBytes = info.Limits.MaxFileBytes, MaxCheckItems = info.Limits.MaxCheckItems, MaxRegisterItems = info.Limits.MaxRegisterItems };
    }

    public async Task<IReadOnlyList<FileState>> CheckFilesAsync(IReadOnlyList<LocalFile> files, CancellationToken cancel)
    {
        var request = new CheckFilesRequest { Files = { files.Select(f => new CheckFile { Sha256 = f.Sha256, ContentHash = f.ContentHash, Recompressed = f.Recompressed }) } };
        return (await Asked(async () => await server.Runs.CheckFilesAsync(request, cancellationToken: cancel))).States.Select(s => (FileState)(int)s).ToList();
    }

    public Task PutFileAsync(string sha256, byte[] bytes, CancellationToken cancel) => _files.PutFileAsync(sha256, bytes, cancel);

    public async Task<IReadOnlyList<RegisterResult>> RegisterAsync(FileKind kind, IReadOnlyList<LocalFile> files, CancellationToken cancel)
    {
        var answer = await Asked(async () => kind == FileKind.Tape
            ? await server.Runs.RegisterTapesAsync(new RegisterTapesRequest { Tapes = { files.Select(f => new RegisterTape { Sha256 = f.Sha256, FileName = f.Name, NotMine = f.NotMine, Again = f.Again }) } }, cancellationToken: cancel)
            : await server.Runs.RegisterRunFilesAsync(new RegisterRunFilesRequest { RunFiles = { files.Select(f => new RegisterRunFile { Sha256 = f.Sha256, FileName = f.Name, NotMine = f.NotMine, Again = f.Again, Origin = f.FromMod ? RunFileOrigin.Mod : RunFileOrigin.Original }) } }, cancellationToken: cancel));
        return answer.Results.Select(r => new RegisterResult { Outcome = (RegisterOutcome)(int)r.Outcome, RunId = r.RunId, Message = r.Message }).ToList();
    }

    private static async Task<T> Asked<T>(Func<Task<T>> call) where T : IMessage
    {
        try { return await call(); }
        catch (RpcException e) { throw new ServerException(e.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason, 0, ServerConnection.Explain(e), e); }
    }
}
