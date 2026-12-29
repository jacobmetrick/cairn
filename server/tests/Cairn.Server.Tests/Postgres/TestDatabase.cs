using Cairn.Server.Data;
using Npgsql;

namespace Cairn.Server.Tests.Postgres;

/// <summary>A test that needs a real Postgres. Its class also carries <c>[Trait("Needs", "Postgres")]</c>, so that the T0 leaves it out.</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (TestDatabase.Server == null) Skip = $"Set {TestDatabase.Variable} to a connection string to run this.";
    }
}

/// <summary>A database of its own for one test: a schema that is dropped afterwards.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    public const string Variable = "CAIRN_TEST_POSTGRES";
    public static string? Server { get; } = Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } s ? s : null;

    private readonly string _schema = "t_" + Guid.NewGuid().ToString("N");
    public string Connection { get; }

    private TestDatabase() => Connection = CairnDb.Plain(new NpgsqlConnectionStringBuilder(Server!) { SearchPath = _schema }.ConnectionString); // the same text as the server's, so that its connections are closed too

    public static async Task<TestDatabase> CreateAsync()
    {
        var database = new TestDatabase();
        await database.SqlAsync($"create schema {database._schema}");
        return database;
    }

    public async Task<object?> SqlAsync(string sql, params object[] values)
    {
        await using var connection = new NpgsqlConnection(Connection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (object value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return await command.ExecuteScalarAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await SqlAsync($"drop schema {_schema} cascade");
        await using var connection = new NpgsqlConnection(Connection);
        NpgsqlConnection.ClearPool(connection);
    }
}
