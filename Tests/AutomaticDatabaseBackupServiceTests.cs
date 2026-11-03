using System;
using System.IO;
using System.Threading.Tasks;
using Book_Shelf.Data;
using Book_Shelf.Models;
using Book_Shelf.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Book_Shelf.Tests;

/// <summary>Verifies automatic backup scheduling and change detection.</summary>
public sealed class AutomaticDatabaseBackupServiceTests : IDisposable
{
    private readonly string testRoot = Path.Combine(Path.GetTempPath(), "BookShelfBackupTests", Guid.NewGuid().ToString("N"));
    private readonly string libraryFolder;
    private readonly string databasePath;
    private readonly LibrarySettingsStore settingsStore;
    private DateTime nowUtc = new(2026, 10, 31, 12, 0, 0, DateTimeKind.Utc);

    public AutomaticDatabaseBackupServiceTests()
    {
        libraryFolder = Path.Combine(testRoot, "Library");
        databasePath = Path.Combine(testRoot, "books.db");
        Directory.CreateDirectory(libraryFolder);
        settingsStore = new LibrarySettingsStore(Path.Combine(testRoot, "settings.json"));
    }

    [Fact]
    public async Task BackupIfDueAsync_CreatesFirstBackupInLibraryBackupFolder()
    {
        await CreateDatabaseAsync();
        await settingsStore.SaveAsync(new LibrarySettings
        {
            AutomaticBackupsEnabled = true,
            AutomaticBackupFrequency = DatabaseBackupFrequency.Daily
        });

        var created = await CreateService().BackupIfDueAsync(libraryFolder);

        var backupDirectory = Path.Combine(libraryFolder, AutomaticDatabaseBackupService.BackupFolderName);
        var backup = Assert.Single(Directory.GetFiles(backupDirectory, "*.db"));
        var savedSettings = await settingsStore.LoadAsync();
        Assert.True(created);
        Assert.StartsWith("books_backup_", Path.GetFileName(backup));
        Assert.NotNull(savedSettings.LastAutomaticBackupUtc);
        Assert.NotNull(savedSettings.LastAutomaticBackupHash);
    }

    [Fact]
    public async Task BackupIfDueAsync_DoesNotRetainUnchangedSnapshot()
    {
        await CreateDatabaseAsync();
        await settingsStore.SaveAsync(new LibrarySettings { AutomaticBackupsEnabled = true });
        var service = CreateService();

        Assert.True(await service.BackupIfDueAsync(libraryFolder));
        var firstBackupUtc = (await settingsStore.LoadAsync()).LastAutomaticBackupUtc;
        nowUtc = nowUtc.AddDays(1);

        Assert.False(await service.BackupIfDueAsync(libraryFolder));

        var backupDirectory = Path.Combine(libraryFolder, AutomaticDatabaseBackupService.BackupFolderName);
        Assert.Single(Directory.GetFiles(backupDirectory, "*.db"));
        Assert.Empty(Directory.GetFiles(backupDirectory, "*.tmp"));
        Assert.Equal(firstBackupUtc, (await settingsStore.LoadAsync()).LastAutomaticBackupUtc);
    }

    [Fact]
    public async Task BackupIfDueAsync_RetainsChangedSnapshot()
    {
        await CreateDatabaseAsync();
        await settingsStore.SaveAsync(new LibrarySettings { AutomaticBackupsEnabled = true });
        var service = CreateService();
        await service.BackupIfDueAsync(libraryFolder);
        nowUtc = nowUtc.AddDays(1);

        await using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Books SET Title = 'Changed title' WHERE Id = 1;";
            await command.ExecuteNonQueryAsync();
        }

        Assert.True(await service.BackupIfDueAsync(libraryFolder));

