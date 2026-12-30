using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace Cairn.Server.Protocol;

/// <summary>
/// Limits what one address may ask of the parts that need no token: starting a sign-in, polling, the pages, and public links. .NET's limiter forgets an address soon after
/// its minute, so a flood takes no lasting memory. There is no limit on how many addresses are known: past it, everybody else would be locked out.
/// </summary>
public sealed class RequestLimits : IDisposable
{
    public const int Seconds = 60;

    /// <summary>Per address and minute. Several players behind one address must fit, polling every two seconds.</summary>
    private static readonly Dictionary<string, int> Most = new() { ["start"] = 20, ["poll"] = 300, ["connect"] = 40, ["link"] = 60 };

    private readonly PartitionedRateLimiter<(string What, string Who)> _limiter = PartitionedRateLimiter.Create<(string What, string Who), (string, string)>(
        key => RateLimitPartition.GetFixedWindowLimiter(key, k => new FixedWindowRateLimiterOptions { PermitLimit = Most[k.Item1], Window = TimeSpan.FromSeconds(Seconds), QueueLimit = 0 }));

    public bool Allow(HttpContext http, string what) => Allow(what, Who(http));

    internal bool Allow(string what, string who)
    {
        using var lease = _limiter.AttemptAcquire((what, who));
        return lease.IsAcquired;
    }

    /// <summary>The same, for calls.</summary>
    public void Check(HttpContext http, string what)
    {
        if (Allow(http, what)) return;
        http.Response.Headers.RetryAfter = Seconds.ToString();
        throw CairnError.TooManyRequests();
    }

    /// <summary>One household or computer: with IPv6 it has a whole network of addresses, so the first half counts.</summary>
    public static string Who(HttpContext http)
    {
        if (http.Connection.RemoteIpAddress is not { } address) return "";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexString(address.GetAddressBytes(), 0, 8) : address.ToString();
    }

    public void Dispose() => _limiter.Dispose();
}
