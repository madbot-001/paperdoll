using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using Paperdoll.App.Preview;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Lighting;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Rooms;
using SkiaSharp;

namespace Paperdoll.App;

/// <summary>
/// The demo room layout: the characters stand in one of the demo rooms, each where it was put,
/// drawn among the room's things in the game's order and lit where it stands.
/// </summary>
public partial class GroupPictureWindow
{
    private static readonly SKColor Space = new(0x0B, 0x0D, 0x10);
    private static readonly SKColor Amber = new(0xD9, 0xA4, 0x41);
    // The Shown box's items, as GroupOptions.RoomTiles.
    private static readonly int[] RoomViews = [0, ShareOptions.WholeRoom];

    private RoomCatalog? _rooms;
    private List<Room> _roomList = [];
    // The room as read for the loaded fork, and the one asked for while it loads.
    private RoomScene? _scene;
    private Room? _sceneAsked;
    private CancellationTokenSource? _roomCancel;
    // The room as last drawn with the cast in it, and what it was drawn for, so words and names
    // alone do not draw it again.
    private (RoomScene Scene, bool Lit, int Zoom, Box Crop, List<PlacedCharacter> Cast, SKBitmap Area, RoomMood Mood)? _roomArea;
    // Where the room lies in the picture: the tiles shown, the zoom and the room's left edge.
    private (Box Crop, int Zoom, int Left)? _roomView;
    // The four facings in clockwise order, for turning with the wheel or right-click.
    private static readonly Direction[] Clockwise = [Direction.South, Direction.West, Direction.North, Direction.East];
    // A character being dragged: its place in the cast, where it was taken from it, the view kept
    // while it moves, where it stood when the drag began, and whether the user turned it mid-drag.
    private (int Index, Vector2 Offset, Box Crop, Vector2 Origin, bool Rotated)? _drag;
    // The square under the pointer while nothing is dragged, outlined when a character may go there.
    private (int X, int Y)? _hoverSquare;

    /// <summary>Where the room lies in the picture: the tiles shown, the zoom, and the room's left edge in pixels; null in a lineup.</summary>
    public (Box Crop, int Zoom, int Left)? RoomView => _roomView;

    /// <summary>The demo room the characters stand in, once read; null in a lineup or while it loads.</summary>
    public RoomScene? Scene => _options.Layout == GroupLayout.DemoRoom ? _scene : null;

    private void SetUpRooms(RoomCatalog? rooms, GroupOptions options)
    {
        _rooms = rooms;
        _roomList = rooms?.Rooms.Values.OrderBy(r => r.Name, StringComparer.CurrentCulture).ToList() ?? [];
        RoomButton.IsVisible = _roomList.Count > 0;
        RoomButton.IsChecked = options.Layout == GroupLayout.DemoRoom && _roomList.Count > 0;
        LineupButton.IsChecked = RoomButton.IsChecked != true;
        RoomBox.ItemsSource = _roomList.Select(r => r.Name).ToList();
        // With one room there is nothing to choose: it is used without a box.
        RoomLabel.IsVisible = RoomBox.IsVisible = _roomList.Count > 1;
        var first = _cast.Count > 0 ? _cast[0].Member.Job : null;
        var room = options.Room is { } id && rooms?.Rooms.GetValueOrDefault(id) is { } chosen ? chosen
            : rooms != null && _session?.Content is { } content ? rooms.For(first, content.Prototypes) : null;
        RoomBox.SelectedIndex = room == null ? (_roomList.Count > 0 ? 0 : -1) : _roomList.FindIndex(r => r.Id == room.Id);
        RoomShownBox.ItemsSource = new[] { "Close round the characters", "Whole room" };
        RoomShownBox.SelectedIndex = Math.Max(0, Array.IndexOf(RoomViews, options.RoomTiles));
        LightingBox.IsChecked = options.Lit;
        MoodBox.ItemsSource = RoomMoods.All.Select(RoomMoods.Label).ToList();
        MoodBox.SelectedIndex = Math.Max(0, Array.IndexOf(RoomMoods.All, RoomMoods.Normalize(options.Mood)));
        ShowLayout();
    }

