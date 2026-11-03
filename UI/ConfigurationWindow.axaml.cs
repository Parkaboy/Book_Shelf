using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia;
using Avalonia.Styling;
using System;
using Book_Shelf.Data;
using Book_Shelf.Models;
using Book_Shelf.Services;

namespace Book_Shelf.UI;

/// <summary>Lets users select the application's theme and display language.</summary>
public partial class ConfigurationWindow : Window {
    private readonly LibrarySettingsStore settingsStore = new();
    private LibrarySettings? settings;
    private bool isLoadingSettings;

    /// <summary>Initializes the configuration window and loads saved preferences when opened.</summary>
    public ConfigurationWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
    }

    /// <summary>Loads saved preferences and selects the configured language in the window.</summary>
    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        settings = await settingsStore.LoadAsync();
        isLoadingSettings = true;
        SetLanguageSelection(settings.LanguageCode);
        AutomaticBackupsCheckBox.IsChecked = settings.AutomaticBackupsEnabled;
        SetBackupFrequencySelection(settings.AutomaticBackupFrequency);
        BackupFrequencyComboBox.IsEnabled = settings.AutomaticBackupsEnabled;
        isLoadingSettings = false;
    }

    /// <summary>Applies the theme variant selected by the user.</summary>
    private void Theme_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender == LightThemeRadioButton)
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        }
        else if (sender == DarkThemeRadioButton)
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        }
        else if (sender == SystemThemeRadioButton)
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    /// <summary>Saves the selected language and recreates the main window with updated strings.</summary>
    private async void Language_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (isLoadingSettings || LanguageComboBox.SelectedItem is not ComboBoxItem selectedItem)
        {
            return;
        }

        var languageCode = selectedItem.Tag as string;
        languageCode = string.IsNullOrWhiteSpace(languageCode) ? null : languageCode;

        LanguageService.Apply(languageCode);
        settings ??= await settingsStore.LoadAsync();
        settings.LanguageCode = languageCode;
        await settingsStore.SaveAsync(settings);
        ReloadMainWindow();
    }

    private async void AutomaticBackups_OnClick(object? sender, RoutedEventArgs e)
    {
        if (isLoadingSettings || settings is null)
        {
            return;
        }

        settings.AutomaticBackupsEnabled = AutomaticBackupsCheckBox.IsChecked == true;
        BackupFrequencyComboBox.IsEnabled = settings.AutomaticBackupsEnabled;
        await settingsStore.SaveAsync(settings);
    }

    private async void BackupFrequency_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (isLoadingSettings || settings is null ||
            BackupFrequencyComboBox.SelectedItem is not ComboBoxItem { Tag: string frequency } ||
            !Enum.TryParse(frequency, out DatabaseBackupFrequency parsedFrequency))
        {
            return;
        }

        settings.AutomaticBackupFrequency = parsedFrequency;
        await settingsStore.SaveAsync(settings);
    }

    /// <summary>Selects the language option matching the saved language code.</summary>
    private void SetLanguageSelection(string? languageCode)
    {
        LanguageComboBox.SelectedIndex = languageCode switch
        {
            "en" => 1,
            "es" => 2,
            "de" => 3,
            "pt-BR" => 4,
            "it" => 5,
            _ => 0
        };
    }

    private void SetBackupFrequencySelection(DatabaseBackupFrequency frequency)
    {
        BackupFrequencyComboBox.SelectedIndex = frequency switch
        {
            DatabaseBackupFrequency.Weekly => 1,
            DatabaseBackupFrequency.Monthly => 2,
            _ => 0
        };
    }

    /// <summary>Replaces the main window so all static localized labels are refreshed.</summary>
    private void ReloadMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
            desktop.MainWindow is not MainWindow currentMainWindow)
        {
            return;
        }

        var replacementWindow = new MainWindow();
        desktop.MainWindow = replacementWindow;
        replacementWindow.Show();
        Close();
        currentMainWindow.Close();
    }

}