using Avalonia.Controls;
using Avalonia.Threading;

namespace Paperdoll.App;

/// <summary>
/// Shows a word on a button for a moment ("Copied"), then puts its own back, as the main window's
/// toolbar confirms what was done beside the button that did it.
/// </summary>
internal sealed class ButtonFlash
{
    private readonly Dictionary<Button, (DispatcherTimer Timer, object? Own)> _running = [];

    public void Show(Button button, string word)
    {
        var own = button.Content;
        if (_running.Remove(button, out var running))
        {
            running.Timer.Stop();
            own = running.Own;
        }
        // Keeps the buttons beside it from shifting while the word shows.
        button.MinWidth = Math.Max(button.MinWidth, button.Bounds.Width);
        button.Content = word;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => PutBack(button);
        _running[button] = (timer, own);
        timer.Start();
    }

    /// <summary>Puts every button's own words back at once, as its window closes.</summary>
    public void StopAll()
    {
        foreach (var button in _running.Keys.ToList())
            PutBack(button);
    }

    private void PutBack(Button button)
    {
        if (!_running.Remove(button, out var running))
            return;
        running.Timer.Stop();
        button.Content = running.Own;
    }
}
