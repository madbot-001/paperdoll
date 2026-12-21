// The tile, edge and decal drawing follows RobustToolbox (Robust.Client/Graphics/Clyde/Clyde.GridRendering.cs,
// Robust.Client/Graphics/Drawing/DrawingHandleWorld.cs), Copyright (c) 2019 Space Station 14 Contributors,
// and Space Station 14 (Content.Client/Decals/Overlays/DecalOverlay.cs), Copyright (c) 2017-2026 Space
// Wizards Federation; both MIT licence. See THIRD-PARTY-NOTICES.md.

using System.Numerics;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Lighting;
using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.Core.Rooms;

/// <summary>A tile of a room as drawn: its square, the tile, and its picture (no strip: a plain plate).</summary>
public sealed record RoomTile(int X, int Y, FloorTile Tile, TilePicture Picture);

/// <summary>
/// A room's pictures at 32 pixels a tile: what is drawn under the character and what is drawn over
/// it, and where the top-left corner of the character's square falls in them, in pixels. Whoever
/// holds it disposes it; one that is handed on to outlive its holder goes as a <see cref="Copy"/>.
/// </summary>
public sealed record RoomPicture(SKImage Below, SKImage Above, int StandLeft, int StandTop) : IDisposable
{
    /// <summary>The same pictures, of their own, for a holder that may outlive this one's.</summary>
    public RoomPicture Copy() => this with { Below = CopyOf(Below), Above = CopyOf(Above) };

    private static SKImage CopyOf(SKImage image)
    {
        using var pixels = SKBitmap.FromImage(image);
        return SKImage.FromBitmap(pixels);
    }

    public void Dispose()
    {
        Below.Dispose();
        Above.Dispose();
    }

    /// <summary>The light the pictures are lit by; null when they are drawn flat lit.</summary>
    public LightField? Light { get; init; }

    /// <summary>The centre of the character's square, in tiles.</summary>
    public Vector2 StandCentre { get; init; }

    /// <summary>
    /// A copy of the character's picture, premultiplied, lit by <see cref="Light"/> where it stands:
    /// centred on its square, each of its pixels <paramref name="scaleX"/> by <paramref name="scaleY"/>
    /// of a room's pixel; what a <see cref="CharacterBitmap"/>'s unshaded layers drew keeps its colour.
    /// Without a light it is only copied. The caller disposes it.
    /// </summary>
    public SKBitmap LightCharacter(SKBitmap sprite, float scaleX, float scaleY) => LightAt(Light, sprite, scaleX, scaleY, StandCentre);

    /// <summary>
    /// As <see cref="LightCharacter(SKBitmap, float, float)"/>, for a character centred on
    /// <paramref name="centre"/> (in tiles) and lit by <paramref name="light"/>, if any.
    /// </summary>
    public static SKBitmap LightAt(LightField? light, SKBitmap sprite, float scaleX, float scaleY, Vector2 centre)
    {
        var lit = new SKBitmap(sprite.Width, sprite.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(lit))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(sprite, 0, 0);
        }
        if (light != null)
        {
            var width = scaleX / SpriteMath.PixelsPerTile;
            var height = scaleY / SpriteMath.PixelsPerTile;
            light.LightPicture(lit, centre.X - sprite.Width * width / 2, centre.Y + sprite.Height * height / 2, width, height,
                (sprite as CharacterBitmap)?.Unshaded);
        }
        return lit;
    }
}

/// <summary>
/// A character to stand in a room: its picture (a <see cref="CharacterBitmap"/> keeps its unshaded
/// layers' colour when lit), drawn <paramref name="ScaleX"/> by <paramref name="ScaleY"/> of a room's
/// pixel each, centred on <paramref name="Place"/>, the middle of its square, in tiles.
/// </summary>
public sealed record PlacedCharacter(SKBitmap Sprite, float ScaleX, float ScaleY, Vector2 Place);

/// <summary>
/// A room drawn with several characters in it, <paramref name="Zoom"/> pixels to a room's pixel;
/// its top-left corner is the north-west corner of <paramref name="Extent"/>, in tiles.
/// </summary>
public sealed record GroupRoomPicture(SKBitmap Picture, Box Extent, int Zoom);

