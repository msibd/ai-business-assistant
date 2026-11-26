using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(MSI.AI.BusinessAssistant.IntegrationTests.PostgresFixture))]

namespace MSI.AI.BusinessAssistant.IntegrationTests;

/// <summary>
/// One PostgreSQL + pgvector container for the whole test run (same image as production).
/// Each test class creates its own database, so tests never share data.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string Image = "pgvector/pgvector:0.8.7-pg18-trixie";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>Creates an empty database and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync(CancellationToken cancellationToken)
    {
        var name = "test_" + Guid.NewGuid().ToString("N");

        await using (var connection = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        // Test classes run in parallel on a small machine (4 cores shared with Docker): connection opens can take
        // longer than Npgsql's 15 s default under load. Allow more time in tests only; production keeps its defaults.
        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = name,
            Timeout = 60,
            CommandTimeout = 60,
        }.ConnectionString;
    }
}
