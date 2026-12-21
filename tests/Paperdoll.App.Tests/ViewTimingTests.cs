using System.Diagnostics;
using Avalonia.Headless;
using Avalonia.Threading;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;

namespace Paperdoll.App.Tests;

/// <summary>
/// Times how long the busy views take to open on a real fork, drawn and laid out. Set
/// PAPERDOLL_TIMING_OUT to a file to write the times to, and PAPERDOLL_STORE to reuse a download.
/// </summary>
public class ViewTimingTests
{
    [Fact]
    public async Task Time_the_busy_views_opening()
    {
        var output = Environment.GetEnvironmentVariable("PAPERDOLL_TIMING_OUT");
        Assert.SkipWhen(output == null, "Set PAPERDOLL_TIMING_OUT to a file to time the views.");
        var ct = TestContext.Current.CancellationToken;

        await using var editor = await EditorSession.OpenAsync(Environment.GetEnvironmentVariable("PAPERDOLL_STORE"), ct);
        var fork = KnownForks.Find(Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_FORK") ?? "deltav")!;
        await editor.LoadForkAsync(fork, update: false, ct: ct);

        var lines = new List<string>();
        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new MainWindow(editor) { Width = 1240, Height = 800 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();

            void Time(string name, Action open)
            {
                var watch = Stopwatch.StartNew();
                open();
                window.UpdateLayout();
                var shown = watch.ElapsedMilliseconds;
                // Then what is put in a little at a time, such as the pictures on tiles.
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                window.CaptureRenderedFrame();
                lines.Add($"{name}: laid out in {shown} ms, everything drawn in {watch.ElapsedMilliseconds} ms");
            }

            Time("Markings, first open", () => window.ShowTab(EditorTab.Markings));
            Time("Appearance", () => window.ShowTab(EditorTab.Appearance));
            Time("Change species, first open", window.ShowSpeciesPicker);
            Time("Appearance again", () => window.ShowTab(EditorTab.Appearance));
            Time("Markings again", () => window.ShowTab(EditorTab.Markings));
            Time("Change species again", () =>
            {
                window.ShowTab(EditorTab.Appearance);
                window.ShowSpeciesPicker();
            });
            // The Wardrobe's pictures: the first screen's worth, then all slots searched.
            if (editor.Look != null)
            {
                editor.PreviewJob = "Bartender";
                var explorer = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.TreeView>(window, "Explorer")!;
                Time("Wardrobe, first open", () => window.ShowWardrobe(true));
                Time("Wardrobe, All slots searched for winter", () =>
                {
                    explorer.SelectedItem = explorer.Items.OfType<Avalonia.Controls.TreeViewItem>().First();
                    Dispatcher.UIThread.RunJobs();
                    Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.TextBox>(window, "WardrobeFilter")!.Text = "winter";
                });
            }
            window.Close();
        }, ct);
        File.WriteAllLines(output!, lines);
    }
}
