using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Paperdoll.App.Preview;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.App;

/// <summary>
/// Makes a picture of several characters together: the open one and any added from files. Each
/// is a copy fitted to the loaded fork, so nothing here changes the open character or a file.
/// The picture is saved as a PNG or copied, never sent anywhere by Paperdoll.
/// </summary>
public partial class GroupPictureWindow : Window
{
    private static readonly int[] Zooms = SharePicture.Zooms;
    private static readonly Direction[] Facings = [Direction.South, Direction.North, Direction.East, Direction.West];
    private static readonly GroupSpacing[] Spacings = [GroupSpacing.Tight, GroupSpacing.Normal, GroupSpacing.Wide];
    private static readonly FilePickerFileType CharacterFiles = new("Character files") { Patterns = ["*.yml"] };
    private static readonly FilePickerFileType PngFiles = new("PNG pictures") { Patterns = ["*.png"], MimeTypes = ["image/png"] };

    /// <summary>Pictures bigger than this many pixels are not put on the clipboard, which may not take them.</summary>
    public const long ClipboardLimit = 4096L * 4096;

    private readonly EditorSession? _session;
    private readonly Action<GroupOptions>? _remember;
    private GroupOptions _options = new();
    // Each cast member with its picture facing its way, which is drawn again only when it changes.
    private readonly List<(CastMember Member, SKBitmap Sprite)> _cast = [];
    private List<(string Id, string Name)> _jobs = [];
    private SKBitmap? _picture;
    private Avalonia.Media.Imaging.Bitmap? _shown;
    private bool _reading;
    // Set once the window has closed and let go of its pictures: work still under way then makes no more.
    private bool _closed;
    // Where the lineup last drawn put each character, to pick one by clicking it; null in the demo room.
    private GroupPicture.Arrangement? _lineup;
    private readonly ButtonFlash _flash = new();
    // When the cast's picture changes as they move, and how far into it the picture is drawn.
    private AnimationTimeline _timeline = AnimationTimeline.Still;
    private double _seconds;

    public GroupPictureWindow() => InitializeComponent();

    /// <param name="first">The character to start with, as the main window shows it.</param>
    /// <param name="rooms">The demo rooms to offer; without them, only the lineup.</param>
    public GroupPictureWindow(EditorSession session, CastMember? first, GroupOptions options, Action<GroupOptions> remember, Core.Rooms.RoomCatalog? rooms = null) : this()
    {
        _session = session;
        _remember = remember;
        if (!Enum.IsDefined(options.Background) || options.Background == ShareBackground.Room)
            options = options with { Background = ShareBackground.Floor };
        if (!Enum.IsDefined(options.Mood))
            options = options with { Mood = Core.Lighting.RoomMood.Normal };
        _options = options;
        Title = $"Group Picture - {session.Fork?.Name}";
        _jobs = session.Content!.Outfits.SelectableJobs()
            .Select(j => (j.Id, session.Content.Strings.Get(j.NameKey)))
            .OrderBy(j => j.Item2, StringComparer.CurrentCulture)
            .ToList();

        _reading = true;
        FacingBox.ItemsSource = new[] { "South (front)", "North (back)", "East", "West" };
        JobBox.ItemsSource = _jobs.Select(j => j.Name).ToList();
        SpacingBox.ItemsSource = new[] { "Tight", "Normal (one tile)", "Wide" };
        SpacingBox.SelectedIndex = Math.Max(0, Array.IndexOf(Spacings, options.Spacing));
        WrapBox.ItemsSource = GroupOptions.WrapChoices.Select(w => w == 0 ? "Everyone" : $"{w}").ToList();
        WrapBox.SelectedIndex = Math.Max(0, Array.IndexOf(GroupOptions.WrapChoices, options.WrapAfter));
        SizeBox.ItemsSource = Zooms.Select(z => $"{z}× ({32 * z} pixels a tile)").ToList();
        SizeBox.SelectedIndex = Math.Max(0, Array.IndexOf(Zooms, options.Zoom));
        FloorButton.IsChecked = options.Background == ShareBackground.Floor;
        PlainButton.IsChecked = options.Background == ShareBackground.Plain;
        TransparentButton.IsChecked = options.Background == ShareBackground.Transparent;
        NamesBox.IsChecked = options.Names;
        CreditBox.IsChecked = options.Credit;
        if (first != null)
            _cast.Add((first, session.RenderCast(first)));
        SetUpRooms(rooms, options);
        TimeSlider.ValueChanged += (_, _) => OnTimeChanged();
        _reading = false;
        RefreshList(_cast.Count > 0 ? 0 : -1);
        Redraw();

        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        Closed += (_, _) =>
        {
            _closed = true;
            _flash.StopAll();
            foreach (var (_, sprite) in _cast)
                sprite.Dispose();
            _cast.Clear();
            _picture?.Dispose();
            _shown?.Dispose();
            _roomArea?.Area.Dispose();
            _roomArea = null;
            _roomCancel?.Cancel();
        };
    }

