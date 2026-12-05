using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Paperdoll.App.Preview;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

public partial class MainWindow
{
    private static readonly string[] ZoomLevels = ["2x", "3x", "4x", "6x", "8x", "10x"];
    private static readonly string[] Facings = ["South", "North", "East", "West"];

    private int _zoom = 6;
    private Direction _direction = Direction.South;
    private readonly Button[] _facingCells = new Button[4];
    private readonly Image[] _facingImages = new Image[4];
    private readonly Dictionary<string, Bitmap> _portraits = [];

    private void SetUpPreview()
    {
        ZoomBox.ItemsSource = ZoomLevels;
        ZoomBox.SelectedItem = "6x";
        KeyDown += OnFacingKey;

        for (var i = 0; i < 4; i++)
        {
            var direction = (Direction)i;
            var image = new Image { Width = 72, Height = 72, Stretch = Avalonia.Media.Stretch.None };
            Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
            var stack = new StackPanel { Spacing = 1 };
            stack.Children.Add(image);
            stack.Children.Add(new TextBlock { Text = Facings[i] });
            var cell = new Button { Classes = { "facing" }, Content = stack };
            ToolTip.SetTip(cell, $"Show facing {Facings[i].ToLowerInvariant()} ([ and ] step through the facings)");
            cell.Click += (_, _) => Face(direction);
            _facingCells[i] = cell;
            _facingImages[i] = image;
            FacingStrip.Children.Add(cell);
        }
    }

    private void Face(Direction direction)
    {
        _direction = direction;
        RefreshPreview();
    }

    // [ and ] step back and forward through the facings, in the order of the strip.
    private void OnFacingKey(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != Avalonia.Input.KeyModifiers.None || _session?.Look == null)
            return;
        var step = e.Key switch { Avalonia.Input.Key.OemOpenBrackets => -1, Avalonia.Input.Key.OemCloseBrackets => 1, _ => 0 };
        // A letter being typed is not a command.
        if (step == 0 || e.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox)
            return;
        Face((Direction)(((int)_direction + step + 4) % 4));
        e.Handled = true;
    }

    private List<(string Id, string Name)> _jobs = [];

    /// <summary>Fills the job list for the loaded fork and selects the job being shown.</summary>
    private void BuildJobList()
    {
        var session = _session!;
        _jobs = session.Content!.Outfits.SelectableJobs()
            .Select(j => (j.Id, session.Content.Strings.Get(j.NameKey)))
            .OrderBy(j => j.Item2, StringComparer.CurrentCulture)
            .ToList();
        var wasRefreshing = _refreshing;
        _refreshing = true;
        JobBox.ItemsSource = _jobs.Select(j => j.Name).ToList();
        SelectDressedJob();
        _refreshing = wasRefreshing;
    }

    private void SelectDressedJob()
    {
        var dressed = _session?.DressedJob();
        JobBox.SelectedIndex = _jobs.FindIndex(j => j.Id == dressed);
    }

    private void OnJobChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || _session == null || JobBox.SelectedIndex < 0)
            return;
        _session.PreviewJob = _jobs[JobBox.SelectedIndex].Id;
        RefreshAll();
    }

    private void OnClothesToggled(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_session == null)
            return;
        _session.ShowClothes = ClothesBox.IsChecked == true;
        if (!_refreshing)
            RefreshAll();
    }

    private void OnZoomChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (ZoomBox.SelectedItem is string text && int.TryParse(text.TrimEnd('x'), out var zoom))
        {
            _zoom = zoom;
            RefreshPreview();
        }
    }

    private void OnPreviewResized(object? sender, SizeChangedEventArgs e) => RefreshPreview();

    /// <summary>Draws the character on the floor canvas and in the four facing cells.</summary>
    // Animated sprites (screens, glows) play in the preview: a clock, and a timer that runs only
    // while something on screen moves.
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private Avalonia.Threading.DispatcherTimer? _animation;

    private void RefreshPreview()
    {
        DrawPreview();
        var animated = _session?.Look != null && _session.IsAnimated();
        if (animated && _animation == null)
        {
            _animation = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            // Nothing to see while minimised, so nothing drawn.
            _animation.Tick += (_, _) =>
            {
                if (WindowState != WindowState.Minimized)
                    DrawPreview();
            };
        }
        if (animated)
            _animation!.Start();
        else
            _animation?.Stop();
    }

    private void DrawPreview()
    {
        if (_session?.Look == null)
            return;
        var seconds = _clock.Elapsed.TotalSeconds;
        var width = (int)PreviewHost.Bounds.Width;
        var height = (int)PreviewHost.Bounds.Height;
        if (width < 16 || height < 16)
            (width, height) = (640, 420);

        var scale = _session.SpriteScale();
        var room = RoomFor();
        var roomBefore = _roomShown;
        _roomShown = room is { } r ? (r.Scene, r.Picture, width, height, _zoom) : null;
        // Another floor, or the same one at another zoom or size: the credits follow its tiles.
        if (!ReferenceEquals(roomBefore?.Scene, room?.Scene) || (room != null && FloorCanvas.Span(roomBefore!.Value.Width, roomBefore.Value.Height, roomBefore.Value.Zoom) != FloorCanvas.Span(width, height, _zoom)))
        {
            _staleTabs.Add(EditorTab.Credits);
            if (_tab == EditorTab.Credits)
                RefreshShownTab();
        }
        using (var sprite = _session.Render(_direction, seconds))
        using (var canvas = FloorCanvas.Compose(width, height, _zoom, sprite, scale, room: room?.Picture, blank: FloorShown() == FloorMode.Blank))
            Replace(PreviewImage, FloorCanvas.ToAvalonia(canvas));

        for (var i = 0; i < 4; i++)
        {
            using var sprite = _session.Render((Direction)i, seconds);
            using var canvas = FloorCanvas.Compose(72, 72, 2, sprite, scale);
            Replace(_facingImages[i], FloorCanvas.ToAvalonia(canvas));
            _facingCells[i].Classes.Set("chosen", (Direction)i == _direction);
        }
    }

    /// <summary>A small picture of each species as a new character, for the species table.</summary>
    private void BuildPortraits()
    {
        foreach (var bitmap in _portraits.Values)
            bitmap.Dispose();
        _portraits.Clear();

        var catalog = _session!.Content!.Characters;
        foreach (var species in _session.Selectable())
        {
            try
            {
                var look = LookDefaults.Create(catalog, species.Id, species.Sexes[0], catalog.DefaultSkin(species), Rgba.Parse("#000000"));
                using var sprite = _session.Renderer!.Render(look);
                var scale = Core.Profiles.CharacterSize.DefaultScale(_session.Fork!, species);
                using var canvas = FloorCanvas.Compose(36, 36, 1, sprite, scale);
                _portraits[species.Id] = FloorCanvas.ToAvalonia(canvas);
            }
            catch (Exception)
            {
                // A species that cannot be drawn simply has no portrait.
            }
        }
    }

    private static void Replace(Image image, Bitmap bitmap)
    {
        var old = image.Source as IDisposable;
        image.Source = bitmap;
        old?.Dispose();
    }
}