        var backupDirectory = Path.Combine(libraryFolder, AutomaticDatabaseBackupService.BackupFolderName);
        Assert.Equal(2, Directory.GetFiles(backupDirectory, "*.db").Length);
    }

    [Theory]
    [InlineData(DatabaseBackupFrequency.Daily, 1)]
    [InlineData(DatabaseBackupFrequency.Weekly, 7)]
    [InlineData(DatabaseBackupFrequency.Monthly, 31)]
    public async Task BackupIfDueAsync_RunsWhenConfiguredFrequencyHasElapsed(
        DatabaseBackupFrequency frequency,
        int elapsedDays)
    {
        await CreateDatabaseAsync();
        await settingsStore.SaveAsync(new LibrarySettings
        {
            AutomaticBackupsEnabled = true,
            AutomaticBackupFrequency = frequency,
            LastAutomaticBackupUtc = nowUtc.AddDays(-elapsedDays)
        });

        Assert.True(await CreateService().BackupIfDueAsync(libraryFolder));
    }

    [Fact]
    public async Task BackupIfDueAsync_MonthlyFrequencyUsesCalendarMonthBoundary()
    {
        await CreateDatabaseAsync();
        nowUtc = new DateTime(2026, 3, 29, 12, 0, 0, DateTimeKind.Utc);
        await settingsStore.SaveAsync(new LibrarySettings
        {
            AutomaticBackupsEnabled = true,
            AutomaticBackupFrequency = DatabaseBackupFrequency.Monthly,
            LastAutomaticBackupUtc = new DateTime(2026, 2, 28, 12, 0, 0, DateTimeKind.Utc)
        });

        Assert.True(await CreateService().BackupIfDueAsync(libraryFolder));
    }

    [Fact]
    public async Task BackupIfDueAsync_DoesNothingBeforeFrequencyHasElapsed()
    {
        await CreateDatabaseAsync();
        await settingsStore.SaveAsync(new LibrarySettings
        {
            AutomaticBackupsEnabled = true,
            AutomaticBackupFrequency = DatabaseBackupFrequency.Daily,
            LastAutomaticBackupUtc = nowUtc.AddHours(-12)
        });

        Assert.False(await CreateService().BackupIfDueAsync(libraryFolder));
        Assert.False(Directory.Exists(Path.Combine(libraryFolder, AutomaticDatabaseBackupService.BackupFolderName)));
    }

    [Fact]
    public async Task BackupIfDueAsync_DoesNotDuplicateUnchangedDatabaseWhenLibraryFolderChanges()
    {
        await CreateDatabaseAsync();
        await settingsStore.SaveAsync(new LibrarySettings { AutomaticBackupsEnabled = true });
        var service = CreateService();
        Assert.True(await service.BackupIfDueAsync(libraryFolder));

        var secondLibraryFolder = Path.Combine(testRoot, "SecondLibrary");
        Directory.CreateDirectory(secondLibraryFolder);
        nowUtc = nowUtc.AddDays(1);

        Assert.False(await service.BackupIfDueAsync(secondLibraryFolder));
        Assert.Empty(Directory.GetFiles(
            Path.Combine(secondLibraryFolder, AutomaticDatabaseBackupService.BackupFolderName), "*.db"));
    }

    [Fact]
    public async Task BackupIfDueAsync_DoesNotAdvanceCheckWhenDatabaseIsMissing()
    {
        var lastBackup = nowUtc.AddDays(-2);
        await settingsStore.SaveAsync(new LibrarySettings
        {
            AutomaticBackupsEnabled = true,
            LastAutomaticBackupUtc = lastBackup
        });

        await Assert.ThrowsAsync<FileNotFoundException>(() => CreateService().BackupIfDueAsync(libraryFolder));

        Assert.Equal(lastBackup, (await settingsStore.LoadAsync()).LastAutomaticBackupUtc);
    }

    [Fact]
    public async Task BackupIfDueAsync_DoesNothingWhenDisabled()
    {
        await CreateDatabaseAsync();
        await settingsStore.SaveAsync(new LibrarySettings());

        Assert.False(await CreateService().BackupIfDueAsync(libraryFolder));
        Assert.False(Directory.Exists(Path.Combine(libraryFolder, AutomaticDatabaseBackupService.BackupFolderName)));
    }

    public void Dispose()
    {
        if (Directory.Exists(testRoot))
        {
            Directory.Delete(testRoot, recursive: true);
        }
    }

    private AutomaticDatabaseBackupService CreateService()
        => new(settingsStore, databasePath, () => nowUtc);

    private async Task CreateDatabaseAsync()
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Books (Id INTEGER PRIMARY KEY, Title TEXT NOT NULL); INSERT INTO Books (Title) VALUES ('Initial title');";
        await command.ExecuteNonQueryAsync();
    }
}