    private Room? ChosenRoom() => RoomBox.SelectedIndex >= 0 && RoomBox.SelectedIndex < _roomList.Count ? _roomList[RoomBox.SelectedIndex] : null;

    private void ShowLayout()
    {
        var room = RoomButton.IsChecked == true;
        LineupPanel.IsVisible = !room;
        BackgroundPanel.IsVisible = !room;
        RoomPanel.IsVisible = room;
        MoodBox.IsEnabled = room && LightingBox.IsChecked == true;
        if (!room)
            _hoverSquare = null;
        // In a lineup the cast's order is where each stands; in the room it is only the list's.
        ToolTip.SetTip(UpButton, room ? "Move earlier in the cast list" : "Move to the left in the picture");
        ToolTip.SetTip(DownButton, room ? "Move later in the cast list" : "Move to the right in the picture");
    }

    // The room's scene, asked for when it is not here yet. The scene is the session's, only
    // borrowed; one the session has let go is asked for again.
    private RoomScene? SceneFor(Room room)
    {
        if (_scene is { IsDisposed: true })
            (_scene, _sceneAsked) = (null, null);
        if (_scene is { } scene && scene.Room.Id == room.Id && scene.Room.Text == room.Text && scene.Commit == _session?.Content?.Commit)
            return scene;
        if (_sceneAsked != room)
            AskRoom(room);
        return null;
    }

    private async void AskRoom(Room room)
    {
        _roomCancel?.Cancel();
        var cancel = _roomCancel = new CancellationTokenSource();
        _sceneAsked = room;
        try
        {
            var scene = await _session!.RoomAsync(room, cancel.Token);
            // Closed meanwhile: the window has let go of its pictures and draws no more.
            if (_closed || cancel.IsCancellationRequested)
                return;
            _scene = scene;
            // Places in another room mean nothing here: everyone is placed again.
            for (var i = 0; i < _cast.Count; i++)
                _cast[i] = (_cast[i].Member with { Place = null }, _cast[i].Sprite);
            PlaceNew();
            Redraw();
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested && !_closed)
        {
            _sceneAsked = null;
            StatusText.Text = $"Could not draw the {room.Name} demo room: {ex.Message}";
        }
        catch (OperationCanceledException)
        {
            // Another room was asked for, or the window closed.
        }
        finally
        {
            if (_roomCancel == cancel)
                _roomCancel = null;
            cancel.Dispose();
        }
    }

    /// <summary>
    /// Gives each character not yet placed a square of its own: open floor nearest where a
    /// character stands in the room, spiralling outward, then any other square one may stand on.
    /// </summary>
    private void PlaceNew()
    {
        if (_scene is not { } scene)
            return;
        var (standX, standY) = scene.Room.Stand;
        var blocked = scene.Entities.Where(e => e.Anchored).Select(e => e.Tile).ToHashSet();
        var squares = scene.Room.Tiles.Keys
            .Where(t => scene.CanStand(t.X, t.Y))
            .OrderBy(t => blocked.Contains(t) ? 1 : 0)
            .ThenBy(t => Math.Max(Math.Abs(t.X - standX), Math.Abs(t.Y - standY)))
            .ThenBy(t => Math.Abs(t.X - standX) + Math.Abs(t.Y - standY))
            .ThenBy(t => Math.Abs(t.Y - standY))
            .ThenBy(t => t.X)
            .ToList();
        var taken = _cast.Where(c => c.Member.Place != null).Select(c => Square(c.Member.Place!.Value)).ToHashSet();
        for (var i = 0; i < _cast.Count; i++)
        {
            if (_cast[i].Member.Place != null)
                continue;
            (int X, int Y) square = squares.FirstOrDefault(s => !taken.Contains(s), (standX, standY));
            taken.Add(square);
            _cast[i] = (_cast[i].Member with { Place = new Vector2(square.X + 0.5f, square.Y + 0.5f) }, _cast[i].Sprite);
        }
    }

