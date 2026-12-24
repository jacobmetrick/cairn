using System.Net;
using System.Net.Http;
using Cairn.Tape;
using CairnPlayback.Core;

/// <summary>"Open from link…" without a network: which links and addresses are refused, the download against made-up answers, and
/// the file names. <c>Playback.Check fetch URL</c> tries a real link.</summary>
static class LinkTest
{
    sealed class Site(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Asked = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    /// <summary>A body that gives <paramref name="bytes"/> bytes and then ends, breaks off or never goes on.</summary>
    sealed class Body(byte[] start, long bytes, string then = "end") : Stream
    {
        public long Given;
        public override async ValueTask<int> ReadAsync(Memory<byte> to, CancellationToken cancel = default)
        {
            if (Given >= bytes)
            {
                if (then == "breaks") throw new IOException("broken off");
                if (then == "stalls") await Task.Delay(Timeout.Infinite, cancel);
                return 0;
            }
            int n = (int)Math.Min(to.Length, bytes - Given);
            for (int i = 0; i < n; i++) to.Span[i] = Given + i < start.Length ? start[Given + i] : (byte)7;
            Given += n;
            return n;
        }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    static HttpResponseMessage Gives(Stream body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StreamContent(body) };
    static HttpResponseMessage GoesTo(string to) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(to, UriKind.RelativeOrAbsolute) } };

    static string Why(Action a)
    {
        try { a(); return ""; }
        catch (OperationCanceledException) { return "stopped"; }
        catch (Exception e) when (e is InvalidDataException or IOException) { return UiText.Of(e, m => "NO TEXT: " + m).English; }
    }