/// <summary>
/// A room ready to draw, with every picture read: its tiles, the edges they throw, its decals and
/// entities in the game's order (tiles, edges, decals, then entities by draw depth, y-sort and
/// place in the file), and each picture's credit. The character stands among the entities as a
/// mob on <see cref="Room.Stand"/>, so <see cref="Paint"/> draws two pictures, under and over it.
/// </summary>
/// <remarks>
/// The scene owns the pictures it decoded itself and disposes them. The loose pictures and the
/// tiles' pictures it is given are lent: whoever lent them disposes them, only once every scene
/// drawing them has been disposed. Disposing waits for a drawing under way; drawing after that
/// throws <see cref="ObjectDisposedException"/>, while what needs no picture (the extent, credits,
/// light) still answers.
/// </remarks>
public sealed class RoomScene : IDisposable
{
    private readonly IReadOnlyDictionary<string, SKImage> _images;
    // The images decoded here, which this scene disposes.
    private readonly IReadOnlyList<SKImage> _owned;
    // Held while drawing and while disposing, so the pictures never go mid-drawing.
    private readonly Lock _drawing = new();

    private RoomScene(IReadOnlyDictionary<string, SKImage> images, IReadOnlyList<SKImage> owned) => (_images, _owned) = (images, owned);

    /// <summary>Whether the scene has let go of its pictures and can no longer be drawn.</summary>
    public bool IsDisposed { get; private set; }

    public void Dispose()
    {
        lock (_drawing)
        {
            if (IsDisposed)
                return;
            IsDisposed = true;
            foreach (var image in _owned)
                image.Dispose();
            _floor?.Picture.Dispose();
            _floor = null;
            foreach (var lit in _litItems.Values)
                lit?.Image.Dispose();
            _litItems.Clear();
            _litItemsLight = null;
        }
    }

    /// <summary>The fork commit the pictures were read from.</summary>
    public required string Commit { get; init; }

    public required Room Room { get; init; }

    public required IReadOnlyList<RoomTile> Tiles { get; init; }

    public required IReadOnlyList<DrawItem> Edges { get; init; }

    /// <summary>The decals' pictures, in the order they are drawn: z-index, then the room file's order.</summary>
    public required IReadOnlyList<DrawItem> Decals { get; init; }

    /// <summary>The entities that draw something, in the order they are drawn, each with its prototype, position and rotation.</summary>
    public required IReadOnlyList<EntityVisual> Entities { get; init; }

    /// <summary>The light over <see cref="Extent"/> at round start; null when no light shines or it could not be worked out.</summary>
    public LightField? Light { get; private set; }

    // Mood-shaped light fields derived from Light, kept per mood so switching moods never recomputes shadows.
    private readonly Lock _moodsLock = new();
    private readonly Dictionary<RoomMood, LightField> _moodLights = [];

    /// <summary>The room's light shaped for <paramref name="mood"/>; null when no light shines in the room.</summary>
    public LightField? LightFor(RoomMood mood)
    {
        if (Light == null)
            return null;
        if (mood == RoomMood.Normal || !Enum.IsDefined(mood))
            return Light;
        lock (_moodsLock)
        {
            if (!_moodLights.TryGetValue(mood, out var shaped))
                _moodLights[mood] = shaped = Light.WithMood(mood);
            return shaped;
        }
    }

    /// <summary>Why the room's light could not be worked out, or null.</summary>
    public string? LightProblem { get; private set; }

    /// <summary>The squares no character may stand on, as <see cref="RoomPlan.Blocked"/>.</summary>
    public IReadOnlySet<(int X, int Y)> Blocked { get; init; } = new HashSet<(int X, int Y)>();

    /// <summary>The seats' squares and how each seat is turned, as <see cref="RoomPlan.Seats"/>.</summary>
    public IReadOnlyDictionary<(int X, int Y), double> Seats { get; init; } = new Dictionary<(int X, int Y), double>();

