using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Gccs.Infrastructure.Persistence;

public static class MigrationDriftGuard
{
    public static async Task MigrateAsync(GccsDbContext db)
    {
        var database = db.Database;
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync()) await creator.CreateAsync();

        // Share the release bundle's session lock. EF controls its own migration transactions.
        await database.OpenConnectionAsync();
        try
        {
            await database.ExecuteSqlRawAsync("SELECT pg_advisory_lock(183665112, 1)");
            try
            {
                var ids = database.GetMigrations().Order(StringComparer.Ordinal).ToArray();
                if (!ids.Contains("20261018171852_AddDurableObjectWriteIntents") ||
                    !ids.Contains("20261230192000_AddPortalDecisions") ||
                    ids.Any(id => !Regex.IsMatch(id, @"\A[0-9]{14}_[a-zA-Z0-9_]+\z")))
                    throw new InvalidOperationException("Invalid migration inventory.");

                using var reader = new StreamReader(typeof(MigrationDriftGuard).Assembly
                    .GetManifestResourceStream("Gccs.VerifyMigrationDrift.sql")!);
                // Only compiled migration IDs are substituted inside the PostgreSQL DO block.
                var sql = (await reader.ReadToEndAsync()).Replace("/*MIGRATION_IDS*/",
                    string.Join(",", ids.Select(id => $"'{id}'")), StringComparison.Ordinal);
                await VerifyAsync(database, sql, false);
                await database.MigrateAsync();
                using var journal = new StreamReader(typeof(MigrationDriftGuard).Assembly
                    .GetManifestResourceStream("Gccs.IdentityLinkProtections.sql")!);
                await database.ExecuteSqlRawAsync(await journal.ReadToEndAsync());
                await VerifyAsync(database, sql, true);
            }
            finally
            {
                await database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock(183665112, 1)");
            }
        }
        finally
        {
            await database.CloseConnectionAsync();
        }
    }

    private static async Task VerifyAsync(DatabaseFacade database, string sql, bool final)
    {
        await using var transaction = await database.BeginTransactionAsync();
        await database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");
        await database.ExecuteSqlRawAsync(sql.Replace("/*FINAL_CHECK*/", final ? "true" : "false", StringComparison.Ordinal));
        await transaction.CommitAsync();
    }
}
