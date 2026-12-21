using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Paperdoll.App;

/// <summary>
/// Drawing the pictures on tiles a little at a time. A tile shows at once, empty, and its picture
/// is put in a moment later, the ones in view first, so a page of a hundred never holds the
/// window up while they are drawn.
/// </summary>
public partial class MainWindow
{
    private readonly Queue<(Border Box, Func<Bitmap?> Draw, Action<Bitmap?> Keep)> _pictureQueue = [];
    private bool _picturePumpPosted;

    // How long one turn of the pump may draw before the window gets its turn.
    private const int PictureTurnMilliseconds = 20;

    /// <summary>Puts a picture in the box when its turn comes, if the box is still on show then.</summary>
    private void DrawLater(Border box, Func<Bitmap?> draw, Action<Bitmap?> keep)
    {
        _pictureQueue.Enqueue((box, draw, keep));
        if (_picturePumpPosted)
            return;
        _picturePumpPosted = true;
        Dispatcher.UIThread.Post(PumpPictures, DispatcherPriority.Background);
    }

    private void PumpPictures()
    {
        _picturePumpPosted = false;
        var clock = Stopwatch.StartNew();
        while (_pictureQueue.Count > 0 && clock.ElapsedMilliseconds < PictureTurnMilliseconds)
        {
            var (box, draw, keep) = _pictureQueue.Dequeue();
            // A tile scrolled away or replaced meanwhile is drawn when it next shows.
            if (TopLevel.GetTopLevel(box) == null)
            {
                if (box.Tag as string == "queued")
                    box.Tag = null;
                continue;
            }
            var picture = draw();
            keep(picture);
            if (picture != null)
                box.Child = Crisp(new Image { Source = picture, Width = box.Width, Height = box.Height });
        }
        if (_pictureQueue.Count > 0)
        {
            _picturePumpPosted = true;
            Dispatcher.UIThread.Post(PumpPictures, DispatcherPriority.Background);
        }
    }
}
