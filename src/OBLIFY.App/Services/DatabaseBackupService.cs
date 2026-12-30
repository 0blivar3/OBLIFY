using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OBLIFY.Infrastructure.Database;

namespace OBLIFY.App.Services;

/// <summary>Creates consistent, integrity-checked SQLite backups without copying a live database file.</summary>
public sealed class DatabaseBackupService(
    IDbContextFactory<OblifyDbContext> dbContextFactory,
    ILogger<DatabaseBackupService> logger)
{
    public async Task<string> CreateBackupAsync(
        string? backupDirectory = null,
        CancellationToken cancellationToken = default)
    {
        backupDirectory ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "OBLIFY", "Backups");
        Directory.CreateDirectory(backupDirectory);

        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
        var destinationPath = Path.Combine(backupDirectory, $"oblify-{timestamp}.db");
        var temporaryPath = destinationPath + ".tmp";

        try
        {
            await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            await db.Database.OpenConnectionAsync(cancellationToken);
            var source = db.Database.GetDbConnection() as SqliteConnection
                ?? throw new InvalidOperationException("OBLIFY requires a SQLite database connection.");

            await using (var destination = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = temporaryPath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false
                }.ToString()))
            {
                await destination.OpenAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                source.BackupDatabase(destination);
                await using var integrity = destination.CreateCommand();
                integrity.CommandText = "PRAGMA integrity_check;";
                var result = Convert.ToString(await integrity.ExecuteScalarAsync(cancellationToken));
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"SQLite backup integrity check failed: {result}");
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destinationPath);
            logger.LogInformation("Created and verified OBLIFY database backup at {BackupPath}", destinationPath);
            return destinationPath;
        }
        catch
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            throw;
        }
    }
}