    private static (int X, int Y) Square(Vector2 place) => ((int)MathF.Floor(place.X), (int)MathF.Floor(place.Y));

    /// <summary>
    /// Moves the selected character to stand with its middle here, in tiles, as dragging it does;
    /// not onto a square no one may stand on.
    /// </summary>
    public void MoveSelected(Vector2 place)
    {
        var index = CastList.SelectedIndex;
        if (index < 0 || index >= _cast.Count || _cast[index].Member.Place == place || !CanPlace(place))
            return;
        _cast[index] = (_cast[index].Member with { Place = place }, _cast[index].Sprite);
        Redraw();
    }

    // Whether a character may stand here: on a square of the room that no wall, window, closed
    // door or solid furniture fills. Seats, carpets and the floor behind the bar are all free.
    private bool CanPlace(Vector2 place) => _scene is not { } scene || Square(place) is var (x, y) && scene.CanStand(x, y);

    // The cast member other than this one whose square this is, if any.
    private int? StandingOn((int X, int Y) square, int except)
    {
        for (var i = 0; i < _cast.Count; i++)
        {
            if (i != except && _cast[i].Member.Place is { } place && Square(place) == square)
                return i;
        }
        return null;
    }

    /// <summary>Puts every character back on open squares round where one stands in the room, as when first added.</summary>
    public void ResetPlaces()
    {
        for (var i = 0; i < _cast.Count; i++)
            _cast[i] = (_cast[i].Member with { Place = null }, _cast[i].Sprite);
        PlaceNew();
        Redraw();
    }

