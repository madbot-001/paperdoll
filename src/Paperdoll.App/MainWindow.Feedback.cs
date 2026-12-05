using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Paperdoll.App;

/// <summary>Small confirmations beside the thing that was done, besides the status bar.</summary>
public partial class MainWindow
{
    private readonly Dictionary<Button, DispatcherTimer> _flashes = [];

    /// <summary>Shows a word on a button for a moment ("Saved"), then puts its own back.</summary>
    private void Flash(Button button, string own, string word)
    {
        if (_flashes.Remove(button, out var running))
            running.Stop();
        // Keeps the toolbar from shifting while the word shows.
        button.MinWidth = Math.Max(button.MinWidth, button.Bounds.Width);
        button.Content = word;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _flashes.Remove(button);
            button.Content = own;
        };
        _flashes[button] = timer;
        timer.Start();
    }

    /// <summary>
    /// A text box with a right-aligned "n / max" under it, amber once it is near the limit
    /// and while it is over it. The box fills the rest of the space.
    /// </summary>
    /// <param name="over">What the game does with more than the limit, for the tip.</param>
    private static DockPanel WithCounter(TextBox box, int max, string over)
    {
        var count = new TextBlock { Classes = { "hint" }, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 2, 4, 0) };
        void Show()
        {
            var length = box.Text?.Length ?? 0;
            count.Text = $"{length} / {max}";
            count.Classes.Set("warning", length >= max * 0.9);
            ToolTip.SetTip(count, length > max ? over : null);
        }
        Show();
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Show();
        };
        var panel = new DockPanel();
        DockPanel.SetDock(count, Dock.Bottom);
        panel.Children.Add(count);
        panel.Children.Add(box);
        return panel;
    }
}