    /// <summary>The way a character sat on a square faces, as the seat there is turned; null when no seat is there.</summary>
    public Direction? SeatFacing(int x, int y) => Seats.TryGetValue((x, y), out var rotation) ? SpriteMath.ForState(4, SpriteMath.Positive(rotation)) : null;

    /// <summary>Whether a character may stand on a square: one of the room's tiles, not blocked.</summary>
    public bool CanStand(int x, int y) => Room.TileAt(x, y) != null && !Blocked.Contains((x, y));

    /// <summary>
    /// Puts the plan's pictures together. <paramref name="rsiFile"/> gives an RSI file's bytes (null
    /// when the fork lacks it), <paramref name="picture"/> a loose picture with its credit, and
    /// <paramref name="tile"/> a tile prototype's picture; those two are lent, never disposed by
    /// the scene. A file that is missing or cannot be read leaves out what draws from it.
    /// </summary>
    public static RoomScene Build(RoomPlan plan, string commit, Func<string, byte[]?> rsiFile,
        Func<string, (SKImage? Image, CreditLine Credit)?> picture, Func<string, TilePicture> tile)
    {
        var metas = new Dictionary<string, RsiMeta?>(StringComparer.Ordinal);
        var images = new Dictionary<string, SKImage>(StringComparer.Ordinal);
        var owned = new List<SKImage>();
        var credits = new Dictionary<string, CreditLine>(StringComparer.Ordinal);

        RsiMeta? Meta(string rsi)
        {
            if (metas.TryGetValue(rsi, out var known))
                return known;
            RsiMeta? meta = null;
            if (rsiFile(rsi + "/meta.json") is { } json)
            {
                try
                {
                    meta = RsiMeta.Parse(json);
                }
                catch (Exception e) when (e is System.Text.Json.JsonException or FormatException or InvalidOperationException)
                {
                    // A broken meta.json draws nothing from its folder.
                }
            }
            credits[rsi] = new CreditLine(rsi, meta?.License, meta?.Copyright);
            return metas[rsi] = meta;
        }

        // Each PNG is decoded once, however many things draw from it.
        (int Width, int Height)? Size(string path)
        {
            if (images.TryGetValue(path, out var known))
                return (known.Width, known.Height);
            SKImage? image;
            if (plan.Pictures.Contains(path))
            {
                var loose = picture(path);
                image = loose?.Image;
                if (loose is { } found)
                    credits[path] = found.Credit;
            }
            else
            {
                image = Decode(rsiFile(path));
                if (image != null)
                    owned.Add(image);
            }
            if (image == null)
                return null;
            images[path] = image;
            return (image.Width, image.Height);
        }

        CreditLine Credit(string path) => credits.GetValueOrDefault(path) ?? new CreditLine(path, null, null);

        foreach (var entity in plan.Entities)
            EntityComposer.Compose(entity, Meta, Size, Credit);
        var entities = plan.Entities.Where(e => e.Items.Count > 0).ToList();
        entities.Sort(EntityVisual.DrawOrder);

        var decals = new List<(int Z, int Number, DrawItem Item)>();
        for (var i = 0; i < plan.Decals.Count; i++)
        {
            if (DecalItem(plan.Decals[i], Meta, Size, Credit) is { } item)
                decals.Add((plan.Decals[i].Decal.Z, i, item));
        }

        var edges = new List<DrawItem>();
        foreach (var edge in plan.Edges)
        {
            if (Size(edge.Texture) is not { } size)
                continue;
            // Each edge sprite is turned counter-clockwise by its direction's angle and lies on the
            // tile that receives it.
            edges.Add(new DrawItem
            {
                Image = edge.Texture,
                Width = size.Width,
                Height = size.Height,
                Transform = SpriteMath.PixelsToCentred(size.Width, size.Height)
                    * Matrix3x2.CreateRotation((float)edge.Angle)
                    * Matrix3x2.CreateTranslation(edge.X + 0.5f, edge.Y + 0.5f),
                Credit = Credit(edge.Texture),
            });
        }

        var scene = new RoomScene(images, owned)
        {
            Commit = commit,
            Room = plan.Room,
            Tiles = plan.Room.Tiles.OrderBy(t => t.Key.Y).ThenBy(t => t.Key.X)
                .Select(t => new RoomTile(t.Key.X, t.Key.Y, new FloorTile(t.Value, 0, 0), tile(t.Value)))
                .ToList(),
            Edges = edges,
            Decals = decals.OrderBy(d => d.Z).ThenBy(d => d.Number).Select(d => d.Item).ToList(),
            Entities = entities,
            LightProblem = plan.LightProblem,
            Blocked = plan.Blocked,
            Seats = plan.Seats,
        };
        // Worked out once, with the pictures, so drawing the room again never does it again.
        if (plan.LightProblem == null && plan.Lights.Count > 0)
        {
            try
            {
                scene.Light = LightField.Compute(scene.Extent(), plan.Lights, plan.Occluders, (x, y) => !plan.Roofed.Contains((x, y)));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or OutOfMemoryException or AggregateException)
            {
                scene.LightProblem = e.Message;
            }
        }
        return scene;
    }

