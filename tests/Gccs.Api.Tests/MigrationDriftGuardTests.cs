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
    private static async Task<DbContextOptions<GccsDbContext>> CreateDatabaseAsync() =>
        new DbContextOptionsBuilder<GccsDbContext>()
            .UseGccsPostgres(await PostgresTestDatabase.CreateIsolatedAsync()).Options;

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
    public async Task Recovery_journal_blocks_changes_even_for_empty_statements()
    {
        await using var db = new GccsDbContext(await CreateDatabaseAsync());
        await MigrationDriftGuard.MigrateAsync(db);
        await MigrationDriftGuard.MigrateAsync(db);
        var change = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE gccs.identity_link_events SET step = step WHERE false"));
        Assert.Contains("Identity link history is immutable", change.MessageText);
        var removal = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("DELETE FROM gccs.identity_link_events WHERE false"));
        Assert.Contains("Identity link history is immutable", removal.MessageText);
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
