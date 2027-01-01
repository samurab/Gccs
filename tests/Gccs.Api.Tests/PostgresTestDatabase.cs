using Gccs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Gccs.Api.Tests;

internal static class PostgresTestDatabase
{
    internal static async Task<string> CreateIsolatedAsync()
    {
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("GCCS_TEST_POSTGRES_CONNECTION"));
        Assert.True(settings.Host is "127.0.0.1" or "localhost" || settings.Host?.StartsWith('/') == true);
        var database = "migration_guard_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(settings.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin);
            await create.ExecuteNonQueryAsync();
        }
        settings.Database = database;
        return settings.ConnectionString;
    }

    internal static void Migrate(GccsDbContext db) => MigrateAsync(db).GetAwaiter().GetResult();

    internal static async Task MigrateAsync(GccsDbContext db)
    {
        // All test hosts/processes sharing this database serialize bootstrap before EF reads history.
        // This is a session lock, not an outer transaction around transactional EF migrations.
        await db.Database.OpenConnectionAsync().ConfigureAwait(false);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_lock(719122020260907)").ConfigureAwait(false);
            try { await db.Database.MigrateAsync().ConfigureAwait(false); }
            finally { await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock(719122020260907)").ConfigureAwait(false); }
        }
        finally { await db.Database.CloseConnectionAsync().ConfigureAwait(false); }
    }
}
