using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Paperdoll.App;

/// <summary>Where the game's files are to come from, as chosen in <see cref="SourceWindow"/>.</summary>
public enum SourceChoice
{
    Download,
    Folder,
    Launcher,

    /// <summary>Match the server the player plays on: the fork it runs, at its version.</summary>
    Server,
}

/// <summary>Asks, when no fork has a source yet, where the game's files are to come from. Closing it cancels.</summary>
public partial class SourceWindow : Window
{
    public SourceWindow() => InitializeComponent();

    /// <param name="noLauncher">Why the SS14 launcher cannot be chosen, or null when it can.</param>
    /// <param name="launcherReady">Whether the launcher was found, which is then recommended; what it holds is not looked at yet.</param>
    public SourceWindow(string? noLauncher, bool launcherReady = false) : this()
    {
        LauncherChoice.IsEnabled = noLauncher == null;
        if (noLauncher != null)
            LauncherHint.Text = noLauncher;
        LauncherReady.IsVisible = launcherReady && noLauncher == null;
        // The line recommends the launcher, so it is the answer unless another is chosen.
        if (LauncherReady.IsVisible)
            LauncherChoice.IsChecked = true;
    }

    private void OnContinue(object? sender, RoutedEventArgs e) =>
        Close(ServerChoice.IsChecked == true ? SourceChoice.Server
            : FolderChoice.IsChecked == true ? SourceChoice.Folder
            : LauncherChoice.IsChecked == true && LauncherChoice.IsEnabled ? SourceChoice.Launcher
            : SourceChoice.Download);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