    public static void Run(Action<bool, string> check)
    {
        const string good = "https://files.example.com/run.cairn";
        check(TapeLink.Parse("  " + good + "\n").AbsoluteUri == good, "link: a pasted link, spaces and all");
        void Refused(string link, string text) => check(Why(() => TapeLink.Parse(link)).Contains(text), $"link: refused: {TapeText.Plain(link, 60)} ({Why(() => TapeLink.Parse(link))})");
        foreach (string s in new[] { null, "", "run.cairn", "www.example.com/run.cairn", "https://", "https://me:secret@example.com/a.cairn", "https://a.com/" + new string('x', 3000) }) Refused(s, "not a full link");
        foreach (string s in new[] { "http://example.com/a.cairn", "ftp://example.com/a.cairn", "file:///C:/a.cairn", "file://server/a.cairn", "steam://run/1", "javascript:alert(1)", "data:text/plain,CAIRN" }) Refused(s, "https://");
        foreach (string s in new[] { "https://localhost/a", "https://localhost./a", "https://x.localhost/a", "https://router/a", "https://printer.local/a", "https://127.0.0.1/a", "https://8.8.8.8/a", "https://2130706433/a", "https://0x7f.1/a", "https://[::1]/a", "https://[2606:4700::1111]/a" }) Refused(s, "own network");
        check(TapeLink.Site(TapeLink.Parse("https://\u0430pple.com/a")).StartsWith("xn--") && TapeLink.SiteOrNull("https://exa") == null, "link: look-alike letters are shown plain");

        foreach (string a in new[] { "0.0.0.0", "10.1.2.3", "127.0.0.1", "100.64.0.1", "169.254.169.254", "172.16.0.1", "172.31.255.255", "192.168.1.1", "192.0.0.1", "224.0.0.1", "255.255.255.255", "::", "::1", "::ffff:192.168.1.1", "fe80::1", "fc00::1", "fd12::1", "ff02::1", "64:ff9b::a00:1", "2002:a00:1::1" })
            check(!TapeLink.IsPublic(IPAddress.Parse(a)), "link: the player's own network: " + a);
        foreach (string a in new[] { "1.1.1.1", "100.128.0.1", "172.32.0.1", "192.169.0.1", "198.18.0.5", "::ffff:1.1.1.1", "2606:4700::1111", "64:ff9b::101:101" })
            check(TapeLink.IsPublic(IPAddress.Parse(a)), "link: on the internet: " + a);
        // The real connection, to a name that leads to this machine: refused before anything is sent. (A proxy may be here.)
        check(Why(() => TapeDownload.ConnectAsync(new DnsEndPoint("localhost", 9), false, default).GetAwaiter().GetResult()).Contains("own network"), "link: a name that leads to this machine");

        byte[] magic = TapeFormat.Magic;
        byte[] Get(Func<HttpRequestMessage, HttpResponseMessage> answer, Site site = null, CancellationToken cancel = default, double seconds = 30) =>
            TapeDownload.GetAsync(new Uri(good), null, cancel, site ?? new Site(answer), TimeSpan.FromSeconds(seconds)).GetAwaiter().GetResult();
        string Fails(Func<HttpRequestMessage, HttpResponseMessage> answer, double seconds = 30) => Why(() => Get(answer, seconds: seconds));

        check(Get(_ => Gives(new Body(magic, 200_000))).Length == 200_000, "link: a tape comes whole");
        check(Get(_ => Gives(new Body(magic, TapeLimits.FileBytes))).Length == TapeLimits.FileBytes, "link: a tape of the largest size");
        var endless = new Body(magic, long.MaxValue);
        check(Fails(_ => Gives(endless)).Contains("too big") && endless.Given <= TapeLimits.FileBytes + (64 << 10), "link: an endless file is stopped at the limit");
        var announced = new Body(magic, 100);
        check(Fails(_ => { var r = Gives(announced); r.Content.Headers.ContentLength = 1L << 40; return r; }).Contains("too big") && announced.Given == 0, "link: a file said to be too big is not read");
        var page = new Body("<!DOCTYPE html>"u8.ToArray(), 5_000_000);
        check(Fails(_ => Gives(page)).Contains("not to a tape") && page.Given <= 64 << 10, "link: a web page is seen at once");
        check(Fails(_ => Gives(new Body(magic, 0))).Contains("not to a tape") && Fails(_ => Gives(new Body(magic, 3))).Contains("not to a tape"), "link: nothing, or less than a tape's start");
        check(Fails(_ => Gives(new Body(magic, 1000, "breaks"))).Contains("connection"), "link: broken off halfway");
        check(Fails(_ => throw new HttpRequestException("no such host")).Contains("connection"), "link: no connection");
        check(Fails(_ => throw new HttpRequestException("wrapped", TapeLink.LocalAddress())).Contains("own network"), "link: a refusal while connecting keeps its reason");
        check(Fails(_ => Gives(new Body(magic, 1000, "stalls")), 0.2).Contains("too long"), "link: a stalled site");
        foreach (var code in new[] { 401, 403, 404, 410 }) check(Fails(_ => Gives(new Body(magic, 9), (HttpStatusCode)code)).Contains("expired"), "link: gone: " + code);
        check(Fails(_ => Gives(new Body(magic, 9), (HttpStatusCode)500)).Contains("500") && Fails(_ => new((HttpStatusCode)302)).Contains("302"), "link: another answer is named");

        using (var stop = new CancellationTokenSource(200))
            check(Why(() => Get(_ => Gives(new Body(magic, 1000, "stalls")), cancel: stop.Token)) == "stopped", "link: Cancel stops it");

        var hops = new Site(r => r.RequestUri.AbsolutePath switch { "/run.cairn" => GoesTo("/b"), "/b" => GoesTo("https://cdn.example.net/c"), _ => Gives(new Body(magic, 50)) });
        check(Get(null, hops).Length == 50 && hops.Asked.Select(r => r.RequestUri.Host).Last() == "cdn.example.net", "link: redirects are followed");
        check(hops.Asked.All(r => r.Headers.Select(h => h.Key).SequenceEqual(new[] { "User-Agent" }) && r.Headers.UserAgent.ToString() == "CairnPlayback" && r.Method == HttpMethod.Get), "link: a request says nothing of the player");
        var loop = new Site(_ => GoesTo(good));
        check(Why(() => Get(null, loop)).Contains("too many times") && loop.Asked.Count == TapeDownload.MaxRedirects + 1, "link: a loop of redirects ends");
        foreach (var (to, text) in new[] { ("http://example.com/a", "https://"), ("https://192.168.1.1/a", "own network"), ("https://localhost/a", "own network"), ("file:///C:/a", "https://"), ("//me:x@example.com/a", "not a full link") })
        {
            var led = new Site(r => r.RequestUri.Host == "files.example.com" ? GoesTo(to) : Gives(new Body(magic, 50)));
            check(Why(() => Get(null, led)).Contains(text) && led.Asked.Count == 1, "link: a redirect keeps the rules: " + to);
        }

        foreach (var (to, want) in new[] { ("/b?c=1", "https://files.example.com:444/b?c=1"), ("//cdn.example.net/b", "https://cdn.example.net/b"), ("b", "https://files.example.com:444/x/b"), ("?d", "https://files.example.com:444/x/run.cairn?d"), ("https://a.example.org/b", "https://a.example.org/b") })
            check(TapeLink.Next(new Uri("https://files.example.com:444/x/run.cairn"), to).AbsoluteUri == want, "link: a redirect leads to: " + want);

        byte[] tape = { 1, 2, 3 }, other = { 4 };
        string Name(string path, Func<string, byte[]> there = null) => TapeLink.FileName(new Uri("https://example.com/" + path), tape, there ?? (_ => null));
        check(Name("x/AB12-2026_run.cairn?ex=1&is=2") == "AB12-2026_run.cairn", "link: the file keeps its name");
        check(Name("a/..%2F..%2Fevil%3A1.CAIRN") == "evil_1.cairn", "link: a name is one plain file name: " + Name("a/..%2F..%2Fevil%3A1.CAIRN"));
        foreach (string p in new[] { "", "download?id=5", "con.cairn", "COM1.cairn", ".cairn", "%E5%8D%A1.cairn" }) check(Name(p).StartsWith("shared-") && Name(p) == Name(p), "link: no name of its own: " + p);
        check(Fits(Name(new string('n', 300) + ".cairn", n => n.EndsWith("-2.cairn") ? null : other)), "link: a long name fits the storage");
        const string real = "ZA1D8XB8TS64_CHARACTER_NECROBINDER_1_1797649667.cairn";
        check(Name(real) == real && Fits(real), "link: the Recorder's longest name is kept whole");
        check(TapeLink.FolderOf(new DateTime(2026, 1, 2, 23, 59, 0)) == "shared/2026-01-02", "link: a folder for each day");
        check(Name("run-one.cairn", n => n == "run-one.cairn" ? other : null) is { } added && added != "run-one.cairn" && added.StartsWith("run-one-"), "link: another tape of that name is never replaced");
        string hashed = Name("run-one.cairn", n => n == "run-one.cairn" ? other : null);
        check(Name("run-one.cairn", n => n == "run-one.cairn" || n == hashed ? other : null) is { } third && third != hashed && third != "run-one.cairn", "link: nor one of the name with the hash");
        check(Name("run-one.cairn", n => n == "run-one.cairn" ? other : n == hashed ? tape : null) == hashed, "link: the same tape again under its added name");
        check(Name("run-one.cairn", _ => tape) == "run-one.cairn", "link: the same tape again is the same file");
    }

    static bool Fits(string name) => (TapeLink.FolderOf(DateTime.Now) + "/" + name).Length <= 72;

    /// <summary>A real link, by hand: the download and the checks before a tape is kept.</summary>
    public static int Fetch(string link)
    {
        var took = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var uri = TapeLink.Parse(link);
            byte[] tape = TapeDownload.GetAsync(uri, null, default).GetAwaiter().GetResult();
            Console.WriteLine($"{tape.Length} bytes from {TapeLink.Site(uri)} in {took.Elapsed.TotalSeconds:0.0} s, kept as {TapeLink.FileName(uri, tape, _ => null)}");
            TapeVet.Require(tape, null, "fetched");
            Console.WriteLine("a tape Import would take");
            return 0;
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { Console.WriteLine($"refused after {took.Elapsed.TotalSeconds:0.0} s: {UiText.Of(e, m => m).English}  [{e.Message}]"); return 1; }
    }
}
