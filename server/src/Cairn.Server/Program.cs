using Cairn.Server;
using Cairn.Server.Data;
using Microsoft.Extensions.Options;

try
{
    bool migrate = args is [HostCommands.Migrate];
    // Commands beside a running server log only what goes wrong. --migrate-only is the host's yes to the changes.
    await using var app = CairnServer.Build(args, b =>
    {
        if (migrate) b.Configuration["Cairn:AutoMigrate"] = "true";
        else if (args.Length > 0 && !args[0].StartsWith('-')) b.Logging.SetMinimumLevel(LogLevel.Warning).AddFilter(null, LogLevel.Warning);
    });
    if (await HostCommands.RunAsync(args, app.Services, Console.Out) is { } code) return code;
    await app.RunAsync();
    return 0;
}
catch (Exception e) when (e is StartupException or OptionsValidationException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