    /// <summary>
    /// A decal's picture: frame 0 of its RSI state facing south, or its texture, tinted by its
    /// colour, with its bottom-left corner at its position and turned about its centre
    /// (DecalOverlay.cs; DrawingHandleWorld.DrawTexture turns the quad about its centre).
    /// </summary>
    private static DrawItem? DecalItem(PlannedDecal decal, Func<string, RsiMeta?> metas, Func<string, (int Width, int Height)?> size, Func<string, CreditLine> credit)
    {
        RsiMeta? meta = null;
        RsiState? state = null;
        string image;
        int width, height;
        if (decal is { Rsi: { } rsi, State: { } stateName })
        {
            image = EntityComposer.StatePath(rsi, stateName);
            if (metas(rsi) is not { } m || !m.States.TryGetValue(stateName, out state) || size(image) is null)
                return null;
            (meta, width, height) = (m, m.FrameWidth, m.FrameHeight);
        }
        else if (decal.Texture is { } texture && size(texture) is { } textureSize)
            (image, width, height) = (texture, textureSize.Width, textureSize.Height);
        else
            return null;

        var w = width / SpriteMath.PixelsPerTile;
        var h = height / SpriteMath.PixelsPerTile;
        var color = decal.Decal.Color;
        return new DrawItem
        {
            Image = image,
            Width = width,
            Height = height,
            Transform = SpriteMath.PixelsToCentred(width, height)
                * Matrix3x2.CreateRotation((float)decal.Decal.Angle)
                * Matrix3x2.CreateTranslation(decal.Decal.X + w / 2, decal.Decal.Y + h / 2),
            Tint = color == Rgba.White ? null : color,
            Meta = meta,
            State = state,
            Credit = credit(decal.Rsi ?? image),
        };
    }

