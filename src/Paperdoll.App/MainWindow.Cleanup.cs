using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Paperdoll.App;

/// <summary>Letting go of pictures and timers: when a picture is replaced, and when the window closes.</summary>
public partial class MainWindow
{
    // The pictures on the inspector's page (marking pictures, hair), let go when the page is built again.
    private readonly List<Bitmap> _inspectorBitmaps = [];
    private bool _closed;

    private void SetUpCleanup() => Closed += (_, _) => CleanUp();

    /// <summary>
    /// Disposes pictures a moment later, once the controls that show them have been replaced and drawn
    /// without them; one disposed while a control still shows it would be drawn broken.
    /// </summary>
    private static void DisposeLater(IEnumerable<IDisposable?> items)
    {
        var list = items.OfType<IDisposable>().ToList();
        if (list.Count > 0)
            Dispatcher.UIThread.Post(() => list.ForEach(item => item.Dispose()), DispatcherPriority.Background);
    }

    private static void DisposeAll(IEnumerable<IDisposable?> items)
    {
        foreach (var item in items)
            item?.Dispose();
    }

    // A marking's picture for the inspector, which is let go when the inspector is built again.
    private Bitmap? InspectorMarkingPicture(string organ, string layer, string markingId, int size)
    {
        var picture = MarkingPicture(organ, layer, markingId, size);
        if (picture != null)
            _inspectorBitmaps.Add(picture);
        return picture;
    }

    private void CleanUp()
    {
        _closed = true;
        _iconsAgain = false;
        _animation?.Stop();
        _settle.Stop();
        _autosave.Stop();
        foreach (var flash in _flashes.Values)
            flash.Stop();
        _flashes.Clear();
        _pictureQueue.Clear();

        // Nothing is shown any more, so these can go at once.
        DisposeAll(_loadoutPictures.Values);
        _loadoutPictures.Clear();
        DisposeAll(_tilePictures.Values);
        _tilePictures.Clear();
        DisposeAll(_speciesPictures.Values);
        _speciesPictures.Clear();
        _iconWait?.Cancel();
        _iconCancel?.Cancel();
        _outfitCancel?.Cancel();
        DisposeAll(_wardrobePictures.Values);
        _wardrobePictures.Clear();
        DisposeAll(_inspectorBitmaps);
        _inspectorBitmaps.Clear();
        DisposeAll(_markingRows.Select(r => r.PictureSource is { IsValueCreated: true } lazy ? lazy.Value : null));
        DisposeAll(_facingImages.Select(i => i?.Source as IDisposable));
        DisposeAll([PreviewImage.Source as IDisposable]);
        Controls.ColorSliders.ClearKept();
    }
}
