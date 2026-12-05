using Avalonia.Input;

namespace Paperdoll.App;

/// <summary>What the mouse does over the preview.</summary>
public partial class MainWindow
{
    // The wheel steps through the zoom levels the Zoom box lists, up to zoom in.
    private void OnPreviewWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_session?.Look == null || e.Delta.Y == 0)
            return;
        var next = Math.Clamp(ZoomBox.SelectedIndex + (e.Delta.Y > 0 ? 1 : -1), 0, ZoomLevels.Length - 1);
        // Choosing the level redraws the preview.
        if (next != ZoomBox.SelectedIndex)
            ZoomBox.SelectedIndex = next;
        e.Handled = true;
    }
}
