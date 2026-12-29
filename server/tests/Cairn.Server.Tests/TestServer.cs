using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Cairn.Cli;
using Cairn.Server.Tests.Postgres;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Cairn.Server.Tests;

/// <summary>The real server on a free port of this computer, with its own settings, and a client for plain JSON.</summary>
public sealed class TestServer : IAsyncDisposable
{
    public WebApplication App { get; }
    public HttpClient Http { get; }
    public string Address { get; }
    public LogLines Log { get; } = new();

    private TestServer(WebApplication app, LogLines log)
    {
        App = app;
        Log = log;
        Address = app.Urls.Single();
        Http = new HttpClient { BaseAddress = new Uri(Address) };
    }

    /// <summary>Without a database: only what needs none works.</summary>
    public static Task<TestServer> StartAsync(params (string Key, string? Value)[] settings) => StartAsync(null, settings);

    public static async Task<TestServer> StartAsync(TestDatabase? database, params (string Key, string? Value)[] settings)
    {
        var log = new LogLines();
        var app = CairnServer.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, s.Value)));
            b.Configuration["urls"] = "http://127.0.0.1:0";
            b.Configuration["Cairn:Database"] = database?.Connection ?? "Host=none";
            b.Logging.ClearProviders().AddProvider(log);
        }, database == null);
        try { await app.StartAsync(); }
        catch { await app.DisposeAsync(); throw; }
        return new TestServer(app, log);
    }

    public ServerConnection Grpc() => ServerConnection.Open(Address, allowHttp: true);

    public async Task<(int Status, JsonNode? Json)> CallAsync(HttpMethod method, string path, string? json = null, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(method, path);
        if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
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
