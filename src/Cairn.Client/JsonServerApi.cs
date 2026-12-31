#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Cairn.Client
{
    /// <summary>
    /// The server's calls as JSON, with nothing but the game's own .NET: the mod's way. The one file here with network code (src/t0.ps1). The caller
    /// makes the <see cref="HttpClient"/>, with the server's address, and decides whether it may go without HTTPS.
    /// </summary>
    public sealed class JsonServerApi : IServerApi, ISignInApi, IChangesApi, ILinksApi
    {
        /// <summary>Only so that a server can't fill the memory: far above what a server takes in (8 MiB unless its host raised it).</summary>
        public const long DefaultMaxFileBytes = 64 * 1024 * 1024;
        private const long MaxJsonBytes = 4 * 1024 * 1024;
        private const long MaxErrorBytes = 64 * 1024;

        private readonly HttpClient _http;
        private readonly string _token, _client;
        private readonly long _maxFileBytes;

        /// <param name="client">Name and version, such as <c>cairn-sync/1.0.0</c>.</param>
        public JsonServerApi(HttpClient http, string token, string client, long maxFileBytes = DefaultMaxFileBytes)
        {
            _http = http;
            _token = token;
            _client = client;
            _maxFileBytes = maxFileBytes;
        }

        public async Task<ServerLimits> GetLimitsAsync(CancellationToken cancel)
        {
            var info = await CallAsync(HttpMethod.Get, "v1/info", null, cancel).ConfigureAwait(false);
            var limits = info["limits"];
            return new ServerLimits
            {
                ServerId = Text(info["serverId"]),
                MaxFileBytes = Number(limits?["maxFileBytes"]),
                MaxRegisterItems = (int)Number(limits?["maxRegisterItems"]),
                MaxCheckItems = (int)Number(limits?["maxCheckItems"]),
                Features = Items(info["features"]).Select(Text).ToList(),
            };
        }

        public async Task<IReadOnlyList<FileState>> CheckFilesAsync(IReadOnlyList<LocalFile> files, CancellationToken cancel)
        {
            var list = new JsonArray(files.Select(f => (JsonNode)new JsonObject { ["sha256"] = f.Sha256, ["contentHash"] = f.ContentHash, ["recompressed"] = f.Recompressed }).ToArray());
            var answer = await CallAsync(HttpMethod.Post, "v1/files:check", new JsonObject { ["files"] = list }, cancel).ConfigureAwait(false);
            return Items(answer["states"]).Select(s => Choice<FileState>(s, "FILE_STATE_")).ToList();
        }

        public async Task PutFileAsync(string sha256, byte[] bytes, CancellationToken cancel)
        {
            using var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            await SendAsync(HttpMethod.Put, "v1/files/" + sha256, content, cancel).ConfigureAwait(false);
        }

        /// <summary>One file, checked against its hash and size limit.</summary>
        public async Task<byte[]> GetFileAsync(string sha256, CancellationToken cancel)
        {
            byte[] bytes = await SendAsync(HttpMethod.Get, "v1/files/" + sha256, null, c => ReadBoundedAsync(c, _maxFileBytes, cancel), cancel).ConfigureAwait(false);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), sha256, StringComparison.OrdinalIgnoreCase)) throw new ServerException("", 0, "The file didn't arrive whole.");
            return bytes;
        }

        public async Task<ServerChanges> ListChangesAsync(long after, CancellationToken cancel)
        {
            var answer = await CallAsync(HttpMethod.Get, "v1/changes?after=" + after.ToString(CultureInfo.InvariantCulture), null, cancel).ConfigureAwait(false);
            return new ServerChanges
            {
                ServerId = Text(answer["serverId"]), NextAfter = Number(answer["nextAfter"]), More = True(answer["more"]),
                // A kind of change this version doesn't know is left out.
                Changes = Items(answer["changes"]).Where(c => c?["run"] != null || c?["purged"] != null).Select(c => c["run"] is JsonNode run
                    ? new ServerChange
                    {
                        RunId = Text(run["runId"]), InTrash = Text(run["trashTime"]).Length > 0,
                        Start = Time(run["branch"]?["branchTime"]) is long taken && taken > 0 ? taken : Time(run["facts"]?["startTime"]), Seed = Text(run["facts"]?["seed"]),
                        RunFileSha256 = Text(run["runFile"]?["file"]?["sha256"]), RunFileName = Text(run["runFile"]?["fileName"]), Starred = True(run["starred"]), Note = Text(run["note"]),
                        Tapes = Items(run["tapes"]).Select(t => new ServerTape
                        {
                            TapeId = Text(t?["tapeId"]), Sha256 = Text(t?["file"]?["sha256"]), ContentHash = Text(t?["contentHash"]), FileName = Text(t?["fileName"]),
                            Computer = Text(t?["computer"]?["name"]), Seat = (int)Number(t?["seat"]), Shareable = True(t?["withoutAccountIds"]) && Text(t?["state"]) == "TAPE_STATE_READ",
                        }).ToList(),
                    }
                    : new ServerChange { RunId = Text(c["purged"]["runId"]), Purged = true, MergedInto = Text(c["purged"]["mergedIntoRunId"]) }).ToList(),
            };
        }

        public async Task<(bool Starred, string Note)> AnnotateAsync(string runId, bool starred, string note, CancellationToken cancel)
        {
            var answer = await CallAsync(HttpMethod.Post, "v1/runs/" + Uri.EscapeDataString(runId) + ":annotate", new JsonObject { ["starred"] = starred, ["note"] = note }, cancel).ConfigureAwait(false);
            return (True(answer["run"]?["starred"]), Text(answer["run"]?["note"]));
        }

        public async Task<IReadOnlyList<ServerLink>> ListLinksAsync(CancellationToken cancel) =>
            Items((await CallAsync(HttpMethod.Get, "v1/links", null, cancel).ConfigureAwait(false))["links"]).Select(LinkOf).ToList();

        public async Task<ServerLink> CreateLinkAsync(string tapeId, CancellationToken cancel) =>
            LinkOf((await CallAsync(HttpMethod.Post, "v1/links", new JsonObject { ["tapeId"] = tapeId }, cancel).ConfigureAwait(false))["link"]);

        public async Task WithdrawLinkAsync(string linkId, CancellationToken cancel) => await CallAsync(HttpMethod.Delete, "v1/links/" + Uri.EscapeDataString(linkId), null, cancel).ConfigureAwait(false);

        private static ServerLink LinkOf(JsonNode link) =>
            new ServerLink { LinkId = Text(link?["linkId"]), TapeId = Text(link?["tapeId"]), Url = Text(link?["url"]), ForGood = Text(link?["expireTime"]).Length == 0 };

        /// <summary>Everything the user stores, as a zip written to <paramref name="output"/> while it arrives.</summary>
        public Task ExportAsync(Stream output, CancellationToken cancel) =>
            SendAsync(HttpMethod.Get, "v1/me/export", null, async c => { await c.CopyToAsync(output, cancel).ConfigureAwait(false); return true; }, cancel);

        public async Task<IReadOnlyList<RegisterResult>> RegisterAsync(FileKind kind, IReadOnlyList<LocalFile> files, CancellationToken cancel)
        {
            bool tapes = kind == FileKind.Tape;
            var list = new JsonArray(files.Select(f =>
            {
                var item = new JsonObject { ["sha256"] = f.Sha256, ["fileName"] = f.Name, ["notMine"] = f.NotMine, ["again"] = f.Again };
                if (!tapes) item["origin"] = f.FromMod ? "RUN_FILE_ORIGIN_MOD" : "RUN_FILE_ORIGIN_ORIGINAL";
                return (JsonNode)item;
            }).ToArray());
            var answer = await CallAsync(HttpMethod.Post, tapes ? "v1/tapes:register" : "v1/run-files:register", new JsonObject { [tapes ? "tapes" : "runFiles"] = list }, cancel).ConfigureAwait(false);
            return Items(answer["results"]).Select(r => new RegisterResult
            {
                Outcome = Choice<RegisterOutcome>(r?["outcome"], "REGISTER_OUTCOME_"), RunId = Text(r?["runId"]), Message = Text(r?["message"]),
            }).ToList();
        }

        public async Task<SignInStarted> StartSignInAsync(SignInRequest request, CancellationToken cancel)
        {
            var body = new JsonObject
            {
                ["client"] = new JsonObject { ["name"] = request.ClientName, ["version"] = request.ClientVersion },
                ["computer"] = new JsonObject { ["id"] = request.ComputerId, ["name"] = request.ComputerName },
                ["profileLabel"] = request.ProfileLabel,
                ["profileKey"] = request.ProfileKey,
                // No more than the mod needs: other mods can read its files.
                ["rights"] = request.Links ? new JsonArray("RIGHT_RUNS", "RIGHT_LINKS") : new JsonArray("RIGHT_RUNS"),
            };
            var answer = await CallAsync(HttpMethod.Post, "v1/sign-ins", body, cancel).ConfigureAwait(false);
            return new SignInStarted
            {
                UserCode = Text(answer["userCode"]), SignInUrl = Text(answer["signInUrl"]), ShortUrl = Text(answer["shortUrl"]), PollSecret = Text(answer["pollSecret"]),
                ExpiresInSeconds = (int)Number(answer["expiresInSeconds"]), PollIntervalSeconds = (int)Number(answer["pollIntervalSeconds"]),
            };
        }

        public async Task<SignInAnswer> PollSignInAsync(string pollSecret, CancellationToken cancel)
        {
            var answer = await CallAsync(HttpMethod.Post, "v1/sign-ins:poll", new JsonObject { ["pollSecret"] = pollSecret }, cancel).ConfigureAwait(false);
            return new SignInAnswer
            {
                State = Choice<SignInOutcome>(answer["state"], "SIGN_IN_STATE_"), Token = Text(answer["token"]),
                UserId = Text(answer["user"]?["userId"]), UserName = Text(answer["user"]?["displayName"]),
            };
        }

        /// <summary>Ends the token on the server. One that had ended already is fine.</summary>
        public async Task SignOutAsync(CancellationToken cancel)
        {
            try { await CallAsync(HttpMethod.Post, "v1/me:signOut", new JsonObject(), cancel).ConfigureAwait(false); }
            catch (ServerException e) when (e.Status == 401) { }
        }

        private async Task<JsonNode> CallAsync(HttpMethod method, string path, JsonNode body, CancellationToken cancel)
        {
            using var content = body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            string text = await SendAsync(method, path, content, cancel).ConfigureAwait(false);
            try { return JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object"); }
            catch (JsonException e) { throw new ServerException(ServerException.NotCairn, 0, "The address answers, but not like a Cairn Server.", e); }
        }

        private Task<string> SendAsync(HttpMethod method, string path, HttpContent content, CancellationToken cancel) =>
            SendAsync(method, path, content, async c => Encoding.UTF8.GetString(await ReadBoundedAsync(c, MaxJsonBytes, cancel).ConfigureAwait(false)), cancel);

        private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent content, Func<HttpContent, Task<T>> read, CancellationToken cancel)
        {
            using var request = new HttpRequestMessage(method, path) { Content = content };
            if (!string.IsNullOrEmpty(_token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            request.Headers.TryAddWithoutValidation("Cairn-Client", _client);
            try
            {
                using var answer = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
                if (answer.IsSuccessStatusCode) return await read(answer.Content).ConfigureAwait(false);
                string errorText;
                try { errorText = Encoding.UTF8.GetString(await ReadBoundedAsync(answer.Content, MaxErrorBytes, cancel).ConfigureAwait(false)); }
                catch (ServerException) { errorText = ""; }
                throw Error((int)answer.StatusCode, errorText);
            }
            catch (HttpRequestException e) { throw new ServerException("", 0, "The server can't be reached.", e); }
            catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) { throw new ServerException("", 0, "The server didn't answer in time.", e); }
            catch (IOException e) when (e is not ServerException) { throw new ServerException("", 0, "The connection to the server broke off.", e); }
        }

        private static async Task<byte[]> ReadBoundedAsync(HttpContent content, long max, CancellationToken cancel)
        {
            if (content.Headers.ContentLength > max) throw new ServerException(ServerException.TooLarge, 0, "The server's answer is larger than allowed.");
            using var stream = await content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var memory = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            for (int read; (read = await stream.ReadAsync(buffer, 0, buffer.Length, cancel).ConfigureAwait(false)) > 0;)
            {
                if (memory.Length + read > max) throw new ServerException(ServerException.TooLarge, 0, "The server's answer is larger than allowed.");
                memory.Write(buffer, 0, read);
            }
            return memory.ToArray();
        }

        /// <summary>The server's error, or the bare status when something else answered, such as a proxy.</summary>
        internal static ServerException Error(int status, string text)
        {
            try
            {
                var error = JsonNode.Parse(text);
                return new ServerException(Text(Items(error?["details"]).FirstOrDefault()?["reason"]), status, Text(error?["message"]));
            }
            catch (Exception e) when (e is JsonException || e is InvalidOperationException)
            {
                return new ServerException("", status, $"The server answered with status {status}.");
            }
        }

        private static IEnumerable<JsonNode> Items(JsonNode list) => list is JsonArray a ? a : Enumerable.Empty<JsonNode>();
        private static bool True(JsonNode value) => value is JsonValue v && v.TryGetValue(out bool b) && b;
        /// <summary>Unix seconds, or 0.</summary>
        private static long Time(JsonNode value) => DateTimeOffset.TryParse(Text(value), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time.ToUnixTimeSeconds() : 0;
        private static string Text(JsonNode value) => value is JsonValue v && v.TryGetValue(out string s) ? s : "";

        /// <summary>int64 travels as text, int32 as a number.</summary>
        private static long Number(JsonNode value) =>
            value is not JsonValue v ? 0 : v.TryGetValue(out long n) ? n : v.TryGetValue(out string s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;

        /// <summary><c>FILE_STATE_IN_TRASH</c> as <c>InTrash</c>. One this client doesn't know is the first, "unspecified".</summary>
        private static T Choice<T>(JsonNode value, string prefix) where T : struct, Enum
        {
            string name = Text(value);
            return name.StartsWith(prefix, StringComparison.Ordinal) && Enum.TryParse(name.Substring(prefix.Length).Replace("_", ""), ignoreCase: true, out T choice) ? choice : default;
        }
    }
}
