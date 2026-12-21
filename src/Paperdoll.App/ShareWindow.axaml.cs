using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Paperdoll.App.Preview;
using SkiaSharp;

namespace Paperdoll.App;

/// <summary>
/// What the share window pictures: the character facing each way (front first), and the words to
/// go with it. The window takes the sides and the room's picture, and disposes them when it closes.
/// </summary>
/// <param name="Room">The demo room the preview shows, when it shows one.</param>
/// <param name="Timeline">When the character's picture changes as it moves; the sides are its first frame.</param>
/// <param name="SidesAt">The character facing each way, as <paramref name="Sides"/>, so far into its animations; the caller of it disposes them.</param>
public sealed record ShareRequest(IReadOnlyList<SKBitmap> Sides, (float X, float Y) Scale, ShareText Text, string FullCredits, string FileName, ShareRoom? Room = null,
    Core.Rendering.AnimationTimeline? Timeline = null, Func<double, IReadOnlyList<SKBitmap>>? SidesAt = null);

/// <summary>
/// The demo room to put behind the character, as drawn, and the credit line and full credits that
/// then name the room's pictures drawn, given those pictures. The picture is the share window's
/// own; the scene, the session's, is read only for what it holds, never drawn.
/// </summary>
public sealed record ShareRoom(Core.Rooms.RoomScene Scene, Core.Rooms.RoomPicture Picture, Func<IReadOnlyList<Core.Editing.CreditLine>, string> Credit,
    Func<IReadOnlyList<Core.Editing.CreditLine>, string> FullCredits);

/// <summary>
/// Makes a picture of the character to share: saved as a PNG or copied, never sent anywhere by
/// Paperdoll.
/// </summary>
public partial class ShareWindow : Window
{
    private static readonly int[] Zooms = SharePicture.Zooms;
    // The Room shown list's items, as ShareOptions.RoomTiles.
    private static readonly int[] RoomViews = [0, 3, 5, 7, ShareOptions.WholeRoom];
    private static readonly FilePickerFileType PngFiles = new("PNG pictures") { Patterns = ["*.png"], MimeTypes = ["image/png"] };

    private readonly ShareRequest? _request;
    private readonly Action<ShareOptions>? _remember;
    private ShareOptions _options = new();
    private SKBitmap? _picture;
    private Avalonia.Media.Imaging.Bitmap? _shown;
    // The full credits of the picture as drawn, which name the floor tiles in it.
    private string _fullCredits = "";
    private bool _reading;
    private readonly ButtonFlash _flash = new();
    // The animation, when something on the character moves and it can be drawn at any moment.
    private Core.Rendering.AnimationTimeline? _timeline;
    // The frame shown, and the sides drawn for it (null for the first, which are the request's).
    private int _frame;
    private IReadOnlyList<SKBitmap>? _frameSides;
    // The words as last drawn, for an animated picture to draw the same.
    private ShareText? _text;
    // An animated picture being saved; cancelled when the window closes.
    private CancellationTokenSource? _saving;
    private bool _closed;

    public ShareWindow() => InitializeComponent();

    public ShareWindow(ShareRequest request, ShareOptions options, Action<ShareOptions> remember) : this()
    {
        _request = request;
        // A background no longer offered, from older settings, is the plates.
        if (!Enum.IsDefined(options.Background))
            options = options with { Background = ShareBackground.Floor };
        _options = options;
        _remember = remember;

        _reading = true;
        AllSidesButton.IsChecked = options.AllSides;
        FrontOnlyButton.IsChecked = !options.AllSides;
        SizeBox.ItemsSource = Zooms.Select(z => $"{z}× ({32 * z} pixels a tile)").ToList();
        SizeBox.SelectedIndex = Math.Max(0, Array.IndexOf(Zooms, options.Zoom));
        // The demo room is offered only while the preview shows the room; otherwise the plates stand in.
        FloorButton.IsChecked = options.Background == ShareBackground.Floor || (options.Background == ShareBackground.Room && request.Room == null);
        PlainButton.IsChecked = options.Background == ShareBackground.Plain;
        TransparentButton.IsChecked = options.Background == ShareBackground.Transparent;
        RoomButton.IsVisible = request.Room != null;
        RoomButton.IsChecked = options.Background == ShareBackground.Room && request.Room != null;
        RoomShownText.IsVisible = RoomBox.IsVisible = request.Room != null;
        RoomBox.ItemsSource = new[] { "Close", "3 tiles", "5 tiles", "7 tiles", "Whole room" };
        RoomBox.SelectedIndex = Math.Max(0, Array.IndexOf(RoomViews, options.RoomTiles));
        RoomBox.IsEnabled = RoomButton.IsChecked == true;
        CaptionBox.IsChecked = options.Caption;
        CreditBox.IsChecked = options.Credit;
        if (request.Timeline is { IsAnimated: true } timeline && request.SidesAt != null)
        {
            _timeline = timeline;
            AnimationPanel.IsVisible = true;
            FrameSlider.Maximum = timeline.Frames.Count - 1;
            FrameSlider.ValueChanged += (_, _) => ShowFrame((int)Math.Round(FrameSlider.Value));
            ShowFrameText();
        }
        _reading = false;

        Redraw();
        Closed += (_, _) =>
        {
            _closed = true;
            _saving?.Cancel();
            _flash.StopAll();
            DisposeFrameSides();
            foreach (var side in request.Sides)
                side.Dispose();
            request.Room?.Picture.Dispose();
            _picture?.Dispose();
            _shown?.Dispose();
        };
    }

