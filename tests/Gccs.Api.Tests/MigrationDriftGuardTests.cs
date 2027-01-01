using Gccs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Gccs.Api.Tests;

[Trait("Category", "PostgresIntegration")]
public sealed class MigrationDriftGuardTests
{
    private static async Task<DbContextOptions<GccsDbContext>> CreateDatabaseAsync()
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
        return new DbContextOptionsBuilder<GccsDbContext>().UseGccsPostgres(settings.ConnectionString).Options;
    }

    [PostgresFact]
    public async Task Concurrent_startup_on_empty_database_serializes_migration()
    {
        var options = await CreateDatabaseAsync();
        await using var first = new GccsDbContext(options);
        await using var second = new GccsDbContext(options);
        await Task.WhenAll(MigrationDriftGuard.MigrateAsync(first), MigrationDriftGuard.MigrateAsync(second));
        Assert.Empty(await first.Database.GetPendingMigrationsAsync());
    }

    [PostgresFact]
    public async Task Startup_reconciles_the_gap_once()
    {
        await using var db = new GccsDbContext(await CreateDatabaseAsync());
        const string prior = "20260926221414_RecoverSspExportReviewPolicy";
        const string intent = "20261018171852_AddDurableObjectWriteIntents";
        const string lastHistorical = "20261230192000_AddPortalDecisions";
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(prior);
        // Simulate the main lineage, which went directly from the September baseline to December.
        await using (var connection = new NpgsqlConnection(db.Database.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(migrator.GenerateScript(intent, lastHistorical), connection);
            await command.ExecuteNonQueryAsync();
        }
        var expectedPending = db.Database.GetMigrations().Where(id =>
            id == intent || string.CompareOrdinal(id, lastHistorical) > 0);
        Assert.Equal(expectedPending, await db.Database.GetPendingMigrationsAsync());
        await MigrationDriftGuard.MigrateAsync(db);
        await MigrationDriftGuard.MigrateAsync(db);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [PostgresFact]
    public async Task Startup_rejects_unknown_history_before_applying_pending_migrations()
    {
        await using var db = new GccsDbContext(await CreateDatabaseAsync());
        await db.GetService<IMigrator>().MigrateAsync("20260926221414_RecoverSspExportReviewPolicy");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO gccs."__EFMigrationsHistory" VALUES ('20990101000000_Unknown', 'test')
            """);
        var history = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var failure = await Assert.ThrowsAsync<PostgresException>(() => MigrationDriftGuard.MigrateAsync(db));
        Assert.Contains("Migration drift", failure.MessageText);
        Assert.Equal(history, (await db.Database.GetAppliedMigrationsAsync()).ToArray());
    }
}
