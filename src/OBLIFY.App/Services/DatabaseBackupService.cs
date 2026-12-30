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

    /// <summary>
    /// Restores a verified backup into the active database. A fresh safety backup is
    /// created first so a failed restore can be rolled back without losing current data.
    /// </summary>
    public async Task<string> RestoreBackupAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupPath))
            throw new ArgumentException("A backup file path is required.", nameof(backupPath));

        var fullBackupPath = Path.GetFullPath(backupPath);
        if (!File.Exists(fullBackupPath))
            throw new FileNotFoundException("The selected backup file does not exist.", fullBackupPath);

        await ValidateBackupAsync(fullBackupPath, cancellationToken);

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var connectionString = db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Could not resolve the active database connection string.");
        var activeDatabasePath = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (!string.IsNullOrWhiteSpace(activeDatabasePath) && activeDatabasePath != ":memory:" &&
            string.Equals(Path.GetFullPath(activeDatabasePath), fullBackupPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidOperationException("The selected backup is the active database file. Choose a separate backup instead.");

        var safetyDirectory = Path.Combine(Path.GetDirectoryName(fullBackupPath)!, "OBLIFY-Safety");
        var safetyBackupPath = await CreateBackupAsync(safetyDirectory, cancellationToken);
        await db.Database.CloseConnectionAsync();

        try
        {
            await CopyDatabaseAsync(fullBackupPath, connectionString, cancellationToken);
            await ValidateBackupAsyncFromConnectionAsync(connectionString, cancellationToken);
            logger.LogWarning("Restored OBLIFY database from {BackupPath}; safety backup: {SafetyBackupPath}",
                fullBackupPath, safetyBackupPath);
            return safetyBackupPath;
        }
        catch (Exception restoreException)
        {
            try
            {
                await CopyDatabaseAsync(safetyBackupPath, connectionString, CancellationToken.None);
                await ValidateBackupAsyncFromConnectionAsync(connectionString, CancellationToken.None);
            }
            catch (Exception rollbackException)
            {
                logger.LogCritical(rollbackException,
                    "Database restore failed and automatic rollback also failed. Safety backup is at {SafetyBackupPath}.",
                    safetyBackupPath);
                throw new AggregateException(
                    "Restore failed and automatic rollback could not be completed. Keep the safety backup for manual recovery.",
                    restoreException, rollbackException);
            }

            throw new InvalidOperationException(
                $"Restore failed. The previous database was restored from the safety copy at {safetyBackupPath}.",
                restoreException);
        }
    }

    private static async Task ValidateBackupAsync(string path, CancellationToken cancellationToken)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ValidateConnectionAsync(connection, cancellationToken);
    }

    private static async Task ValidateBackupAsyncFromConnectionAsync(
        string connectionString, CancellationToken cancellationToken)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString)
        {
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(cancellationToken);
        await ValidateConnectionAsync(connection, cancellationToken);
    }

    private static async Task ValidateConnectionAsync(
        SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(await integrity.ExecuteScalarAsync(cancellationToken));
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"SQLite integrity check failed: {result}");
        }

        foreach (var table in new[] { "Tracks", "ListeningHistory", "LibraryFolders" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";
            command.Parameters.AddWithValue("$name", table);
            if (await command.ExecuteScalarAsync(cancellationToken) is null)
                throw new InvalidDataException($"The selected file is not a valid OBLIFY database: missing {table} table.");
        }
    }

    private static async Task CopyDatabaseAsync(
        string sourcePath,
        string destinationConnectionString,
        CancellationToken cancellationToken)
    {
        var sourceConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        var destinationBuilder = new SqliteConnectionStringBuilder(destinationConnectionString)
        {
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        };

        await using var source = new SqliteConnection(sourceConnectionString);
        await using var destination = new SqliteConnection(destinationBuilder.ToString());
        await source.OpenAsync(cancellationToken);
        await destination.OpenAsync(cancellationToken);
        await using (var checkpoint = destination.CreateCommand())
        {
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await checkpoint.ExecuteNonQueryAsync(cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        source.BackupDatabase(destination);
    }

}
