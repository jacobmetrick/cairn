using Cairn.Server.Accounts;
using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.Server.Services;
using Cairn.Server.SignIn;
using Google.Protobuf.Reflection;
using Google.Rpc;
using Grpc.AspNetCore.Web;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Cairn.Server;

/// <summary>Puts the server together. The tests build the same one, on a free port.</summary>
public static class CairnServer
{
    public static string Version { get; } = typeof(CairnServer).Assembly.GetName().Version!.ToString(3);

    /// <summary>The types an error's details can have. JSON calls fail with an empty 500 if one is missing.</summary>
    internal static readonly TypeRegistry ErrorTypes = TypeRegistry.FromMessages(ErrorInfo.Descriptor);

    /// <param name="withoutDatabase">For tests of what needs none.</param>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, bool withoutDatabase = false)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        // The cookies' keys are meant to live only as long as the server, which this part of ASP.NET Core warns about.
        builder.Logging.AddFilter("Microsoft.AspNetCore.DataProtection", LogLevel.Error);
        builder.Services.AddOptions<CairnOptions>().BindConfiguration(CairnOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<CairnOptions>, SignInCheck>();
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
            // A connection that hardly sends anything is given up, and there can't be endless ones.
            o.Limits.MinRequestBodyDataRate = new MinDataRate(bytesPerSecond: 8 * 1024, gracePeriod: TimeSpan.FromSeconds(15));
            o.Limits.MaxConcurrentConnections = 1000;
        });
        builder.Services.AddOptions<KestrelServerOptions>().Configure<CairnOptions>((k, c) => k.Limits.MaxRequestBodySize = c.Limits.MaxCallBytes);

        builder.Services.TryAddSingleton(TimeProvider.System); // a test brings its own
        builder.Services.AddSingleton<Tokens>();
        builder.Services.AddSingleton<SignIns>();
        builder.Services.AddSingleton<RequestLimits>();
        Provider.Add(builder.Services);
        builder.Services.AddSingleton<IFileStore, FolderFileStore>();
        builder.Services.AddSingleton<UserFiles>();
        builder.Services.AddSingleton<OneAtATime>();
        builder.Services.AddSingleton<CleanUp>();
        builder.Services.AddSingleton<FileReading>();
        builder.Services.AddSingleton<RunStore>();
        builder.Services.AddSingleton<RunDetails>();
        if (!withoutDatabase) builder.Services.AddHostedService(s => s.GetRequiredService<RunDetails>());
        builder.Services.AddSingleton<RunReader>();
        builder.Services.AddSingleton<RunSearch>();
        builder.Services.AddSingleton<RunStatistics>();
        builder.Services.AddSingleton<Export>();
        builder.Services.AddSingleton<Links>();
        builder.Services.AddSingleton<Administration>();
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
        UseProxy(app);
        app.UseMiddleware<CallSizeLimit>();
        app.UseAuthentication(); // the provider's answers arrive here
        app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });
        app.MapGrpcService<InfoCalls>();
        app.MapGrpcService<SignInCalls>();
        app.MapGrpcService<AccountCalls>();
        app.MapGrpcService<RunCalls>();
        app.MapGrpcService<AdminCalls>();
        app.MapGrpcService<LinkCalls>();
        app.MapGrpcService<SearchCalls>();
        FileCalls.Map(app);
        LinkCalls.Map(app);
        Pages.Map(app);
        app.MapGet("/healthz", Health.CheckAsync);
        return app;
    }

    /// <summary>
    /// The proxy in front talks plain HTTP to this server under another name. The address players see is a setting, so no request can make one up; where a
    /// request came from is only believed if a trusted proxy says it.
    /// </summary>
    private static void UseProxy(WebApplication app)
    {
        var options = app.Services.GetRequiredService<CairnOptions>();
        var headers = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor, ForwardLimit = 1 };
        headers.KnownProxies.Clear();
        headers.KnownIPNetworks.Clear();
        foreach (string network in options.TrustedProxies) headers.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        app.UseForwardedHeaders(headers);
        if (!Uri.TryCreate(options.PublicUrl, UriKind.Absolute, out var address)) return;
        app.Use((http, next) =>
        {
            (http.Request.Scheme, http.Request.Host) = (address.Scheme, new HostString(address.Authority));
            return next(http);
        });
    }
}
