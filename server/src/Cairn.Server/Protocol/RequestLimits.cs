using System.Net.Sockets;

namespace Cairn.Server.Protocol;

/// <summary>Limits what one address may ask of the parts that need no token: starting a sign-in, polling, and the pages. Bounded in memory so distributed traffic cannot grow it without end.</summary>
public sealed class RequestLimits(TimeProvider clock) : IDisposable
{
    public const int Seconds = 60;
    private const int MaxEntries = 10_000;

    /// <summary>Per address and minute. Several players behind one address must fit, polling every two seconds.</summary>
    private static readonly Dictionary<string, int> Most = new() { ["start"] = 20, ["poll"] = 300, ["connect"] = 40 };

    private readonly object _lock = new();
    private readonly Dictionary<(string What, string Who), (long Window, int Count)> _counts = new();
    private long _lastSweepWindow = long.MinValue;

    public bool Allow(HttpContext http, string what) => Allow(what, Who(http));

    internal bool Allow(string what, string who)
    {
        long window = clock.GetUtcNow().ToUnixTimeSeconds() / Seconds;
        var key = (what, who);
        lock (_lock)
        {
            if (window != _lastSweepWindow || _counts.Count >= MaxEntries)
            {
                foreach (var old in _counts.Where(p => p.Value.Window < window).Select(p => p.Key).ToList()) _counts.Remove(old);
                _lastSweepWindow = window;
            }
            if (_counts.TryGetValue(key, out var entry) && entry.Window == window)
            {
                if (entry.Count >= Most[what]) return false;
                _counts[key] = (window, entry.Count + 1);
                return true;
            }
            if (_counts.Count >= MaxEntries) return false; // fail closed under a flood of distinct addresses
            _counts[key] = (window, 1);
            return true;
        }
    }

    internal int TrackedEntries { get { lock (_lock) return _counts.Count; } }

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

    public void Dispose() { }
}
