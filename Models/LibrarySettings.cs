using System;

namespace Book_Shelf.Models;

/// <summary>Stores persisted application preferences and the selected library folder.</summary>
public sealed class LibrarySettings
{
    public string? LibraryFolderPath { get; set; }

    public string? LanguageCode { get; set; }

    public bool AutomaticBackupsEnabled { get; set; }

    public DatabaseBackupFrequency AutomaticBackupFrequency { get; set; } = DatabaseBackupFrequency.Daily;

    public DateTime? LastAutomaticBackupUtc { get; set; }

    public string? LastAutomaticBackupHash { get; set; }
}

public enum DatabaseBackupFrequency
{
    Daily,
    Weekly,
    Monthly
}