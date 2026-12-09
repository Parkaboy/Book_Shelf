using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Book_Shelf.Data;
using Book_Shelf.Models;
using Microsoft.Data.Sqlite;

namespace Book_Shelf.Services;

/// <summary>Creates scheduled, change-aware snapshots of the active SQLite database.</summary>
public sealed class AutomaticDatabaseBackupService
{
    public const string BackupFolderName = "db backups";

    private readonly LibrarySettingsStore settingsStore;
    private readonly string databasePath;
    private readonly Func<DateTime> utcNow;

    /// <summary>Creates a backup service using the supplied settings store, database, and clock.</summary>
    public AutomaticDatabaseBackupService(
        LibrarySettingsStore settingsStore,
        string databasePath,
        Func<DateTime>? utcNow = null)
    {
        this.settingsStore = settingsStore;
        this.databasePath = Path.GetFullPath(databasePath);
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>Creates a backup when enabled, due, and different from the last retained snapshot.</summary>
    public async Task<bool> BackupIfDueAsync(
        string libraryFolderPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryFolderPath);

        var fullLibraryFolderPath = Path.GetFullPath(libraryFolderPath);
        if (!Directory.Exists(fullLibraryFolderPath))
        {
            throw new DirectoryNotFoundException($"The library folder does not exist: {fullLibraryFolderPath}");
        }

        var settings = await settingsStore.LoadAsync(cancellationToken);
        var now = utcNow().ToUniversalTime();
        if (!settings.AutomaticBackupsEnabled || !IsDue(settings.LastAutomaticBackupUtc, settings.AutomaticBackupFrequency, now))
        {
            return false;
        }

        if (!File.Exists(databasePath))
        {
            throw new FileNotFoundException("The library database does not exist.", databasePath);
        }

        var backupDirectory = Path.Combine(fullLibraryFolderPath, BackupFolderName);
        Directory.CreateDirectory(backupDirectory);
        var temporaryPath = Path.Combine(backupDirectory, $".backup-{Guid.NewGuid():N}.tmp");

        try
        {
            var sourceConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();
            var destinationConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = temporaryPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            }.ToString();

            await using (var source = new SqliteConnection(sourceConnectionString))
            {
                await source.OpenAsync(cancellationToken);
                await using var destination = new SqliteConnection(destinationConnectionString);
                await destination.OpenAsync(cancellationToken);
                source.BackupDatabase(destination);
            }

            var snapshotHash = await ComputeHashAsync(temporaryPath, cancellationToken);
            if (string.Equals(
                    settings.LastAutomaticBackupHash,
                    snapshotHash,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var backupPath = GetBackupPath(backupDirectory, now);
            File.Move(temporaryPath, backupPath);
            settings.LastAutomaticBackupUtc = now;
            settings.LastAutomaticBackupHash = snapshotHash;
            await settingsStore.SaveAsync(settings, cancellationToken);
            return true;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static bool IsDue(
        DateTime? lastCheckUtc,
        DatabaseBackupFrequency frequency,
        DateTime nowUtc)
    {
        if (lastCheckUtc is null)
        {
            return true;
        }

        var previousCheckUtc = lastCheckUtc.Value.Kind == DateTimeKind.Utc
            ? lastCheckUtc.Value
            : lastCheckUtc.Value.ToUniversalTime();
        var nextCheckUtc = frequency switch
        {
            DatabaseBackupFrequency.Weekly => previousCheckUtc.AddDays(7),
            DatabaseBackupFrequency.Monthly => previousCheckUtc.AddMonths(1),
            _ => previousCheckUtc.AddDays(1)
        };

        return nowUtc >= nextCheckUtc;
    }

    private static string GetBackupPath(string backupDirectory, DateTime nowUtc)
    {
        var fileName = $"books_backup_{nowUtc:yyyyMMdd_HHmmss_fff}.db";
        var path = Path.Combine(backupDirectory, fileName);
        return File.Exists(path)
            ? Path.Combine(backupDirectory, $"books_backup_{nowUtc:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid():N}.db")
            : path;
    }

    private static async Task<string> ComputeHashAsync(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}