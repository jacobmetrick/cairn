#nullable disable
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Cairn.Tape;

namespace CairnPlayback.Core
{
    /// <summary>
    /// The mod's only network code (t0.ps1 allows it in this file alone): fetches the file behind a link the player pasted and
    /// pressed Download for. One plain https request, as a browser makes it, that says nothing of the player: no cookies, no account.
    /// It returns bytes; whether they are a tape to keep is <see cref="TapeVet"/>'s to say, as for Import. Game-free.
    /// </summary>
    public static class TapeDownload
    {
        public const int MaxRedirects = 5;
        public static readonly TimeSpan ConnectTime = TimeSpan.FromSeconds(10), TotalTime = TimeSpan.FromSeconds(60);

        /// <summary>
        /// The file's bytes, at most <see cref="TapeLimits.FileBytes"/> and starting as a tape does. Throws
        /// <see cref="OperationCanceledException"/> when <paramref name="cancel"/> asks, else <see cref="InvalidDataException"/> or
        /// <see cref="IOException"/> with a text for the player.
        /// </summary>
        /// <param name="progress">Told the bytes so far, from any thread.</param>
        /// <param name="handler">The tests' own answers; null for the network.</param>
        public static async Task<byte[]> GetAsync(Uri link, Action<int> progress, CancellationToken cancel, HttpMessageHandler handler = null, TimeSpan? total = null)
        {
            string site = TapeLink.Site(TapeLink.Require(link));
            using var time = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            time.CancelAfter(total ?? TotalTime);
            using var client = new HttpClient(handler ?? Network(), disposeHandler: handler == null) { Timeout = Timeout.InfiniteTimeSpan };
            // Some hosts refuse a request that names no program. No version: nothing of the player's setup goes out.
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CairnPlayback");
            try
            {
                for (int hop = 0; ; hop++)
                {
                    using var answer = await client.GetAsync(link, HttpCompletionOption.ResponseHeadersRead, time.Token).ConfigureAwait(false);
                    if ((int)answer.StatusCode is 301 or 302 or 303 or 307 or 308 && answer.Headers.Location is { } next)
                    {
                        if (hop == MaxRedirects) throw TapeLink.Refused("link.redirects", "too many redirects", site);
                        link = TapeLink.Next(link, next.OriginalString);
                        continue;
                    }
                    if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                        throw TapeLink.Refused("link.gone", $"the site answered {(int)answer.StatusCode}", site);
                    if (answer.StatusCode != HttpStatusCode.OK) throw TapeLink.Refused("link.status", $"the site answered {(int)answer.StatusCode}", site, (int)answer.StatusCode);
                    if (answer.Content.Headers.ContentLength > TapeLimits.FileBytes) throw TooBig();
                    using var body = await answer.Content.ReadAsStreamAsync(time.Token).ConfigureAwait(false);
                    return await ReadAsync(body, progress, time.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw Texts.Of("link.slow", site).On(new IOException("the site took too long"));
            }
            catch (Exception e) when (e is HttpRequestException or IOException)
            {
                cancel.ThrowIfCancellationRequested();
                // A refusal made while connecting comes wrapped.
                for (var inner = e.InnerException; inner != null; inner = inner.InnerException) if (inner is InvalidDataException refused) throw refused;
                throw Texts.Of("link.no_connection", site).On(new IOException("no connection: " + TapeText.Plain(e.Message), e));
            }
        }

        private static async Task<byte[]> ReadAsync(Stream body, Action<int> progress, CancellationToken cancel)
        {
            var kept = new MemoryStream();
            var part = new byte[64 << 10];
            bool known = false;
            int n;
            while ((n = await body.ReadAsync(part, cancel).ConfigureAwait(false)) > 0)
            {
                if (kept.Length + n > TapeLimits.FileBytes) throw TooBig();
                kept.Write(part, 0, n);
                // Known by its first bytes: a web page is not read to its end.
                if (!known && kept.Length >= TapeFormat.Magic.Length) { RequireTape(kept); known = true; }
                progress?.Invoke((int)kept.Length);
            }
            if (!known) RequireTape(kept);
            return kept.ToArray();
        }

        private static void RequireTape(MemoryStream start)
        {
            if (!TapeFormat.HasMagic(start.GetBuffer().AsSpan(0, (int)start.Length), 0)) throw TapeLink.Refused("link.not_a_tape", "the link does not lead to a tape file");
        }

        private static InvalidDataException TooBig() => TapeLink.Refused("link.too_big", "the file is too big for a tape", TapeLimits.FileBytes >> 20);

        /// <summary>The network as a link needs it: certificates checked (the runtime's default), the system's proxy as a browser uses
        /// it, no cookies, nothing unpacked on the way, each redirect left to <see cref="GetAsync"/>.</summary>
        private static SocketsHttpHandler Network() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            // No trace headers either, should another mod or the game trace its own requests.
            ActivityHeadersPropagator = null,
            ConnectTimeout = ConnectTime,
            ConnectCallback = async (to, cancel) =>
                // Another host than the link's is the proxy the player's system names: often on this machine, and it looks names up itself.
                await ConnectAsync(to.DnsEndPoint, !to.DnsEndPoint.Host.Equals(to.InitialRequestMessage.RequestUri.IdnHost, StringComparison.OrdinalIgnoreCase), cancel).ConfigureAwait(false),
        };

        /// <summary>Connects to an address looked up and checked here, so a name can't lead to the player's own network.</summary>
        public static async Task<Stream> ConnectAsync(DnsEndPoint to, bool proxy, CancellationToken cancel)
        {
            var addresses = await Dns.GetHostAddressesAsync(to.Host, cancel).ConfigureAwait(false);
            if (!proxy) addresses = addresses.Where(TapeLink.IsPublic).ToArray();
            if (addresses.Length == 0) throw TapeLink.LocalAddress();
            for (int i = 0; ; i++)
            {
                var socket = new Socket(addresses[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    // A dead IPv6 route must not eat the whole time.
                    using var one = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    if (i + 1 < addresses.Length) one.CancelAfter(TimeSpan.FromSeconds(2));
                    await socket.ConnectAsync(addresses[i], to.Port, one.Token).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (Exception e) when (e is SocketException or OperationCanceledException && i + 1 < addresses.Length && !cancel.IsCancellationRequested) { socket.Dispose(); }
                catch { socket.Dispose(); throw; }
            }
        }
    }
}
