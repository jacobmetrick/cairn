#if DEBUG
using Cairn.Server.Accounts;
#endif
using Cairn.Server;
using Cairn.Server.Data;

bool migrateOnly = args.Contains(CairnServer.MigrateOnly);
var app = CairnServer.Build(args.Where(a => a != CairnServer.MigrateOnly).ToArray(), migrateOnly ? b => b.Configuration["Cairn:AutoMigrate"] = "true" : null);
try
{
    if (migrateOnly)
    {
        await app.Services.GetRequiredService<DatabaseStartup>().StartingAsync(CancellationToken.None);
        Console.WriteLine("The database is up to date.");
        return 0;
    }
#if DEBUG
    if (args is [DevToken.Command, var name])
    {
        await app.Services.GetRequiredService<DatabaseStartup>().StartingAsync(CancellationToken.None);
        Console.WriteLine(await DevToken.MakeAsync(app.Services, name));
        return 0;
    }
#endif
    await app.RunAsync();
    return 0;
}
catch (StartupException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
