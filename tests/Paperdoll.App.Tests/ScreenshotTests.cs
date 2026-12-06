using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Profiles;

namespace Paperdoll.App.Tests;

/// <summary>Starts the real window without a screen, for pictures of the interface.</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    // One for all tests: Avalonia can be started only once in a process. Never disposed:
    // disposing it never returns once a window has run (seen with Avalonia 12.1).
    private static readonly Lazy<HeadlessUnitTestSession> Shared = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    public static HeadlessUnitTestSession Session => Shared.Value;
}

public class ScreenshotTests
{
    /// <summary>Made-up Vulpkanin bartender used consistently across GitHub and README screenshots.</summary>
    public static string DefaultCharacterPath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "cynthia-leichter.yml");

    [Fact]
    public void Default_screenshot_character_is_valid()
    {
        Assert.True(File.Exists(DefaultCharacterPath));
        var file = CharacterFile.Parse(File.ReadAllText(DefaultCharacterPath));
        Assert.Equal("Cynthia Leichter", file.Name);
        Assert.Equal("Vulpkanin", file.Species);
        Assert.Equal("Bartender", file.HighPriorityJob);
    }

    /// <summary>
    /// Loads Delta-V (or the fork PAPERDOLL_SCREENSHOT_FORK names), opens the main window on the
    /// default made-up screenshot character (or PAPERDOLL_SCREENSHOT_FILE) and saves a picture.
    /// Set PAPERDOLL_SCREENSHOT_OUT to a folder and PAPERDOLL_STORE to reuse a download. Needs
    /// the network the first time.
    /// </summary>
    [Fact]
    public async Task Main_window_screenshot()
    {
        var output = Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_OUT");
        Assert.SkipWhen(output == null, "Set PAPERDOLL_SCREENSHOT_OUT to a folder to take screenshots.");
        var ct = TestContext.Current.CancellationToken;

        await using var editor = await EditorSession.OpenAsync(Environment.GetEnvironmentVariable("PAPERDOLL_STORE"), ct);
        var fork = KnownForks.Find(Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_FORK") ?? "deltav")
            ?? throw new InvalidOperationException("PAPERDOLL_SCREENSHOT_FORK names no known fork.");
        await editor.LoadForkAsync(fork, update: false, ct: ct);
        var characterPath = Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_FILE") ?? DefaultCharacterPath;
        editor.Open(await File.ReadAllTextAsync(characterPath, ct));
        if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_SPECIES") is { } species)
            editor.ChangeSpecies(species);
        // PAPERDOLL_SCREENSHOT_JOB dresses the preview for a job.
        if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_JOB") is { } job)
            editor.PreviewJob = job;
        // PAPERDOLL_SCREENSHOT_WARDROBE=1 tries a hat, a scarf and a coat on and opens the Wardrobe;
        // =worn tries them on and leaves the Wardrobe closed, the outfit on.
        var wardrobe = Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WARDROBE");
        if (wardrobe is "1" or "worn")
        {
            editor.DressUpShown = true;
            foreach (var (slot, word) in new[] { ("head", "hat"), ("neck", "scarf"), ("outerClothing", "coat") })
            {
                if (!editor.WardrobeSlots().Contains(slot))
                    continue;
                var items = editor.Wearables(slot);
                var item = items.FirstOrDefault(i => i.Name.Contains(word, StringComparison.OrdinalIgnoreCase) && editor.Draws(i.Id, slot));
                if (item.Id != null)
                    await editor.WearAsync(slot, item.Id, editor.DressUpCleared, ct);
            }
        }

        // Not disposed: disposing the headless session never returns once the window has run
        // (seen with Avalonia 12.1), and its thread ends with the test process anyway.
        var session = HeadlessApp.Session;
        await session.Dispatch(() =>
        {
            // PAPERDOLL_SCREENSHOT_SIZE sets the window's size ("900x600").
            var size = (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_SIZE") ?? "1100x720").Split('x');
            var window = new MainWindow(editor) { Width = int.Parse(size[0]), Height = int.Parse(size[1]) };
            // PAPERDOLL_SCREENSHOT_TECH=1 turns on View > Technical details.
            window.ShowTechnicalDetails = Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_TECH") == "1";
            window.Show();
            Dispatcher.UIThread.RunJobs();
            if (wardrobe == "1")
                window.ShowWardrobe(true);
            // WSLOT opens a Wardrobe slot by the start of its row ("All slots", "Head"); WSEARCH types a search;
            // WVIEW=list shows the table; WPROPS=1 ticks Show props & novelty; WCAT picks a category;
            // WSET=<name> saves the outfit worn as a set; WPRESETS=1 opens the Presets menu.
            if (wardrobe == "1")
            {
                Avalonia.Controls.Button View(string name) => Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.Button>(window, name)!;
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WVIEW") == "list")
                    View("WardrobeListButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WSLOT") is { } slotRow)
                {
                    var explorer = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.TreeView>(window, "Explorer")!;
                    explorer.SelectedItem = explorer.Items.OfType<Avalonia.Controls.TreeViewItem>()
                        .First(i => string.Join(" ", ((Avalonia.Controls.Panel)i.Header!).Children.OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text)).StartsWith(slotRow, StringComparison.Ordinal));
                    Dispatcher.UIThread.RunJobs();
                }
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WPROPS") == "1")
                    Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.CheckBox>(window, "WardrobePropsBox")!.IsChecked = true;
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WCAT") is { } cat)
                    Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.ComboBox>(window, "WardrobeCategory")!.SelectedItem = cat;
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WSEARCH") is { } search)
                    Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.TextBox>(window, "WardrobeFilter")!.Text = search;
                // Lets the pictures of the tiles in view come.
                for (var i = 0; i < 80; i++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(50);
                }
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WSET") is { } setName)
                    typeof(MainWindow).GetMethod("SaveWardrobeSet", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [setName]);
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_WPRESETS") == "1")
                {
                    window.WardrobePresets.Flyout!.ShowAt(window.WardrobePresets);
                    for (var i = 0; i < 10; i++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Thread.Sleep(20);
                    }
                }
            }
            // PAPERDOLL_SCREENSHOT_PART selects a part ("Head/Hair/0"); PAPERDOLL_SCREENSHOT_TAB opens a tab by name ("Markings").
            var part = Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_PART");
            var tab = Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_TAB");
            if (part != null || tab != null)
                window.ShowPart(part ?? "", tab);
            Dispatcher.UIThread.RunJobs();
            // PAPERDOLL_SCREENSHOT_PICKER=1 opens the species picker.
            if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_PICKER") == "1")
                window.ShowSpeciesPicker();
            // PAPERDOLL_SCREENSHOT_TRY=<species id> clicks that species' tile in the picker.
            if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_TRY") is { } tried)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                var tiles = Avalonia.Controls.ControlExtensions.FindControl<Paperdoll.App.Controls.TileGrid>(window, "SpeciesTiles")!;
                tiles.TileFor(tried)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            // PAPERDOLL_SCREENSHOT_ZOOM sets the preview's zoom ("3x").
            if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_ZOOM") is { } zoom)
                Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.ComboBox>(window, "ZoomBox")!.SelectedItem = zoom;
            // PAPERDOLL_SCREENSHOT_FLOOR=room stands the character in the demo room.
            if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_FLOOR") == "room")
            {
                Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.ComboBox>(window, "FloorBox")!.SelectedIndex = DemoRoomTests.RoomItem;
                var shown = typeof(MainWindow).GetField("_roomShown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                DemoRoomTests.WaitFor(() => shown.GetValue(window) != null);
                // PAPERDOLL_SCREENSHOT_LIGHT=0 draws the room evenly lit.
                if (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_LIGHT") == "0")
                {
                    Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.CheckBox>(window, "LightingBox")!.IsChecked = false;
                    Dispatcher.UIThread.RunJobs();
                    DemoRoomTests.WaitFor(() => shown.GetValue(window) != null);
                }
            }
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();

            Directory.CreateDirectory(output!);
            var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
            frame.Save(Path.Combine(output!, (Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_NAME") ?? "main-window") + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            window.Close();
        }, ct);
    }
}
