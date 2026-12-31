#nullable disable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cairn.Client
{
    /// <summary>The address of a server as a player types it.</summary>
    public static class ServerAddress
    {
        /// <summary>
        /// The address in the one form tokens are kept under, such as <c>https://cairn.my.org</c>, or null when it is none. Whatever follows the
        /// name is dropped, as players paste addresses of pages. Without HTTPS only with <paramref name="allowHttp"/>, which is for tests.
        /// </summary>
        public static string Parse(string typed, bool allowHttp)
        {
            typed = (typed ?? "").Trim();
            if (typed.Length == 0 || typed.Length > 300) return null;
            if (!typed.Contains("://", StringComparison.Ordinal)) typed = "https://" + typed;
            if (!Uri.TryCreate(typed, UriKind.Absolute, out var uri) || uri.Host.Length == 0 || uri.UserInfo.Length > 0) return null;
            return MayOpen(uri, allowHttp) ? uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant() : null;
        }

        /// <summary>
        /// Whether a sign-in page the server names may be opened: allowed scheme, no userinfo, path <c>/connect</c>, and (when <paramref name="server"/> is
        /// given) the exact same origin as the server the player entered.
        /// </summary>
        public static bool MayOpen(string page, bool allowHttp, string server = null)
        {
            if (!Uri.TryCreate(page, UriKind.Absolute, out var uri) || !MayOpen(uri, allowHttp) || uri.UserInfo.Length > 0) return false;
            if (uri.AbsolutePath != "/connect" && !uri.AbsolutePath.StartsWith("/connect/", StringComparison.Ordinal)) return false;
            if (string.IsNullOrEmpty(server)) return true;
            return Uri.TryCreate(server, UriKind.Absolute, out var own)
                && string.Equals(uri.GetLeftPart(UriPartial.Authority), own.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>What to say when <see cref="MayOpen(string, bool, string)"/> refused a page the server named: it is fine but at another address, or it is no Cairn Server's.</summary>
        public static ServerException Refusal(string page, bool allowHttp)
        {
            if (!MayOpen(page, allowHttp)) return new ServerException(ServerException.NotCairn, 0, "The address answers, but not like a Cairn Server.");
            var uri = new Uri(page);
            string own = uri.Scheme == Uri.UriSchemeHttps ? uri.Authority : uri.GetLeftPart(UriPartial.Authority);
            return new ServerException(ServerException.OtherAddress, 0, $"This server's own address is {own}. Use that one.") { Address = own };
        }

        private static bool MayOpen(Uri uri, bool allowHttp) => uri.Scheme == Uri.UriSchemeHttps || (allowHttp && uri.Scheme == Uri.UriSchemeHttp);
    }

    /// <summary>What is being connected, for the server's page and its list of tokens.</summary>
    public sealed class SignInRequest
    {
        public string ClientName = "", ClientVersion = "";
        /// <summary>Random, made once on this computer.</summary>
        public string ComputerId = "";
        public string ComputerName = "";
        /// <summary>For people, such as "Profile 1".</summary>
        public string ProfileLabel = "";
        /// <summary>The client's own key for it, such as <c>modded/profile2</c>.</summary>
        public string ProfileKey = "";
        /// <summary>Also ask for the right to make public links. Only a server that has them knows it.</summary>
        public bool Links;
    }

    /// <summary>A sign-in that has started: what the player needs for the browser.</summary>
    public sealed class SignInStarted
    {
        public string UserCode = "", SignInUrl = "", ShortUrl = "";
        /// <summary>Never shown, logged or stored.</summary>
        public string PollSecret = "";
        public int ExpiresInSeconds, PollIntervalSeconds;
    }

    /// <summary><c>cairn.v1.SignInState</c>.</summary>
    public enum SignInOutcome { Unspecified = 0, Pending = 1, Done = 2, Refused = 3, Expired = 4 }

    public sealed class SignInAnswer
    {
        public SignInOutcome State;
        /// <summary>Only with <see cref="SignInOutcome.Done"/>, and the server gives it once.</summary>
        public string Token = "";
        public string UserId = "", UserName = "";
    }

    public interface ISignInApi
    {
        Task<SignInStarted> StartSignInAsync(SignInRequest request, CancellationToken cancel);
        Task<SignInAnswer> PollSignInAsync(string pollSecret, CancellationToken cancel);
    }

    /// <summary>Signing in through the browser: starts it, tells the caller what to show, and asks until the player is done there.</summary>
    public sealed class SignIn
    {
        private readonly ISignInApi _server;
        private readonly bool _allowHttp;
        private readonly string _serverAddress;
        private readonly Func<TimeSpan, CancellationToken, Task> _wait;

        /// <param name="wait">For tests; else it really waits.</param>
        /// <param name="serverAddress">The server address the player entered; when set, the sign-in page must share its origin.</param>
        public SignIn(ISignInApi server, bool allowHttp, Func<TimeSpan, CancellationToken, Task> wait = null, string serverAddress = null)
        {
            _server = server;
            _allowHttp = allowHttp;
            _serverAddress = serverAddress;
            _wait = wait ?? Task.Delay;
        }

        /// <param name="show">Called once, before the waiting starts.</param>
        /// <returns><see cref="SignInOutcome.Done"/>, <see cref="SignInOutcome.Refused"/> or <see cref="SignInOutcome.Expired"/>.</returns>
        public async Task<SignInAnswer> RunAsync(SignInRequest request, Action<SignInStarted> show, CancellationToken cancel)
        {
            var start = await _server.StartSignInAsync(request, cancel).ConfigureAwait(false);
            if (start.PollSecret.Length == 0 || start.UserCode.Length == 0) throw new ServerException(ServerException.NotCairn, 0, "The address answers, but not like a Cairn Server.");
            if (!ServerAddress.MayOpen(start.SignInUrl, _allowHttp, _serverAddress)) throw ServerAddress.Refusal(start.SignInUrl, _allowHttp);
            if (start.ShortUrl.Length > 0 && !ServerAddress.MayOpen(start.ShortUrl, _allowHttp, _serverAddress)) throw ServerAddress.Refusal(start.ShortUrl, _allowHttp);
            show(start);
            var pause = TimeSpan.FromSeconds(Math.Clamp(start.PollIntervalSeconds, 1, 30));
            // By the pauses, not the clock, which a computer that slept or the player can move.
            for (var left = TimeSpan.FromSeconds(Math.Clamp(start.ExpiresInSeconds, 1, 3600)); left > TimeSpan.Zero; left -= pause)
            {
                await _wait(pause, cancel).ConfigureAwait(false);
                SignInAnswer answer;
                try { answer = await _server.PollSignInAsync(start.PollSecret, cancel).ConfigureAwait(false); }
                catch (ServerException e) when (e.WorthRetrying) { continue; } // a moment without network, or too fast
                switch (answer.State)
                {
                    case SignInOutcome.Done when answer.Token.Length > 0: return answer;
                    case SignInOutcome.Refused:
                    case SignInOutcome.Expired: return answer;
                }
            }
            return new SignInAnswer { State = SignInOutcome.Expired };
        }
    }
}