    private void OnOptionChanged(object? sender, RoutedEventArgs e) => ReadOptions();

    private void OnSizeChanged(object? sender, SelectionChangedEventArgs e) => ReadOptions();

    private void ReadOptions()
    {
        if (_reading || _request == null)
            return;
        _options = new ShareOptions(
            AllSidesButton.IsChecked == true,
            Zooms[Math.Max(0, SizeBox.SelectedIndex)],
            TransparentButton.IsChecked == true ? ShareBackground.Transparent : PlainButton.IsChecked == true ? ShareBackground.Plain
                : RoomButton.IsChecked == true ? ShareBackground.Room : ShareBackground.Floor,
            CaptionBox.IsChecked == true,
            CreditBox.IsChecked == true,
            RoomViews[Math.Max(0, RoomBox.SelectedIndex)]);
        RoomBox.IsEnabled = RoomButton.IsChecked == true;
        _remember?.Invoke(_options);
        Redraw();
    }

    /// <summary>The frame of the animation shown, copied and saved as a still picture; 0 when nothing moves.</summary>
    public int Frame => _frame;

    /// <summary>The picture as it would be copied or saved as a still.</summary>
    public SKBitmap? Picture => _picture;

    private void ShowFrame(int frame)
    {
        if (_timeline == null || _request?.SidesAt == null || _closed)
            return;
        frame = Math.Clamp(frame, 0, _timeline.Frames.Count - 1);
        if (frame == _frame)
            return;
        var drawn = frame == 0 ? null : _request.SidesAt(_timeline.Frames[frame].SampleSeconds);
        DisposeFrameSides();
        _frameSides = drawn;
        _frame = frame;
        ShowFrameText();
        Redraw();
    }

    private void ShowFrameText()
    {
        var at = _timeline!.Frames[_frame];
        FrameText.Text = $"Frame {_frame + 1} / {_timeline.Frames.Count}  ({at.TimeSeconds:0.00} s)";
    }

    private void DisposeFrameSides()
    {
        foreach (var side in _frameSides ?? [])
            side.Dispose();
        _frameSides = null;
    }

    private bool SavesAnimated => _timeline != null && AnimatedBox.IsChecked == true;

    private void OnAnimatedChanged(object? sender, RoutedEventArgs e)
    {
        if (_timeline == null)
            return;
        ShowAnimatedText();
        ToolTip.SetTip(CopyButton, SavesAnimated
            ? "Copy the frame shown as a still picture; the clipboard does not take animations"
            : "Copy the picture, to paste wherever you want to share it");
    }

    // What an animated picture will hold; its size on disk is given once it is saved.
    private void ShowAnimatedText()
    {
        AnimatedText.IsVisible = SavesAnimated;
        if (_timeline == null || _picture == null)
            return;
        AnimatedText.Text = $"{_timeline.Frames.Count} frames of {_picture.Width} × {_picture.Height} over {_timeline.CycleSeconds:0.00} s, looping."
            + " Save as PNG... saves them all; Copy picture copies the frame shown.";
    }

