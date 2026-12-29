using Cairn.Server.Accounts;
using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.Server.Services;
using Google.Protobuf.Reflection;
using Google.Rpc;
using Grpc.AspNetCore.Web;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Cairn.Server;

/// <summary>Puts the server together. The tests build the same one, on a free port.</summary>
public static class CairnServer
{
    /// <summary>Only brings the database up to date, then ends.</summary>
    public const string MigrateOnly = "--migrate-only";

    public static string Version { get; } = typeof(CairnServer).Assembly.GetName().Version!.ToString(3);

    /// <summary>The types an error's details can have. JSON calls fail with an empty 500 if one is missing.</summary>
    internal static readonly TypeRegistry ErrorTypes = TypeRegistry.FromMessages(ErrorInfo.Descriptor);

    /// <param name="withoutDatabase">For tests of what needs none.</param>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, bool withoutDatabase = false)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        builder.Services.AddOptions<CairnOptions>().BindConfiguration(CairnOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton(s => s.GetRequiredService<IOptions<CairnOptions>>().Value);

        builder.Services.AddDbContextFactory<CairnDb>((s, o) => CairnDb.Configure(o, s.GetRequiredService<CairnOptions>().Database));
        builder.Services.AddSingleton<ServerIdentity>();
        builder.Services.AddSingleton<DatabaseStartup>();
        if (!withoutDatabase) builder.Services.AddHostedService(s => s.GetRequiredService<DatabaseStartup>());

        // Plain HTTP/1.1: the proxy in front handles HTTPS. gRPC-Web and JSON need nothing more.
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.ConfigureEndpointDefaults(e => e.Protocols = HttpProtocols.Http1);
            o.AddServerHeader = false;
        });
        builder.Services.AddOptions<KestrelServerOptions>().Configure<CairnOptions>((k, c) => k.Limits.MaxRequestBodySize = c.Limits.MaxCallBytes);

        builder.Services.TryAddSingleton(TimeProvider.System); // a test brings its own
        builder.Services.AddSingleton<Tokens>();
        builder.Services.AddSingleton<IFileStore, FolderFileStore>();
        builder.Services.AddSingleton<UserFiles>();
        builder.Services.AddSingleton<CleanUp>();
        builder.Services.AddSingleton<FileReading>();
        builder.Services.AddSingleton<RunStore>();
        builder.Services.AddSingleton<RunReader>();
        if (!withoutDatabase) builder.Services.AddHostedService<Rereading>();
        if (!withoutDatabase) builder.Services.AddHostedService(s => s.GetRequiredService<CleanUp>());
        builder.Services.AddSingleton<CallRules>();
        builder.Services
            .AddGrpc(o =>
            {
                o.Interceptors.Add<CallInterceptor>();
                o.EnableDetailedErrors = false;
            })
            .AddJsonTranscoding(o =>
            {
                o.JsonSettings.WriteInt64sAsStrings = true;
                o.TypeRegistry = ErrorTypes;
            });

        var app = builder.Build();
        app.UseMiddleware<CallSizeLimit>();
        app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });
        app.MapGrpcService<InfoCalls>();
        app.MapGrpcService<AccountCalls>();
        app.MapGrpcService<RunCalls>();
        FileCalls.Map(app);
        app.MapGet("/healthz", Health.CheckAsync);
        return app;
    }
}