    // A picture that cannot be decoded is left out.
    private static SKImage? Decode(byte[]? png)
    {
        if (png == null)
            return null;
        try
        {
            using var bitmap = SKBitmap.Decode(png);
            return bitmap == null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether an entity draws over the character, which stands on <see cref="Room.Stand"/> as one
    /// more entity at the Mobs depth, its 32-pixel frame on its square (so its y-sort key is the
    /// square's south edge), after every entity of the same depth and key.
    /// </summary>
    public bool OverCharacter(EntityVisual entity) =>
        EntityVisual.Order(entity.DrawDepth, entity.SortY, entity.Index, DrawDepths.Mobs, -Room.Stand.Y, int.MaxValue) > 0;

    /// <summary>How far past the room's tiles, in tiles, the pictures reach at most; anything further is cut off.</summary>
    public const int PictureMargin = 4;

    /// <summary>
    /// What the scene covers, in tiles: the room's squares and every picture drawn, rounded out to
    /// whole tiles, and no more than <see cref="PictureMargin"/> past the squares however big a
    /// sprite is, so the picture stays small.
    /// </summary>
    public Box Extent()
    {
        var box = new Box(0, 0, Room.Width, Room.Height);
        foreach (var item in Edges.Concat(Decals).Concat(Entities.SelectMany(e => e.Items)))
            box = box.Union(item.Bounds);
        return new Box(
            Math.Max(-PictureMargin, MathF.Floor(box.MinX)), Math.Max(-PictureMargin, MathF.Floor(box.MinY)),
            Math.Min(Room.Width + PictureMargin, MathF.Ceiling(box.MaxX)), Math.Min(Room.Height + PictureMargin, MathF.Ceiling(box.MaxY)));
    }

    /// <summary>
    /// Draws the room at 32 pixels a tile: tiles (a tile without a picture as a <paramref name="plate"/>),
    /// their edges and the decals, then the entities, those under the character in one picture and
    /// those over it in the other. Nothing else is drawn; the pictures are transparent there.
    /// When <paramref name="lit"/> and the room has a <see cref="Light"/>, each picture is lit by it
    /// shaped for <paramref name="mood"/> as it is drawn, in the game's order, except <c>unshaded</c>
    /// layers, which keep their colour.
    /// </summary>
    public RoomPicture Paint(SKColor plate, bool lit = false, RoomMood mood = RoomMood.Normal)
    {
        lock (_drawing)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            return PaintNow(plate, lit, mood);
        }
    }

    private RoomPicture PaintNow(SKColor plate, bool lit, RoomMood mood)
    {
        var light = lit ? LightFor(mood) : null;
        var extent = Extent();
        var width = (int)(extent.MaxX - extent.MinX) * (int)SpriteMath.PixelsPerTile;
        var height = (int)(extent.MaxY - extent.MinY) * (int)SpriteMath.PixelsPerTile;
        // World tiles (+y north) to picture pixels (+y down).
        var view = new Matrix3x2(SpriteMath.PixelsPerTile, 0, 0, -SpriteMath.PixelsPerTile, -extent.MinX * SpriteMath.PixelsPerTile, extent.MaxY * SpriteMath.PixelsPerTile);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest);
        using var paint = new SKPaint { IsAntialias = false };

        using var below = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(below))
        {
            canvas.Clear(SKColors.Transparent);
            var size = SpriteMath.PixelsPerTile;
            foreach (var tile in Tiles)
            {
                var x = (tile.X - extent.MinX) * size;
                var y = (extent.MaxY - tile.Y - 1) * size;
                if (!tile.Picture.Draw(canvas, tile.Tile, x, y, size, sampling, paint))
                {
                    paint.Color = plate;
                    canvas.DrawRect(x, y, size, size, paint);
                }
            }
            foreach (var item in Edges.Concat(Decals))
                PaintItem(canvas, view, item, sampling);
            // Tiles, edges and decals are all shaded, so they are lit together.
            canvas.Flush();
            light?.LightPicture(below, extent.MinX, extent.MaxY, 1 / SpriteMath.PixelsPerTile, 1 / SpriteMath.PixelsPerTile);
            foreach (var item in Entities.Where(e => !OverCharacter(e)).SelectMany(e => e.Items))
                PaintItem(canvas, view, item, sampling, light, extent);
        }