    private void Redraw()
    {
        if (_request == null)
            return;
        var all = _frameSides ?? _request.Sides;
        var sides = _options.AllSides ? all : [all[0]];
        _picture?.Dispose();
        var room = _options.Background == ShareBackground.Room ? _request.Room : null;
        var tiles = room != null ? SharePicture.RoomCredits(sides, _request.Scale, _options, room.Scene, room.Picture) : [];
        _fullCredits = room?.FullCredits(tiles) ?? _request.FullCredits;
        var credit = room?.Credit(tiles);
        _text = credit == null ? _request.Text : _request.Text with { Credit = credit };
        _picture = SharePicture.Compose(sides, _request.Scale, _options, _text, room?.Picture);
        var shown = FloorCanvas.ToAvalonia(_picture);
        PictureImage.Source = shown;
        _shown?.Dispose();
        _shown = shown;
        // A wide view of the room may be drawn smaller than asked, to keep the picture within bounds.
        var zoom = SharePicture.Panel(sides, _request.Scale, _options, room?.Picture).Zoom;
        ShowAnimatedText();
        SizeText.Text = $"{_picture.Width} × {_picture.Height} pixels"
            + (zoom < Math.Clamp(_options.Zoom, 1, 16) ? $" (drawn at {zoom}× to stay within {SharePicture.MaxSide} pixels)" : "");
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard == null || _picture == null)
                throw new InvalidOperationException("there is no clipboard to copy to");
            await ClipboardPicture.CopyAsync(Clipboard, _picture);
            StatusText.Text = "Copied. Paste it wherever you want to share it.";
            _flash.Show(CopyButton, "Copied");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not copy the picture ({ex.Message}); save it as a PNG instead.";
        }
    }

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        var animated = SavesAnimated;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = animated ? "Save the animated picture" : "Save the picture",
            SuggestedFileName = _request!.FileName,
            DefaultExtension = "png",
            FileTypeChoices = [PngFiles],
        });
        if (file == null || _picture == null || _closed)
            return;
        if (animated)
        {
            await SaveAnimatedAsync(file.Name, bytes => PickedFile.WriteAsync(file, bytes));
            return;
        }
        try
        {
            await PickedFile.WriteAsync(file, SharePicture.Png(_picture));
            StatusText.Text = $"Saved {file.Name}.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not save {file.Name}: {ex.Message}";
        }
    }

    /// <summary>Saves every frame as an animated PNG at a path on this computer, as Save as PNG... does with Animated PNG ticked.</summary>
    public Task SaveAnimatedAsync(string path) =>
        SaveAnimatedAsync(Path.GetFileName(path), bytes => Task.Run(() => Core.SafeFile.WriteAllBytes(path, bytes)));

    // Draws the character at each frame here, then puts the pictures together and compresses them
    // away from the window, which stays usable; the save button waits meanwhile. Closing the
    // window before the frames are done stops it, and then nothing is written.
    private async Task SaveAnimatedAsync(string name, Func<byte[], Task> write)
    {
        if (_timeline == null || _request?.SidesAt == null || _text == null || _saving != null || _closed)
            return;
        var frames = _timeline.Frames;
        var options = _options;
        var text = _text;
        var scale = _request.Scale;
        var room = options.Background == ShareBackground.Room ? _request.Room?.Picture.Copy() : null;
        var drawn = new List<IReadOnlyList<SKBitmap>>();
        using var saving = _saving = new CancellationTokenSource();
        var token = saving.Token;
        SaveButton.IsEnabled = false;
        SaveButton.Content = "Saving...";
        StatusText.Text = $"Saving {name}...";
        try
        {
            foreach (var frame in frames)
            {
                var sides = _request.SidesAt(frame.SampleSeconds);
                drawn.Add(options.AllSides ? sides : [sides[0]]);
                foreach (var unused in options.AllSides ? [] : sides.Skip(1))
                    unused.Dispose();
            }
            var bytes = await Task.Run(() =>
            {
                // One frame at a time, so a big picture never holds every frame's pixels at once.
                using var first = SharePicture.Compose(drawn[0], scale, options, text, room);
                using var output = new MemoryStream();
                Core.Rendering.ApngEncoder.Write(output, first.Width, first.Height, frames.Count, i =>
                {
                    token.ThrowIfCancellationRequested();
                    if (i == 0)
                        return Core.Rendering.ApngFrame.FromBitmap(first, frames[0].DelayMs);
                    using var picture = SharePicture.Compose(drawn[i], scale, options, text, room);
                    return Core.Rendering.ApngFrame.FromBitmap(picture, frames[i].DelayMs);
                });
                return output.ToArray();
            }, token);
            token.ThrowIfCancellationRequested();
            await write(bytes);
            if (!_closed)
                StatusText.Text = $"Saved {name}: {frames.Count} frames over {_timeline.CycleSeconds:0.00} s, {Math.Max(1, bytes.Length / 1024)} KB.";
        }
        catch (OperationCanceledException)
        {
            // The window closed: nothing is written.
        }
        catch (Exception ex)
        {
            if (!_closed)
                StatusText.Text = $"Could not save {name}: {ex.Message}";
        }
        finally
        {
            foreach (var side in drawn.SelectMany(s => s))
                side.Dispose();
            room?.Dispose();
            _saving = null;
            SaveButton.IsEnabled = true;
            SaveButton.Content = "Save as PNG...";
        }
    }

    private async void OnCopyCredits(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard == null)
                throw new InvalidOperationException("there is no clipboard to copy to");
            await Clipboard.SetTextAsync(_fullCredits);
            StatusText.Text = "Copied the full sprite credits, to post along with the picture.";
            _flash.Show(CopyCreditsButton, "Copied");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not copy the credits: {ex.Message}";
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
