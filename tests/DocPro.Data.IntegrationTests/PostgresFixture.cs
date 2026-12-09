using System.Collections.Concurrent;
using System.Globalization;
using DocPro.Data.IntegrationTests;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Respawn;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// One PostgreSQL 17 container for the entire test run. Each test class gets its own database on
/// the container so classes run in parallel without interfering, migrated once with real EF Core
/// migrations and reset between tests via Respawn.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private readonly ConcurrentDictionary<string, Lazy<Task<TestDatabase>>> _databases = new(StringComparer.Ordinal);

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>The named database, emptied. Created and migrated on first use.</summary>
    public async Task<TestDatabase> GetEmptyDatabaseAsync(string name)
    {
        var dbName = NormalizeDatabaseName(name);
        var database = await _databases.GetOrAdd(dbName, n => new Lazy<Task<TestDatabase>>(() => CreateAsync(n))).Value;
        await database.ResetAsync();
        return database;
    }

    private async Task<TestDatabase> CreateAsync(string databaseName)
    {
        await using (var adminConnection = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await adminConnection.OpenAsync();
            await using var createCmd = adminConnection.CreateCommand();
#pragma warning disable CA2100 // Safe normalized alphanumeric database name for test isolation
            createCmd.CommandText = string.Create(CultureInfo.InvariantCulture, $"CREATE DATABASE \"{databaseName}\"");
#pragma warning restore CA2100
            await createCmd.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = databaseName,
        }.ConnectionString;

        await using (var db = TestDatabase.CreateContext(connectionString))
        {
            await db.Database.MigrateAsync();
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["public"],
            TablesToIgnore = ["__EFMigrationsHistory"],
        });

        return new TestDatabase(connectionString, respawner);
    }

    private static string NormalizeDatabaseName(string raw) =>
        new string([.. raw.Where(char.IsLetterOrDigit)]).ToLowerInvariant();
}