        using var above = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(above))
        {
            canvas.Clear(SKColors.Transparent);
            foreach (var item in Entities.Where(OverCharacter).SelectMany(e => e.Items))
                PaintItem(canvas, view, item, sampling, light, extent);
        }

        var standLeft = (int)((Room.Stand.X - extent.MinX) * SpriteMath.PixelsPerTile);
        var standTop = (int)((extent.MaxY - Room.Stand.Y - 1) * SpriteMath.PixelsPerTile);
        return new RoomPicture(SKImage.FromBitmap(below), SKImage.FromBitmap(above), standLeft, standTop)
        {
            Light = light,
            StandCentre = new Vector2(Room.Stand.X + 0.5f, Room.Stand.Y + 0.5f),
        };
    }

    /// <summary>
    /// What a character on its square covers, in tiles: its picture, centred on the square's middle.
    /// </summary>
    public static Box Bounds(PlacedCharacter character)
    {
        var width = character.Sprite.Width * character.ScaleX / SpriteMath.PixelsPerTile;
        var height = character.Sprite.Height * character.ScaleY / SpriteMath.PixelsPerTile;
        return new Box(character.Place.X - width / 2, character.Place.Y - height / 2, character.Place.X + width / 2, character.Place.Y + height / 2);
    }

    /// <summary>
    /// What <see cref="PaintGroup"/> draws with these characters, in tiles: <see cref="Extent"/>
    /// and every character, rounded out to whole tiles.
    /// </summary>
    public Box GroupExtent(IEnumerable<PlacedCharacter> cast)
    {
        var box = Extent();
        foreach (var character in cast)
            box = box.Union(Bounds(character));
        return new Box(MathF.Floor(box.MinX), MathF.Floor(box.MinY), MathF.Ceiling(box.MaxX), MathF.Ceiling(box.MaxY));
    }

    /// <summary>
    /// Draws the room with several characters standing in it, <paramref name="zoom"/> pixels to a
    /// room's pixel, in one picture: the tiles, edges and decals once, then the entities and the
    /// characters together in the game's order. Each character is a mob at the Mobs depth, its
    /// y-sort key its square's south edge, after every entity of the same depth and key (as
    /// <see cref="OverCharacter"/> has it for one), so a counter a row south of one character
    /// draws over it and under a character south of the counter. When <paramref name="lit"/>,
    /// each character is lit where it stands, its unshaded layers keeping their colour. The tiles,
    /// edges, decals and entities are lit at 32 pixels a tile, as <see cref="Paint"/> lights them,
    /// and kept, so drawing again with the characters moved lights only the characters.
    /// </summary>
    public GroupRoomPicture PaintGroup(SKColor plate, IReadOnlyList<PlacedCharacter> cast, bool lit = false, int zoom = 1, RoomMood mood = RoomMood.Normal)
    {
        lock (_drawing)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            return PaintGroupNow(plate, cast, lit, zoom, mood);
        }
    }

    private GroupRoomPicture PaintGroupNow(SKColor plate, IReadOnlyList<PlacedCharacter> cast, bool lit, int zoom, RoomMood mood)
    {
        var light = lit ? LightFor(mood) : null;
        var extent = GroupExtent(cast);
        var size = SpriteMath.PixelsPerTile * zoom;
        var width = (int)((extent.MaxX - extent.MinX) * size);
        var height = (int)((extent.MaxY - extent.MinY) * size);
        var view = new Matrix3x2(size, 0, 0, -size, -extent.MinX * size, extent.MaxY * size);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest);

        var picture = new SKBitmap(Math.Max(1, width), Math.Max(1, height), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(picture);
        canvas.Clear(SKColors.Transparent);
        // The tiles, edges and decals never move with the characters: drawn and lit once at 32
        // pixels a tile, as Paint draws them, and laid down scaled up whole pixel by whole pixel.
        canvas.DrawImage(Floor(plate, light, extent), SKRect.Create(width, height), sampling, null);

        // The characters among the entities, each after the entities of its depth and key, in cast order among themselves.
        var order = Entities.Select((e, i) => (Depth: e.DrawDepth, Sort: e.SortY, Index: e.Index, Entity: (EntityVisual?)e, Character: -1))
            .Concat(cast.Select((c, i) => (Depth: DrawDepths.Mobs, Sort: -(c.Place.Y - 0.5f), Index: int.MaxValue - cast.Count + i, Entity: (EntityVisual?)null, Character: i)))
            .ToList();
        order.Sort((a, b) => EntityVisual.Order(a.Depth, a.Sort, a.Index, b.Depth, b.Sort, b.Index));
        foreach (var (_, _, _, entity, index) in order)
        {
            if (entity != null)
            {
                foreach (var item in entity.Items)
                {
                    if (light != null && !item.Unshaded)
                        PaintLitItem(canvas, item, sampling, light, extent, size);
                    else
                        PaintItem(canvas, view, item, sampling);
                }
                continue;
            }
            var character = cast[index];
            using var shown = RoomPicture.LightAt(light, character.Sprite, character.ScaleX, character.ScaleY, character.Place);
            var bounds = Bounds(character);
            using var image = SKImage.FromBitmap(shown);
            canvas.DrawImage(image, SKRect.Create((bounds.MinX - extent.MinX) * size, (extent.MaxY - bounds.MaxY) * size,
                (bounds.MaxX - bounds.MinX) * size, (bounds.MaxY - bounds.MinY) * size), sampling, null);
        }
        return new GroupRoomPicture(picture, extent, zoom);
    }

    // The tiles, their edges and the decals over an extent at 32 pixels a tile, lit when there is
    // a light, as last drawn: a drag moves only the characters, so the same is asked for again.
    private (SKColor Plate, LightField? Light, Box Extent, SKImage Picture)? _floor;

    private SKImage Floor(SKColor plate, LightField? light, Box extent)
    {
        if (_floor is { } kept && kept.Plate == plate && kept.Light == light && kept.Extent == extent)
            return kept.Picture;
        _floor?.Picture.Dispose();
        _floor = null;
        var size = SpriteMath.PixelsPerTile;
        var view = new Matrix3x2(size, 0, 0, -size, -extent.MinX * size, extent.MaxY * size);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest);
        using var paint = new SKPaint { IsAntialias = false };
        using var floor = new SKBitmap(Math.Max(1, (int)((extent.MaxX - extent.MinX) * size)), Math.Max(1, (int)((extent.MaxY - extent.MinY) * size)),
            SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(floor))
        {
            canvas.Clear(SKColors.Transparent);
            foreach (var tile in Tiles)
            {
                var x = (tile.X - extent.MinX) * size;
                var y = (extent.MaxY - tile.Y - 1) * size;
                if (!tile.Picture.Draw(canvas, tile.Tile, x, y, size, sampling, paint))
                {
                    paint.Color = plate;
                    canvas.DrawRect(x, y, size, size, paint);
                }
            }
            foreach (var item in Edges.Concat(Decals))
                PaintItem(canvas, view, item, sampling);
            canvas.Flush();
        }
        light?.LightPicture(floor, extent.MinX, extent.MaxY, 1 / size, 1 / size);
        var image = SKImage.FromBitmap(floor);
        _floor = (plate, light, extent, image);
        return image;
    }

    // Each shaded entity picture lit at 32 pixels a tile, as Paint lights it, with the pixel of
    // the world its top-left corner falls on; it never moves, so a drag draws it from here.
    // Rebuilt when the light field (such as the lighting mood) changes, disposing the previous ones.
    private LightField? _litItemsLight;
    private readonly Dictionary<DrawItem, (SKImage Image, int Left, int Top)?> _litItems = [];

    // An entity's picture lit where it stands, laid down scaled up whole pixel by whole pixel.
    private void PaintLitItem(SKCanvas canvas, DrawItem item, SKSamplingOptions sampling, LightField light, Box extent, float size)
    {
        if (!ReferenceEquals(_litItemsLight, light))
        {
            foreach (var old in _litItems.Values)
                old?.Image.Dispose();
            _litItems.Clear();
            _litItemsLight = light;
        }
        if (!_litItems.TryGetValue(item, out var lit))
            _litItems[item] = lit = LightItem(item, sampling, light);
        if (lit is not { } found)
            return;
        var tile = SpriteMath.PixelsPerTile;
        var scale = size / tile;
        canvas.DrawImage(found.Image, SKRect.Create((found.Left / tile - extent.MinX) * size, (extent.MaxY + found.Top / tile) * size,
            found.Image.Width * scale, found.Image.Height * scale), sampling, null);
    }

    private (SKImage Image, int Left, int Top)? LightItem(DrawItem item, SKSamplingOptions sampling, LightField light)
    {
        var size = SpriteMath.PixelsPerTile;
        var bounds = item.Bounds;
        // In the world's pixels, +y down.
        var left = (int)MathF.Floor(bounds.MinX * size);
        var right = (int)MathF.Ceiling(bounds.MaxX * size);
        var top = (int)MathF.Floor(-bounds.MaxY * size);
        var bottom = (int)MathF.Ceiling(-bounds.MinY * size);
        if (right <= left || bottom <= top)
            return null;
        using var layer = new SKBitmap(right - left, bottom - top, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var layerCanvas = new SKCanvas(layer))
        {
            layerCanvas.Clear(SKColors.Transparent);
            PaintItem(layerCanvas, new Matrix3x2(size, 0, 0, -size, -left, -top), item, sampling);
        }
        light.LightPicture(layer, left / size, -top / size, 1 / size, 1 / size);
        return (SKImage.FromBitmap(layer), left, top);
    }

    // An entity's picture, lit when there is a light and it is shaded: drawn on its own over the
    // pixels it covers, lit there, then laid on the canvas, so that what is under it keeps its own light.
    private void PaintItem(SKCanvas canvas, Matrix3x2 view, DrawItem item, SKSamplingOptions sampling, LightField? light, Box extent, float size = SpriteMath.PixelsPerTile)
    {
        if (light == null || item.Unshaded)
        {
            PaintItem(canvas, view, item, sampling);
            return;
        }
        var bounds = item.Bounds;
        var info = canvas.DeviceClipBounds;
        var left = (int)Math.Clamp(MathF.Floor((bounds.MinX - extent.MinX) * size), info.Left, info.Right);
        var right = (int)Math.Clamp(MathF.Ceiling((bounds.MaxX - extent.MinX) * size), info.Left, info.Right);
        var top = (int)Math.Clamp(MathF.Floor((extent.MaxY - bounds.MaxY) * size), info.Top, info.Bottom);
        var bottom = (int)Math.Clamp(MathF.Ceiling((extent.MaxY - bounds.MinY) * size), info.Top, info.Bottom);
        if (right <= left || bottom <= top)
            return;
        using var layer = new SKBitmap(right - left, bottom - top, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var layerCanvas = new SKCanvas(layer))
        {
            layerCanvas.Clear(SKColors.Transparent);
            PaintItem(layerCanvas, view * Matrix3x2.CreateTranslation(-left, -top), item, sampling);
        }
        light.LightPicture(layer, extent.MinX + left / size, extent.MaxY - top / size, 1 / size, 1 / size);
        canvas.DrawBitmap(layer, left, top);
    }

    // One picture, its frame carried by its matrix and the view, multiplied by its tint.
    private void PaintItem(SKCanvas canvas, Matrix3x2 view, DrawItem item, SKSamplingOptions sampling)
    {
        if (!_images.TryGetValue(item.Image, out var image))
            return;
        var m = item.Transform * view;
        canvas.SetMatrix(new SKMatrix(m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, 0, 0, 1));
        using var tint = item.Tint is { } t
            ? SKColorFilter.CreateBlendMode(new SKColor(Byte(t.R), Byte(t.G), Byte(t.B), Byte(t.A)), SKBlendMode.Modulate)
            : null;
        using var paint = new SKPaint { ColorFilter = tint };
        canvas.DrawImage(image, item.SourceIn(image), SKRect.Create(item.Width, item.Height), sampling, paint);
        canvas.ResetMatrix();
    }

    private static byte Byte(float channel) => (byte)Math.Round(Math.Clamp(channel, 0f, 1f) * 255);

    /// <summary>The credits of the pictures drawn within a region, in tiles, by path.</summary>
    public IReadOnlyList<CreditLine> CreditsWithin(Box region)
    {
        var credits = new Dictionary<string, CreditLine>(StringComparer.Ordinal);
        foreach (var tile in Tiles)
        {
            if (tile.Picture is { Strip: not null, Credit: { } credit } && new Box(tile.X, tile.Y, tile.X + 1, tile.Y + 1).Intersects(region))
                credits[credit.Rsi] = credit;
        }
        foreach (var item in Edges.Concat(Decals).Concat(Entities.SelectMany(e => e.Items)))
        {
            if (item.Bounds.Intersects(region))
                credits[item.Credit.Rsi] = item.Credit;
        }
        return credits.Values.OrderBy(c => c.Rsi, StringComparer.Ordinal).ToList();
    }
}
