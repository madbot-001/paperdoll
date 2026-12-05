using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Paperdoll.App;

/// <summary>File > Recent: the last few character files opened or saved.</summary>
public partial class MainWindow
{
    private const int RecentLimit = 8;

    private void SetUpRecent() => BuildRecentMenu();

    /// <summary>Puts a file at the top of the recent list, once, and keeps only the newest few.</summary>
    private void AddRecent(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        var recent = _settings.RecentFiles.Where(p => !SamePath(p, path)).Prepend(path).Take(RecentLimit).ToList();
        _settings = _settings with { RecentFiles = recent };
        SaveSettings();
        BuildRecentMenu();
    }

    // Windows and Mac folders ignore letter case.
    private static bool SamePath(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private void BuildRecentMenu()
    {
        RecentMenu.Items.Clear();
        var recent = _settings.RecentFiles;
        if (recent.Count == 0)
        {
            RecentMenu.Items.Add(new MenuItem { Header = "(none yet)", IsEnabled = false });
            return;
        }
        var names = recent.Select(Path.GetFileName).ToList();
        for (var i = 0; i < recent.Count; i++)
        {
            var path = recent[i];
            // Two files of one name are told apart by the folder they are in.
            var name = names.Count(n => n == names[i]) > 1 && Path.GetDirectoryName(path) is { Length: > 0 } folder
                ? $"{names[i]}  ({Path.GetFileName(folder)})" : names[i];
            var item = new MenuItem { Header = name?.Replace("_", "__") };
            ToolTip.SetTip(item, path);
            item.Click += async (_, _) => await OpenRecentAsync(path);
            RecentMenu.Items.Add(item);
        }
        RecentMenu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "Clear list" };
        clear.Click += OnClearRecent;
        RecentMenu.Items.Add(clear);
    }

    private void OnClearRecent(object? sender, RoutedEventArgs e)
    {
        _settings = _settings with { RecentFiles = [] };
        SaveSettings();
        BuildRecentMenu();
    }

    private async Task OpenRecentAsync(string path)
    {
        if (_loading || _session?.Content == null || !await MayReplaceCharacterAsync("opening another character"))
            return;
        // A file moved or deleted since is dropped from the list rather than left to fail again.
        IStorageFile? file = null;
        try
        {
            if (File.Exists(path))
                file = await StorageProvider.TryGetFileFromPathAsync(path);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
        }
        if (file == null)
        {
            _settings = _settings with { RecentFiles = _settings.RecentFiles.Where(p => !SamePath(p, path)).ToList() };
            SaveSettings();
            BuildRecentMenu();
            SetStatus($"{Path.GetFileName(path)} is no longer there, so it is off the list.");
            return;
        }
        await OpenFileAsync(file);
    }
}
