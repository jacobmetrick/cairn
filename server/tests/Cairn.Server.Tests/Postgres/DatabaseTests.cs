using Cairn.Server.Data;
using Npgsql;

namespace Cairn.Server.Tests.Postgres;

[Trait("Needs", "Postgres")]
public sealed class DatabaseTests
{
    [PostgresFact]
    public async Task An_empty_database_gets_its_tables_and_the_server_keeps_its_id()
    {
        await using var database = await TestDatabase.CreateAsync();
        string? first, second;
        await using (var server = await TestServer.StartAsync(database))
        {
            first = (string?)(await server.CallAsync(HttpMethod.Get, "/v1/info")).Json!["serverId"];
            Assert.DoesNotMatch("(?m)^(Warning|Error|Critical): ", server.Log.Text); // nothing to worry a host at the first start
        }
        await using (var server = await TestServer.StartAsync(database)) second = (string?)(await server.CallAsync(HttpMethod.Get, "/v1/info")).Json!["serverId"];
        Assert.True(Guid.TryParse(first, out var id) && id != Guid.Empty);
        Assert.Equal(first, second);
    }

    [PostgresFact]
    public async Task Servers_that_start_together_change_the_database_once()
    {
        await using var database = await TestDatabase.CreateAsync();
        var servers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => TestServer.StartAsync(database)));
        try
        {
            Assert.Equal(1, servers.Count(s => s.Log.Text.Contains("Changing the database")));
            Assert.Single(servers.Select(s => s.App.Services.GetService(typeof(ServerIdentity))).Cast<ServerIdentity>().Select(i => i.Id).Distinct());
        }
        finally
        {
            foreach (var server in servers) await server.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task A_server_older_than_its_database_does_not_start()
    {
        await using var database = await TestDatabase.CreateAsync();
        await (await TestServer.StartAsync(database)).DisposeAsync();
        await database.SqlAsync("insert into \"__EFMigrationsHistory\" values ('99990101000000_FromTheFuture', '99')");
        var e = await Assert.ThrowsAsync<StartupException>(() => TestServer.StartAsync(database));
        Assert.Contains("FromTheFuture", e.Message);
    }

    [PostgresFact]
    public async Task Without_automatic_changes_the_server_waits_for_the_host()
    {
        await using var database = await TestDatabase.CreateAsync();
        var e = await Assert.ThrowsAsync<StartupException>(() => TestServer.StartAsync(database, ("Cairn:AutoMigrate", "false")));
        Assert.Contains(CairnServer.MigrateOnly, e.Message);
        await (await TestServer.StartAsync(database)).DisposeAsync();
        await (await TestServer.StartAsync(database, ("Cairn:AutoMigrate", "false"))).DisposeAsync();
    }

    [PostgresFact]
    public async Task The_health_address_knows_whether_the_database_works()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        Assert.Equal(200, (await server.CallAsync(HttpMethod.Get, "/healthz")).Status);
    }

    [PostgresFact]
    public async Task The_database_itself_refuses_what_must_not_be()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var user in new[] { one, two }) await database.SqlAsync("insert into users (user_id, issuer, subject, display_name, is_admin, blocked, change_counter) values ($1, 'i', $2, 'n', false, false, 0)", user, user.ToString());
        await database.SqlAsync("insert into computers values ($1, 'pc', 'Desk')", one);

        const string token = "insert into tokens (token_id, user_id, token_hash, client_name, computer_id, profile_key, rights, expires_at) values ($1, $2, $3, 'cairn-sync', 'pc', $4, '{1}', now())";
        await database.SqlAsync(token, Guid.NewGuid(), one, new byte[32], "profile1");
        await Refused(token, Guid.NewGuid(), one, Enumerable.Repeat((byte)1, 32).ToArray(), "profile1"); // the same profile twice
        await Refused(token, Guid.NewGuid(), two, Enumerable.Repeat((byte)2, 32).ToArray(), "profile1"); // somebody else's computer
        await Refused("insert into files (sha256, size_bytes) values ($1, 1)", new byte[31]);
        await Refused("insert into server_state (only_row, server_id) values (false, $1)", Guid.NewGuid());
        await Refused("insert into users (user_id, issuer, subject, display_name, is_admin, blocked, change_counter) values ($1, 'i', $2, 'n', false, false, 0)", Guid.NewGuid(), one.ToString());

        async Task Refused(string sql, params object[] values) => await Assert.ThrowsAsync<PostgresException>(() => database.SqlAsync(sql, values));
    }
}