    private void OnResetPlaces(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ResetPlaces();

    private List<PlacedCharacter> Placed() =>
        _cast.Select(c =>
        {
            var (x, y) = _session!.CastScale(c.Member);
            return new PlacedCharacter(c.Sprite, x, y, c.Member.Place ?? Vector2.Zero);
        }).ToList();

    // The tiles shown: the whole room, or close round the characters, a square past them each way.
    private Box Crop(RoomScene scene, IReadOnlyList<PlacedCharacter> placed)
    {
        var whole = scene.GroupExtent(placed);
        if (_options.RoomTiles == ShareOptions.WholeRoom || placed.Count == 0)
            return whole;
        var box = Box.Empty;
        foreach (var character in placed)
            box = box.Union(RoomScene.Bounds(character));
        return new Box(Math.Max(whole.MinX, MathF.Floor(box.MinX) - 1), Math.Max(whole.MinY, MathF.Floor(box.MinY) - 1),
            Math.Min(whole.MaxX, MathF.Ceiling(box.MaxX) + 1), Math.Min(whole.MaxY, MathF.Ceiling(box.MaxY) + 1));
    }

    // Draws the picture in the demo room; false while the room loads or when none is chosen.
    private bool RedrawRoom(IReadOnlyList<CreditLine> castCredits, string title)
    {
        if (ChosenRoom() is not { } room)
            return false;
        if (SceneFor(room) is not { } scene)
        {
            SizeText.Text = $"Loading the {room.Name} demo room...";
            return false;
        }
        PlaceNew();
        var placed = Placed();
        var crop = _drag?.Crop ?? Crop(scene, placed);
        var lit = _options.Lit && scene.Light != null;
        var mood = RoomMoods.Normalize(_options.Mood);
        var names = _cast.OrderBy(c => c.Member.Place?.X).ThenByDescending(c => c.Member.Place?.Y).Select(c => c.Member.Name).ToList();

        var tiles = scene.CreditsWithin(crop);
        var credits = castCredits.Concat(tiles).ToList();
        var words = new GroupPicture.Words(title, CreditLine(credits, tiles.Count > 0));
        FullCredits = CreditsText(_cast.Select(c => c.Member).ToList(), castCredits)
            + (tiles.Count > 0 ? Environment.NewLine + $"The {scene.Room.Name} demo room around them:" + Environment.NewLine
                + string.Join(Environment.NewLine, tiles.Select(c => $"- {c.Rsi}: {c.License ?? "licence not stated"}; {c.Copyright ?? "authors not stated"}")) : "");

        // The asked zoom, then each smaller one, until the picture is within bounds.
        var asked = Math.Clamp(_options.Zoom, 1, 16);
        var zoom = 1;
        foreach (var z in Zooms.Where(z => z < asked).Reverse().Prepend(asked).Append(1))
        {
            var (w, h) = ((int)((crop.MaxX - crop.MinX) * 32 * z), (int)((crop.MaxY - crop.MinY) * 32 * z));
            var size = GroupPicture.RoomSize(w, h, names, _options, words, z);
            zoom = z;
            if (size.Width <= SharePicture.MaxSide && size.Height <= SharePicture.MaxSide)
                break;
        }

        if (_roomArea is not { } drawn || drawn.Scene != scene || drawn.Lit != lit || (lit && drawn.Mood != mood) || drawn.Zoom != zoom || drawn.Crop != crop || !drawn.Cast.SequenceEqual(placed))
        {
            _roomArea?.Area.Dispose();
            using var painted = scene.PaintGroup(FloorCanvas.Plate, placed, lit, zoom, mood).Picture;
            var tile = 32 * zoom;
            var extent = scene.GroupExtent(placed);
            var area = new SKBitmap((int)((crop.MaxX - crop.MinX) * tile), (int)((crop.MaxY - crop.MinY) * tile), SKColorType.Rgba8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(area))
            {
                canvas.Clear(Space);
                canvas.DrawBitmap(painted, (extent.MinX - crop.MinX) * tile, (crop.MaxY - extent.MaxY) * tile);
            }
            _roomArea = drawn = (scene, lit, zoom, crop, placed, area, mood);
        }

        _picture?.Dispose();
        _picture = GroupPicture.ComposeRoom(drawn.Area, names, _options, words, zoom);
        _roomView = (crop, zoom, (_picture.Width - drawn.Area.Width) / 2);
        ShowPicture();
        var note = _options.Lit && scene.Light == null
            ? scene.LightProblem != null ? $"; drawn flat lit, as the light could not be worked out ({scene.LightProblem})" : "; no lamps light this room, so it is drawn flat lit"
            : "";
        SizeText.Text = $"{_picture.Width} × {_picture.Height} pixels"
            + (zoom < asked ? $" (drawn at {zoom}× to stay within {SharePicture.MaxSide} pixels)" : $" ({zoom}×)") + note;
        return true;
    }

    // The mark round the selected character, on the picture as the window shows it: in the room
    // its square lit up and a dashed line round it, in a lineup the dashed line alone.
    private void Mark(SKCanvas canvas)
    {
        MarkHover(canvas);
        if (CastList.SelectedIndex is var i && (i < 0 || i >= _cast.Count))
            return;
        if (_lineup is { } lineup && i < lineup.Places.Count)
        {
            var slot = lineup.Places[i].Sprite;
            var sprite = _cast[i].Sprite;
            var opaque = GroupPicture.Opaque(sprite);
            var (sx, sy) = (slot.Width / sprite.Width, slot.Height / sprite.Height);
            var round = new SKRect(slot.Left + opaque.Left * sx, slot.Top + opaque.Top * sy, slot.Left + opaque.Right * sx, slot.Top + opaque.Bottom * sy);
            round.Inflate(lineup.Zoom, lineup.Zoom);
            Dashes(canvas, round, lineup.Zoom);
            return;
        }
        if (_roomView is not { } view || _cast[i].Member.Place is not { } place)
            return;
        var (x, y) = _session!.CastScale(_cast[i].Member);
        var bounds = RoomScene.Bounds(new PlacedCharacter(_cast[i].Sprite, x, y, place));
        var tile = 32f * view.Zoom;
        float Left(float tx) => view.Left + (tx - view.Crop.MinX) * tile;
        float Top(float ty) => (view.Crop.MaxY - ty) * tile;
        canvas.Save();
        canvas.ClipRect(SKRect.Create(view.Left, 0, (view.Crop.MaxX - view.Crop.MinX) * tile, (view.Crop.MaxY - view.Crop.MinY) * tile));
        var square = Square(place);
        using var fill = new SKPaint { Color = Amber.WithAlpha(48) };
        canvas.DrawRect(SKRect.Create(Left(square.X), Top(square.Y + 1), tile, tile), fill);
        Dashes(canvas, new SKRect(Left(bounds.MinX), Top(bounds.MaxY), Left(bounds.MaxX), Top(bounds.MinY)), view.Zoom);
        canvas.Restore();
    }

    // A faint outline round the square under the pointer, where a click would put the selected character.
    private void MarkHover(SKCanvas canvas)
    {
        if (_hoverSquare is not { } square || _drag != null || _lineup != null || _roomView is not { } view || _scene is not { } scene
            || CastList.SelectedIndex is var i && (i < 0 || i >= _cast.Count)
            || !scene.CanStand(square.X, square.Y) || _cast[i].Member.Place is { } place && Square(place) == square)
            return;
        var tile = 32f * view.Zoom;
        var rect = SKRect.Create(view.Left + (square.X - view.Crop.MinX) * tile, (view.Crop.MaxY - square.Y - 1) * tile, tile, tile);
        using var fill = new SKPaint { Color = Amber.WithAlpha(20) };
        using var line = new SKPaint { Color = Amber.WithAlpha(110), Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, view.Zoom / 2f) };
        canvas.DrawRect(rect, fill);
        rect.Inflate(-line.StrokeWidth / 2, -line.StrokeWidth / 2);
        canvas.DrawRect(rect, line);
    }

