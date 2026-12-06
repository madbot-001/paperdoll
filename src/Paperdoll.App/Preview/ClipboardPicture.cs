using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Paperdoll.App.Preview;

/// <summary>
/// Puts a picture on the clipboard and keeps its Avalonia bitmap alive while the clipboard may
/// still read from it. On X11 the clipboard serves pastes lazily on request, long after
/// <see cref="ClipboardExtensions.SetBitmapAsync"/> returns and even after the window closes, so
/// disposing the bitmap right away crashes when another program pastes it.
/// </summary>
public static class ClipboardPicture
{
    private static Bitmap? _held;

    /// <summary>Copies <paramref name="picture"/> onto <paramref name="clipboard"/>, letting go of the previous copy once replaced.</summary>
    public static async Task CopyAsync(IClipboard clipboard, SKBitmap picture)
    {
        var copy = FloorCanvas.ToAvalonia(picture);
        try
        {
            await clipboard.SetBitmapAsync(copy);
        }
        catch
        {
            copy.Dispose();
            throw;
        }
        Interlocked.Exchange(ref _held, copy)?.Dispose();
    }
}
