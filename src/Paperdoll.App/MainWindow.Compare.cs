using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Paperdoll.Core.Forks;

namespace Paperdoll.App;

/// <summary>
/// File &gt; Compare... and Fork &gt; Preview on another fork...: what differs between the open
/// character and its saved file, another file, or itself on another downloaded fork.
/// </summary>
public partial class MainWindow
{
    private async void OnCompare(object? sender, RoutedEventArgs e) => await ShowCompareAsync(CompareMode.SavedFile);

    private async void OnPreviewOnFork(object? sender, RoutedEventArgs e) => await ShowCompareAsync(CompareMode.Fork);

    private async Task ShowCompareAsync(CompareMode mode)
    {
        if (_loading || _session?.Look == null || _session.File == null)
            return;
        // What is being typed is part of the character before it is compared.
        CommitTyping();
        // A species tried in the picker is only previewed; the comparison is of the character itself.
        if (_picking)
            EndSpeciesPicker();
        try
        {
            var choice = await MakeCompareWindow(mode).ShowDialog<ForkInfo?>(this);
            await SwitchAfterCompareAsync(choice);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not compare: {ex.Message}");
        }
    }

    /// <summary>The Compare window for the open character, on a mode.</summary>
    internal CompareWindow MakeCompareWindow(CompareMode mode)
    {
        var session = _session!;
        return new CompareWindow(session, mode, SavedPath(), async ct =>
            CompareWindow.Choosable(await session.ForkStatusesAsync(ct), session.Fork, _settings.ShowAdultForks));
    }

    // The file the character was last saved to or opened from, if it is on this computer.
    private string? SavedPath()
    {
        var path = _currentFile?.TryGetLocalPath() ?? _settings.WorkingFile;
        return path != null && File.Exists(path) ? path : null;
    }

    /// <summary>Loads the fork the Compare window closed with, as choosing it in the fork list would. True if it loaded.</summary>
    internal Task<bool> SwitchAfterCompareAsync(ForkInfo? choice) =>
        choice == null || choice.Id == _session?.Fork?.Id ? Task.FromResult(false) : LoadForkAsync(choice, update: false);
}