    private static void Dashes(SKCanvas canvas, SKRect round, int zoom)
    {
        // A paint does not dispose its path effect.
        using var dash = SKPathEffect.CreateDash([3f * zoom, 2f * zoom], 0);
        using var dashes = new SKPaint { Color = Amber, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, zoom / 2f), PathEffect = dash };
        canvas.DrawRect(round, dashes);
    }

    // ----- Picking and dragging characters in the picture -----

    // A point of the picture under the pointer, in the room's tiles; null outside the room.
    private Vector2? PointAt(PointerEventArgs e)
    {
        if (_options.Layout != GroupLayout.DemoRoom || _roomView is not { } view || _picture == null || PictureImage.Bounds.Width <= 0)
            return null;
        var position = e.GetPosition(PictureImage);
        var px = position.X * _picture.Width / PictureImage.Bounds.Width;
        var py = position.Y * _picture.Height / PictureImage.Bounds.Height;
        var tile = 32.0 * view.Zoom;
        return new Vector2((float)(view.Crop.MinX + (px - view.Left) / tile), (float)(view.Crop.MaxY - py / tile));
    }

    // The character drawn on top at a point: the last in the game's order whose picture is not clear there.
    private int? CharacterAt(Vector2 point)
    {
        int? found = null;
        var order = _cast.Select((c, i) => (c, i)).Where(x => x.c.Member.Place != null)
            .OrderBy(x => -(x.c.Member.Place!.Value.Y - 0.5f)).ThenBy(x => x.i);
        foreach (var ((member, sprite), index) in order)
        {
            var (sx, sy) = _session!.CastScale(member);
            var bounds = RoomScene.Bounds(new PlacedCharacter(sprite, sx, sy, member.Place!.Value));
            if (point.X < bounds.MinX || point.X >= bounds.MaxX || point.Y <= bounds.MinY || point.Y > bounds.MaxY)
                continue;
            var x = (int)((point.X - bounds.MinX) / (bounds.MaxX - bounds.MinX) * sprite.Width);
            var y = (int)((bounds.MaxY - point.Y) / (bounds.MaxY - bounds.MinY) * sprite.Height);
            if (sprite.GetPixel(Math.Clamp(x, 0, sprite.Width - 1), Math.Clamp(y, 0, sprite.Height - 1)).Alpha > 0)
                found = index;
        }
        return found;
    }

    // The character of a lineup drawn on top at a point of the window: the last in the cast whose picture is not clear there.
    private int? LineupCharacterAt(PointerEventArgs e)
    {
        if (_lineup is not { } lineup || _picture == null || PictureImage.Bounds.Width <= 0)
            return null;
        var position = e.GetPosition(PictureImage);
        var px = (float)(position.X * _picture.Width / PictureImage.Bounds.Width);
        var py = (float)(position.Y * _picture.Height / PictureImage.Bounds.Height);
        for (var i = Math.Min(_cast.Count, lineup.Places.Count) - 1; i >= 0; i--)
        {
            var place = lineup.Places[i].Sprite;
            var sprite = _cast[i].Sprite;
            if (!place.Contains(px, py))
                continue;
            var x = (int)((px - place.Left) / place.Width * sprite.Width);
            var y = (int)((py - place.Top) / place.Height * sprite.Height);
            if (sprite.GetPixel(Math.Clamp(x, 0, sprite.Width - 1), Math.Clamp(y, 0, sprite.Height - 1)).Alpha > 0)
                return i;
        }
        return null;
    }

    private void OnPicturePressed(object? sender, PointerPressedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(PictureImage).Properties;
        if (buttons.IsRightButtonPressed || buttons.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            if (TargetCharacter(e) is { } turned)
            {
                TurnCharacter(turned, 1);
                e.Handled = true;
            }
            return;
        }
        if (_lineup != null && buttons.IsLeftButtonPressed)
        {
            // A lineup's characters are picked by clicking, not moved: their order places them.
            if (LineupCharacterAt(e) is { } picked)
            {
                CastList.SelectedIndex = picked;
                e.Handled = true;
            }
            return;
        }
        if (PointAt(e) is not { } point || !buttons.IsLeftButtonPressed || _roomView is not { } view)
            return;
        _hoverSquare = null;
        if (CharacterAt(point) is { } index)
        {
            // A character clicked is picked, and moves with the pointer from where it was taken.
            CastList.SelectedIndex = index;
            _drag = (index, _cast[index].Member.Place!.Value - point, view.Crop, _cast[index].Member.Place!.Value, false);
        }
        else
        {
            // A square clicked takes the character picked, which then moves on with the pointer.
            var selected = CastList.SelectedIndex;
            var place = Snap(point, e.KeyModifiers);
            if (selected < 0 || selected >= _cast.Count || _cast[selected].Member.Place is not { } from || !CanPlace(place))
                return;
            _drag = (selected, Vector2.Zero, view.Crop, place, false);
            var swapped = PlaceAt(selected, from, place, e.KeyModifiers);
            if (Square(place) != Square(from))
            {
                Sit(selected, e.KeyModifiers);
                if (swapped is { } other)
                    Sit(other, e.KeyModifiers);
            }
        }
        e.Pointer.Capture(PictureImage);
        e.Handled = true;
        Redraw();
    }

    // The character to turn on a right-click or wheel step: the one being dragged, else the one
    // under the pointer (picked too), else the one already picked.
    private int? TargetCharacter(PointerEventArgs e)
    {
        if (_drag is { } drag && drag.Index < _cast.Count)
            return drag.Index;
        int? under = _lineup != null ? LineupCharacterAt(e) : PointAt(e) is { } point ? CharacterAt(point) : null;
        if (under is { } picked)
        {
            CastList.SelectedIndex = picked;
            return picked;
        }
        return CastList.SelectedIndex is var selected && selected >= 0 && selected < _cast.Count ? selected : null;
    }

    // Turns a character by quarter-turns clockwise (positive) or counter-clockwise (negative).
    private void TurnCharacter(int index, int steps)
    {
        if (_session == null || index < 0 || index >= _cast.Count || steps == 0)
            return;
        var (member, sprite) = _cast[index];
        var at = Array.IndexOf(Clockwise, member.Facing);
        var facing = Clockwise[((at < 0 ? 0 : at) + (steps % 4) + 4) % 4];
        if (facing == member.Facing)
            return;
        member = member with { Facing = facing };
        var drawn = _session.RenderCast(member, _seconds);
        sprite.Dispose();
        _cast[index] = (member, drawn);
        if (_drag is { } drag && drag.Index == index)
            _drag = drag with { Rotated = true };
        RefreshList(CastList.SelectedIndex);
        Redraw();
    }

    private void OnPictureWheel(object? sender, PointerWheelEventArgs e)
    {
        var steps = e.Delta.Y < 0 ? 1 : e.Delta.Y > 0 ? -1 : 0;
        if (steps == 0 || TargetCharacter(e) is not { } index)
            return;
        TurnCharacter(index, steps);
        e.Handled = true;
    }

    // The place for the pointer at a point: the middle of its square, or with Shift the nearest half square.
    private static Vector2 Snap(Vector2 to, KeyModifiers modifiers) => modifiers.HasFlag(KeyModifiers.Shift)
        ? new Vector2(MathF.Round(to.X * 2) / 2, MathF.Round(to.Y * 2) / 2)
        : new Vector2(MathF.Floor(to.X) + 0.5f, MathF.Floor(to.Y) + 0.5f);

    // Stands a character at a place; on a whole square another stands on, the two change places
    // and the other's index is returned. With Shift, characters may stand as close as they like.
    private int? PlaceAt(int index, Vector2 from, Vector2 place, KeyModifiers modifiers)
    {
        int? swapped = null;
        if (!modifiers.HasFlag(KeyModifiers.Shift) && StandingOn(Square(place), index) is { } other && Square(from) != Square(place))
        {
            _cast[other] = (_cast[other].Member with { Place = from }, _cast[other].Sprite);
            swapped = other;
        }
        _cast[index] = (_cast[index].Member with { Place = place }, _cast[index].Sprite);
        return swapped;
    }

    // A character put on a seat's square, a whole square, turns the seat's way, as one buckled to
    // it does in the game: it is parented to the seat with no turn of its own
    // (Content.Shared/Buckle/SharedBuckleSystem.Buckle.cs, Buckle). It is drawn again only then.
    private void Sit(int index, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Shift) || _scene is not { } scene || _session == null || index >= _cast.Count
            || _cast[index].Member.Place is not { } place)
            return;
        var (x, y) = Square(place);
        if (scene.SeatFacing(x, y) is not { } facing || facing == _cast[index].Member.Facing)
            return;
        var (member, sprite) = _cast[index];
        member = member with { Facing = facing };
        var drawn = _session.RenderCast(member, _seconds);
        sprite.Dispose();
        _cast[index] = (member, drawn);
        RefreshList(CastList.SelectedIndex);
    }

    private void OnPictureMoved(object? sender, PointerEventArgs e)
    {
        if (_drag is not { } drag)
        {
            // Only the outline is drawn again, and only when the pointer reaches another square.
            var square = _options.Layout == GroupLayout.DemoRoom && PointAt(e) is { } at ? Square(at) : ((int X, int Y)?)null;
            if (square != _hoverSquare)
            {
                _hoverSquare = square;
                ShowPicture();
            }
            return;
        }
        if (PointAt(e) is not { } point || drag.Index != CastList.SelectedIndex)
            return;
        // Whole squares, or with Shift, half squares; the others make way only when it is let go.
        MoveSelected(Snap(point + drag.Offset, e.KeyModifiers));
    }

    private void OnPictureReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_drag is not { } drag)
            return;
        _drag = null;
        e.Pointer.Capture(null);
        if (drag.Index < _cast.Count && _cast[drag.Index].Member.Place is { } place && Square(place) != Square(drag.Origin))
        {
            var swapped = PlaceAt(drag.Index, drag.Origin, place, e.KeyModifiers);
            if (!drag.Rotated)
                Sit(drag.Index, e.KeyModifiers);
            if (swapped is { } other)
                Sit(other, e.KeyModifiers);
        }
        Redraw();
    }

    private void OnPictureExited(object? sender, PointerEventArgs e)
    {
        if (_hoverSquare == null)
            return;
        _hoverSquare = null;
        ShowPicture();
    }
}
