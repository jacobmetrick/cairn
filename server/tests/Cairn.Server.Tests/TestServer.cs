using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Cairn.Cli;
using Cairn.Server.Accounts;
using Cairn.Server.Data;
using Cairn.Server.Tests.Postgres;
using Cairn.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cairn.Server.Tests;

/// <summary>The real server on a free port of this computer, with its own settings, and a client for plain JSON.</summary>
public sealed class TestServer : IAsyncDisposable
{
    public WebApplication App { get; }
    public HttpClient Http { get; }
    public string Address { get; }
    public LogLines Log { get; }
    public TestClock Clock { get; }

    private readonly string _data;

    public string[] StoredFiles() => Directory.GetFiles(Path.Combine(_data, "files"), "*", SearchOption.AllDirectories);
    public string[] IncomingFiles() => Directory.GetFiles(Path.Combine(_data, "incoming"));

    private TestServer(WebApplication app, LogLines log, TestClock clock, string data)
    {
        _data = data;
        App = app;
        Log = log;
        Clock = clock;
        Address = app.Urls.Single();
        Http = new HttpClient { BaseAddress = new Uri(Address) };
    }

    /// <summary>Without a database: only what needs none works.</summary>
    public static Task<TestServer> StartAsync(params (string Key, string? Value)[] settings) => StartAsync(null, settings);

    public static async Task<TestServer> StartAsync(TestDatabase? database, params (string Key, string? Value)[] settings)
    {
        var (log, clock) = (new LogLines(), new TestClock());
        string data = Directory.CreateTempSubdirectory("cairn-test-").FullName;
        var app = CairnServer.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, s.Value)));
            b.Configuration["Cairn:DataFolder"] = data;
            b.Configuration["urls"] ??= "http://127.0.0.1:0";
            b.Configuration["Cairn:Database"] = database?.Connection ?? "Host=none";
            b.Services.AddSingleton<TimeProvider>(clock);
            b.Logging.ClearProviders().AddProvider(log);
        }, database == null);
        try { await app.StartAsync(); }
        catch
        {
            await app.DisposeAsync();
            Directory.Delete(data, recursive: true);
            throw;
        }
        return new TestServer(app, log, clock, data);
    }

    public ServerConnection Grpc() => ServerConnection.Open(Address, allowHttp: true);

    /// <summary>A user as a sign-in would make it.</summary>
    public async Task<Guid> UserAsync(string name)
    {
        await using var db = await App.Services.GetRequiredService<IDbContextFactory<CairnDb>>().CreateDbContextAsync();
        var user = new UserRow { UserId = Guid.NewGuid(), Issuer = "https://provider.test", Subject = "id-" + name, DisplayName = name };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    }

    public async Task<string> TokenAsync(Guid user, params Right[] rights) =>
        (await App.Services.GetRequiredService<Tokens>().CreatePersonalAsync(user, "test", rights, CancellationToken.None)).Token;

    public async Task<(int Status, JsonNode? Json)> CallAsync(HttpMethod method, string path, string? json = null, string? token = null, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(method, path);
        if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (token != null) request.Headers.Add("Authorization", "Bearer " + token);
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        using var answer = await Http.SendAsync(request);
        string text = await answer.Content.ReadAsStringAsync();
        return ((int)answer.StatusCode, text.StartsWith('{') ? JsonNode.Parse(text) : null);
    }

    public static string? Reason(JsonNode? error) => (string?)error?["details"]?[0]?["reason"];

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await App.DisposeAsync();
        Directory.Delete(_data, recursive: true);
    }
}

public sealed class LogLines : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<string> _lines = new();
    public string Text => string.Join('\n', _lines);
    public ILogger CreateLogger(string category) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => level >= LogLevel.Debug;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format) => _lines.Enqueue($"{level}: {format(state, e)} {e}");
    public void Dispose() { }
}

/// <summary>The time, moved by the test. It starts at the real one, as the database has its own clock.</summary>
public sealed class TestClock : TimeProvider
{
    // Whole seconds: the database keeps microseconds, .NET more.
    public DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    public override DateTimeOffset GetUtcNow() => Now;
}
