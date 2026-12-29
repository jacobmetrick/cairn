using System.Diagnostics;
using Cairn.V1;
using Grpc.Core;
using Grpc.Core.Interceptors;

namespace Cairn.Server.Protocol;

/// <summary>Around every call, JSON or gRPC-Web: the rules before it, one form for its errors, and one line in the log. gRPC-Web answers
/// errors with HTTP 200, so the log names the real status.</summary>
public sealed class CallInterceptor(CallRules rules, ILogger<CallInterceptor> log) : Interceptor
{
    private static readonly string GetInfo = $"/{InfoService.Descriptor.FullName}/{nameof(InfoService.InfoServiceBase.GetInfo)}";

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> next)
    {
        long start = Stopwatch.GetTimestamp();
        string outcome = "OK";
        try
        {
            // An old client must still be able to ask which version it needs.
            if (context.Method != GetInfo) rules.CheckClient(context.GetHttpContext());
            return await next(request, context);
        }
        catch (CairnError e)
        {
            outcome = e.Reason;
            throw e.ToRpc();
        }
        catch (RpcException e)
        {
            outcome = e.StatusCode.ToString();
            throw;
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            outcome = "Cancelled";
            throw;
        }
        catch (Exception e)
        {
            outcome = "INTERNAL";
            log.LogError(e, "{Method} failed", context.Method);
            throw CairnError.Internal().ToRpc();
        }
        finally
        {
            log.LogInformation("{Method} {Outcome} {Milliseconds:0} ms", context.Method, outcome, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
}