    /// <summary>The cast, left to right.</summary>
    public IReadOnlyList<CastMember> Cast => _cast.Select(c => c.Member).ToList();

    /// <summary>The picture as it would be saved.</summary>
    public SKBitmap? Picture => _picture;

    /// <summary>The full credits of the picture as drawn, to copy.</summary>
    public string FullCredits { get; private set; } = "";

    public GroupOptions Options => _options;

    /// <summary>How far into the cast's animations the picture is drawn, in seconds; 0 at first.</summary>
    public double Seconds => _seconds;

    /// <summary>When the cast's picture changes as they move.</summary>
    public AnimationTimeline Timeline => _timeline;

    private CastMember? Selected => CastList.SelectedIndex is var i && i >= 0 && i < _cast.Count ? _cast[i].Member : null;

    // ----- Adding characters -----

    private async void OnAdd(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add characters exported from the lobby",
            AllowMultiple = true,
            FileTypeFilter = [CharacterFiles],
        });
        await AddAsync(files.Select(f => (f.Name, (Func<Task<Stream>>)f.OpenReadAsync)).ToList());
    }

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.TryGetFiles() is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().ToList() ?? [];
        e.Handled = true;
        await AddAsync(files.Select(f => (f.Name, (Func<Task<Stream>>)f.OpenReadAsync)).ToList());
    }

    /// <summary>Adds characters from files on this computer, as dropping them would.</summary>
    public Task AddPathsAsync(IEnumerable<string> paths) =>
        AddAsync(paths.Select(p => (Path.GetFileName(p), (Func<Task<Stream>>)(() => Task.FromResult<Stream>(File.OpenRead(p))))).ToList());

    // Each file read as the main window opens one, fitted in memory; one that cannot be read is
    // named in the status line, and the rest are still added.
    private async Task AddAsync(IReadOnlyList<(string Name, Func<Task<Stream>> Open)> files)
    {
        if (_session == null || _closed || files.Count == 0)
            return;
        var failed = new List<string>();
        var added = 0;
        foreach (var (name, open) in files)
        {
            try
            {
                string text;
                await using (var stream = await open())
                    text = await Core.Profiles.CharacterFile.ReadTextAsync(stream);
                // Closed while the file was read: the window has let go of its pictures.
                if (_closed)
                    return;
                var member = _session.CastFromText(text, name);
                _cast.Add((member, _session.RenderCast(member, _seconds)));
                added++;
            }
            catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException or InvalidOperationException
                or KeyNotFoundException or ArgumentException or System.Text.DecoderFallbackException)
            {
                failed.Add($"{name} ({ex.Message.TrimEnd('.')})");
            }
        }
        RefreshList(added > 0 ? _cast.Count - 1 : CastList.SelectedIndex);
        Redraw();
        var warned = _cast.Skip(_cast.Count - added).Count(c => c.Member.Fixes.Count > 0);
        StatusText.Text = (added > 0 ? $"Added {added} {(added == 1 ? "character" : "characters")}." : "")
            + (warned > 0 ? $" {warned} fitted to {_session.Fork!.Name}, marked ⚠." : "")
            + (failed.Count > 0 ? $" Could not read {string.Join(", ", failed)}." : "");
        StatusText.Text = StatusText.Text.Trim();
    }

    // ----- The cast list and the selected member -----

    private void RefreshList(int select)
    {
        _reading = true;
        CastList.ItemsSource = _cast.Select((c, i) => Row(i, c.Member)).ToList();
        CastList.SelectedIndex = Math.Min(select, _cast.Count - 1);
        CastText.Text = $"Cast ({_cast.Count})";
        ShowTimeline();
        _reading = false;
        ShowSelected();
    }

    // ----- The moment drawn -----

    // The time scrubber, for the cast as it is now; shown only when something moves. A frame kept
    // from before is kept if the cast still has it; with nothing moving, the picture is drawn at 0.
    private void ShowTimeline()
    {
        if (_session == null || _closed)
            return;
        _timeline = _session.CastTimeline(_cast.Select(c => c.Member));
        TimePanel.IsVisible = _timeline.IsAnimated;
        var frame = Math.Clamp((int)Math.Round(TimeSlider.Value), 0, _timeline.Frames.Count - 1);
        TimeSlider.Maximum = Math.Max(1, _timeline.Frames.Count - 1);
        TimeSlider.Value = frame;
        DrawAt(frame);
    }

    private void OnTimeChanged()
    {
        if (_reading || _closed)
            return;
        DrawAt(Math.Clamp((int)Math.Round(TimeSlider.Value), 0, _timeline.Frames.Count - 1));
        Redraw();
    }

    // Draws every cast member again at a frame, letting go of the pictures drawn before, when the
    // frame is at another time than the picture was drawn at.
    private void DrawAt(int frame)
    {
        var seconds = frame == 0 ? 0 : _timeline.Frames[frame].SampleSeconds;
        TimeText.Text = _timeline.IsAnimated ? $"Frame {frame + 1} / {_timeline.Frames.Count}  ({_timeline.Frames[frame].TimeSeconds:0.00} s)" : "";
        if (seconds == _seconds || _session == null)
            return;
        _seconds = seconds;
        for (var i = 0; i < _cast.Count; i++)
        {
            var (member, sprite) = _cast[i];
            var drawn = _session.RenderCast(member, _seconds);
            sprite.Dispose();
            _cast[i] = (member, drawn);
        }
    }

    private ListBoxItem Row(int index, CastMember member)
    {
        var row = new DockPanel();
        var facing = new TextBlock { Text = Facings.Contains(member.Facing) ? member.Facing.ToString() : "", Classes = { "hint" }, Margin = new(6, 0, 0, 0) };
        DockPanel.SetDock(facing, Dock.Right);
        row.Children.Add(facing);
        if (member.Fixes.Count > 0)
        {
            var warning = new TextBlock { Text = "⚠", Classes = { "warning" }, Margin = new(4, 0, 0, 0) };
            DockPanel.SetDock(warning, Dock.Right);
            row.Children.Add(warning);
        }
        row.Children.Add(new TextBlock { Text = $"{index + 1}. {member.Name}", TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
        var item = new ListBoxItem { Content = row };
        if (member.Fixes.Count > 0)
            ToolTip.SetTip(item, Warnings(member));
        return item;
    }

    private string Warnings(CastMember member) =>
        $"Fitted to {_session?.Fork?.Name}:" + Environment.NewLine + string.Join(Environment.NewLine, member.Fixes.Select(f => "- " + f.Message));

    private void OnCastSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (!_reading)
            ShowSelected();
    }

    private void ShowSelected()
    {
        var member = Selected;
        _reading = true;
        foreach (var control in new Control[] { NameBox, FacingBox, JobBox, ClothesBox, UpButton, DownButton, RemoveButton, DuplicateButton })
            control.IsEnabled = member != null;
        NameBox.Text = member?.Name ?? "";
        FacingBox.SelectedIndex = member == null ? -1 : Math.Max(0, Array.IndexOf(Facings, member.Facing));
        JobBox.SelectedIndex = member == null ? -1 : _jobs.FindIndex(j => j.Id == member.Job);
        // A job drawn as its own body (a borg) wears no clothes.
        var body = member != null && _session!.CastEntity(member) != null;
        ClothesBox.IsChecked = member?.Clothes ?? true;
        ClothesBox.IsEnabled = member != null && !body;
        ToolTip.SetTip(ClothesBox, body ? "This job is drawn as its own body, without clothes" : null);
        UpButton.IsEnabled = member != null && CastList.SelectedIndex > 0;
        DownButton.IsEnabled = member != null && CastList.SelectedIndex < _cast.Count - 1;
        WarningText.IsVisible = member?.Fixes.Count > 0;
        WarningText.Text = member?.Fixes.Count > 0 ? "⚠ " + Warnings(member) : "";
        _reading = false;
        // The mark round the selected character moves with the selection.
        ShowPicture();
    }

    // Puts a changed member in place of the selected one, drawing it again only if its picture changes.
    private void Replace(Func<CastMember, CastMember> change)
    {
        var index = CastList.SelectedIndex;
        if (_reading || _session == null || index < 0 || index >= _cast.Count)
            return;
        var (old, sprite) = _cast[index];
        var member = change(old);
        if (member.Facing != old.Facing || member.Job != old.Job || member.Clothes != old.Clothes)
        {
            var drawn = _session.RenderCast(member, _seconds);
            sprite.Dispose();
            sprite = drawn;
        }
        _cast[index] = (member, sprite);
        RefreshList(index);
        Redraw();
    }

    private void OnNameChanged(object? sender, TextChangedEventArgs e)
    {
        if (_reading || Selected == null)
            return;
        var name = NameBox.Text?.Trim() ?? "";
        var index = CastList.SelectedIndex;
        _cast[index] = (_cast[index].Member with { Name = name }, _cast[index].Sprite);
        // The list row is changed in place, so typing keeps its place in the box.
        if (CastList.ContainerFromIndex(index) is ListBoxItem item && item.Content is DockPanel row && row.Children[^1] is TextBlock text)
            text.Text = $"{index + 1}. {name}";
        Redraw();
    }

    private void OnFacingChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (FacingBox.SelectedIndex >= 0)
            Replace(m => m with { Facing = Facings[FacingBox.SelectedIndex] });
    }

    private void OnJobChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (JobBox.SelectedIndex >= 0)
            Replace(m => m with { Job = _jobs[JobBox.SelectedIndex].Id });
    }

    private void OnClothesChanged(object? sender, RoutedEventArgs e) => Replace(m => m with { Clothes = ClothesBox.IsChecked == true });

    private void OnUp(object? sender, RoutedEventArgs e) => Move(-1);

    private void OnDown(object? sender, RoutedEventArgs e) => Move(1);

    private void Move(int delta)
    {
        var index = CastList.SelectedIndex;
        var to = index + delta;
        if (index < 0 || to < 0 || to >= _cast.Count)
            return;
        (_cast[index], _cast[to]) = (_cast[to], _cast[index]);
        RefreshList(to);
        Redraw();
    }

    private void OnRemove(object? sender, RoutedEventArgs e)
    {
        var index = CastList.SelectedIndex;
        if (index < 0 || index >= _cast.Count)
            return;
        _cast[index].Sprite.Dispose();
        _cast.RemoveAt(index);
        RefreshList(Math.Min(index, _cast.Count - 1));
        Redraw();
    }

    private void OnDuplicate(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } member || _session == null)
            return;
        _cast.Insert(CastList.SelectedIndex + 1, (member with { Place = null }, _session.RenderCast(member, _seconds)));
        RefreshList(CastList.SelectedIndex + 1);
        Redraw();
    }

    // ----- The picture -----

    private void OnOptionChanged(object? sender, RoutedEventArgs e) => ReadOptions();

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => ReadOptions();

    private void OnTitleChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_reading)
            Redraw();
    }

    private void ReadOptions()
    {
        if (_reading || _session == null)
            return;
        _options = _options with
        {
            Layout = RoomButton.IsChecked == true ? GroupLayout.DemoRoom : GroupLayout.Lineup,
            Room = ChosenRoom()?.Id,
            RoomTiles = RoomViews[Math.Max(0, RoomShownBox.SelectedIndex)],
            Lit = LightingBox.IsChecked == true,
            Mood = RoomMoods.All[Math.Max(0, MoodBox.SelectedIndex)],
            Spacing = Spacings[Math.Max(0, SpacingBox.SelectedIndex)],
            WrapAfter = GroupOptions.WrapChoices[Math.Max(0, WrapBox.SelectedIndex)],
            Zoom = Zooms[Math.Max(0, SizeBox.SelectedIndex)],
            Background = TransparentButton.IsChecked == true ? ShareBackground.Transparent
                : PlainButton.IsChecked == true ? ShareBackground.Plain : ShareBackground.Floor,
            Names = NamesBox.IsChecked == true,
            Credit = CreditBox.IsChecked == true,
        };
        _remember?.Invoke(_options);
        ShowLayout();
        Redraw();
    }

    private string PictureTitle => TitleBox.Text?.Trim() ?? "";

    private void Redraw()
    {
        if (_session == null || _closed)
            return;
        var members = _cast.Select(c => c.Member).ToList();
        var credits = _session.CastCredits(members);
        if (_options.Layout == GroupLayout.DemoRoom && RedrawRoom(credits, PictureTitle))
        {
            _lineup = null;
            return;
        }
        _roomView = null;
        FullCredits = CreditsText(members, credits);
        var figures = _cast.Select(c => new GroupFigure(c.Sprite, _session.CastScale(c.Member), c.Member.Name)).ToList();
        var words = new GroupPicture.Words(PictureTitle, CreditLine(credits));

        _picture?.Dispose();
        _lineup = GroupPicture.Arrange(figures, _options, words);
        _picture = GroupPicture.Compose(figures, _lineup, _options);
        var zoom = _lineup.Zoom;
        ShowPicture();
        // While the demo room loads, the lineup stands in and says so.
        if (_options.Layout == GroupLayout.DemoRoom && ChosenRoom() != null && _cast.Count > 0)
            return;
        SizeText.Text = _cast.Count == 0
            ? "Add characters to make a picture: Add .yml..., or drop .yml files on this window."
            : $"{_picture.Width} × {_picture.Height} pixels"
              + (zoom < Math.Clamp(_options.Zoom, 1, 16) ? $" (drawn at {zoom}× to stay within {SharePicture.MaxSide} pixels)" : $" ({zoom}×)");
    }

    // Shows the picture in the window, with the mark round the selected character drawn on what
    // is shown only, never on the picture saved or copied; the one shown before goes.
    private void ShowPicture()
    {
        if (_picture == null || _closed)
            return;
        var shown = FloorCanvas.ToAvalonia(_picture);
        if (shown is Avalonia.Media.Imaging.WriteableBitmap marked)
        {
            using var pixels = marked.Lock();
            var info = new SKImageInfo(marked.PixelSize.Width, marked.PixelSize.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, pixels.Address, pixels.RowBytes);
            Mark(surface.Canvas);
        }
        PictureImage.Source = shown;
        _shown?.Dispose();
        _shown = shown;
    }

    // One line for the picture: where the sprites (and the room's, if any) come from and their licences.
    private string CreditLine(IReadOnlyList<CreditLine> credits, bool room = false)
    {
        if (credits.Count == 0)
            return "";
        var licences = credits.Select(c => c.License ?? "licence not stated").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return $"{(room ? "Sprites and room" : "Sprites")} from {_session!.Fork!.Name} for Space Station 14, {string.Join(", ", licences)}";
    }

    // Every sprite in the picture with its licence and authors, once each, to post along with it.
    private string CreditsText(IReadOnlyList<CastMember> members, IReadOnlyList<CreditLine> credits)
    {
        var session = _session!;
        var names = members.Select(m => m.Name).Distinct(StringComparer.Ordinal).ToList();
        var who = names.Count switch
        {
            0 => "nobody",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
        var commit = Core.Store.ForkVersions.Commit(session.Content!.Commit) is { } c ? ", " + c[..Math.Min(8, c.Length)] : "";
        var lines = new List<string> { $"Sprites in this picture of {who}, from {session.Fork!.Name} (github.com/{session.Fork.Repository}{commit}):" };
        lines.AddRange(credits.Select(c => $"- {c.Rsi}: {c.License ?? "licence not stated"}; {c.Copyright ?? "authors not stated"}"));
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>A file name made from the title, without characters file names may not hold.</summary>
    public static string SuggestedFileName(string title)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var name = new string(title.Select(ch => bad.Contains(ch) || char.IsControl(ch) ? ' ' : ch).ToArray());
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (name.Length > 80)
            name = name[..80].TrimEnd('.', ' ');
        return (name.Length == 0 ? "Group picture" : name) + ".png";
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (_picture == null || _shown == null)
            return;
        if ((long)_picture.Width * _picture.Height > ClipboardLimit)
        {
            StatusText.Text = "Too large for the clipboard; use Save as PNG... instead.";
            return;
        }
        try
        {
            if (Clipboard == null)
                throw new InvalidOperationException("there is no clipboard to copy to");
            // The picture as saved, without the mark round the selected character.
            await ClipboardPicture.CopyAsync(Clipboard, _picture);
            StatusText.Text = "Copied. Paste it wherever you want to share it.";
            _flash.Show(CopyButton, "Copied");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not copy the picture ({ex.Message}); use Save as PNG... instead.";
        }
    }

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the picture",
            SuggestedFileName = SuggestedFileName(PictureTitle),
            DefaultExtension = "png",
            FileTypeChoices = [PngFiles],
        });
        if (file == null || _picture == null || _closed)
            return;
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

    private async void OnCopyCredits(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard == null)
                throw new InvalidOperationException("there is no clipboard to copy to");
            await Clipboard.SetTextAsync(FullCredits);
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
