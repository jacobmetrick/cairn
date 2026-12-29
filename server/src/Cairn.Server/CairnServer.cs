using Cairn.Server.Protocol;
using Cairn.Server.Services;
using Google.Protobuf.Reflection;
using Google.Rpc;
using Grpc.AspNetCore.Web;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;

namespace Cairn.Server;

/// <summary>Puts the server together. The tests build the same one, on a free port.</summary>
public static class CairnServer
{
    public static string Version { get; } = typeof(CairnServer).Assembly.GetName().Version!.ToString(3);

    /// <summary>The types an error's details can have. JSON calls fail with an empty 500 if one is missing.</summary>
    internal static readonly TypeRegistry ErrorTypes = TypeRegistry.FromMessages(ErrorInfo.Descriptor);

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        builder.Services.AddOptions<CairnOptions>().BindConfiguration(CairnOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton(s => s.GetRequiredService<IOptions<CairnOptions>>().Value);

        // Plain HTTP/1.1: the proxy in front handles HTTPS. gRPC-Web and JSON need nothing more.
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.ConfigureEndpointDefaults(e => e.Protocols = HttpProtocols.Http1);
            o.AddServerHeader = false;
        });
        builder.Services.AddOptions<KestrelServerOptions>().Configure<CairnOptions>((k, c) => k.Limits.MaxRequestBodySize = c.Limits.MaxCallBytes);

        builder.Services.AddSingleton<CallRules>();
        builder.Services.AddSingleton<ServerIdentity>();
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
        app.MapGet("/healthz", () => Results.Text("ok"));
        return app;
    }
}
