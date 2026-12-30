using System.Threading.RateLimiting;

namespace Cairn.Server.Protocol;

/// <summary>Limits what one user can have under way at once, so that nobody takes the disk or the reader away from the others. The rest waits its turn.</summary>
public sealed class OneAtATime : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _uploads = Limiter(4, 100), _registering = Limiter(1, 100), _exports = Limiter(1, 2), _searches = Limiter(1, 10);

    private static PartitionedRateLimiter<Guid> Limiter(int most, int queue) => PartitionedRateLimiter.Create<Guid, Guid>(
        user => RateLimitPartition.GetConcurrencyLimiter(user, _ => new ConcurrencyLimiterOptions { PermitLimit = most, QueueLimit = queue, QueueProcessingOrder = QueueProcessingOrder.OldestFirst }));

    public Task<RateLimitLease> UploadAsync(Guid user, CancellationToken cancel) => TurnAsync(_uploads, user, cancel);
    public Task<RateLimitLease> RegisterAsync(Guid user, CancellationToken cancel) => TurnAsync(_registering, user, cancel);
    public Task<RateLimitLease> ExportAsync(Guid user, CancellationToken cancel) => TurnAsync(_exports, user, cancel);

    public Task<RateLimitLease> SearchAsync(Guid user, CancellationToken cancel) => TurnAsync(_searches, user, cancel);

    private static async Task<RateLimitLease> TurnAsync(PartitionedRateLimiter<Guid> limiter, Guid user, CancellationToken cancel)
    {
        var turn = await limiter.AcquireAsync(user, 1, cancel);
        if (turn.IsAcquired) return turn;
        turn.Dispose();
        throw CairnError.TooManyRequests();
    }

    public void Dispose()
    {
        _uploads.Dispose();
        _registering.Dispose();
        _exports.Dispose();
        _searches.Dispose();
    }
}
