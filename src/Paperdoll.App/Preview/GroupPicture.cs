using SkiaSharp;

namespace Paperdoll.App.Preview;

/// <summary>How a group picture places its characters.</summary>
public enum GroupLayout
{
    /// <summary>Side by side, in the cast's order.</summary>
    Lineup = 0,

    /// <summary>Each where it was put in the demo room.</summary>
    DemoRoom = 1,
}

/// <summary>How far apart the characters of a lineup stand.</summary>
public enum GroupSpacing
{
    /// <summary>24 game pixels; wide sprites may overlap.</summary>
    Tight = 0,

    /// <summary>One tile, 32 game pixels.</summary>
    Normal = 1,

    /// <summary>A tile and a half, 48 game pixels.</summary>
    Wide = 2,
}

/// <summary>How a group picture is laid out; remembered between runs.</summary>
/// <param name="WrapAfter">How many characters a row of a lineup holds before the next begins; 0 for one row.</param>
/// <param name="Zoom">Screen pixels per game pixel.</param>
/// <param name="Names">Each name under its character, or with tight spacing, in a line under the picture.</param>
/// <param name="Credit">A line naming where the sprites come from and their licences.</param>
/// <param name="RoomTiles">How much of the demo room shows: the whole room (<see cref="ShareOptions.WholeRoom"/>), or 0 close round the cast.</param>
/// <param name="Lit">Whether the demo room's lights light it.</param>
/// <param name="Room">The id of the demo room; null, or one no longer there, is the first character's job's room.</param>
/// <param name="Mood">The lighting mood applied when the demo room is lit.</param>
public sealed record GroupOptions(GroupLayout Layout = GroupLayout.Lineup, GroupSpacing Spacing = GroupSpacing.Normal, int WrapAfter = 0,
    ShareBackground Background = ShareBackground.Floor, int Zoom = 4, bool Names = true, bool Credit = true, int RoomTiles = ShareOptions.WholeRoom, bool Lit = true,
    string? Room = null, Core.Lighting.RoomMood Mood = Core.Lighting.RoomMood.Normal)
{
    /// <summary>The row lengths offered; 0 is one row.</summary>
    public static readonly int[] WrapChoices = [0, 4, 5, 6, 8];

    /// <summary>From one character's middle to the next, in game pixels.</summary>
    public int Pitch => Spacing switch
    {
        GroupSpacing.Tight => 24,
        GroupSpacing.Wide => 48,
        _ => 32,
    };
}

/// <summary>A character as a group picture draws it: its picture facing its way, its size and its name.</summary>
public sealed record GroupFigure(SKBitmap Sprite, (float X, float Y) Scale, string Name);

/// <summary>Where a lineup puts a character, in the picture's pixels.</summary>
/// <param name="Sprite">Where its whole picture is drawn.</param>
/// <param name="Footline">Where the bottom of its standing square falls: the row's standing line.</param>
/// <param name="SlotLeft">The left of its place in the row, which its name keeps within.</param>
/// <param name="NameTop">The top of its name, under whatever of the row reaches below the line.</param>
public sealed record GroupPlace(SKRect Sprite, float Footline, float SlotLeft, float SlotRight, int Row, float NameTop);

/// <summary>
/// A picture of several characters together. In a lineup each row of characters stands on one
/// line: a sprite's 32-pixel standing square is centred on the character's middle and scaled
/// with it, so the bottom of that square (not of the picture, which wings or tails may pad) is
/// where its feet are, and every character's goes on the row's line, whatever its size.
/// </summary>
public static class GroupPicture
{
    private const int Tile = 32;

    /// <summary>The words under a lineup's characters and the picture.</summary>
    /// <param name="Title">A line under the picture; empty for none.</param>
    public sealed record Words(string Title, string Credit);

    /// <summary>The lineup at a zoom: the picture's size, where the characters go, and the height of the part they stand in.</summary>
    public sealed record Arrangement(int Width, int Height, int Zoom, int FiguresHeight, IReadOnlyList<GroupPlace> Places, IReadOnlyList<(string Text, float Size, SKColor Color)> Lines, bool NamesUnder);

    /// <summary>
    /// Lays out a lineup at the asked zoom, or the largest smaller one that keeps the picture
    /// within <see cref="SharePicture.MaxSide"/>.
    /// </summary>
    public static Arrangement Arrange(IReadOnlyList<GroupFigure> cast, GroupOptions options, Words words)
    {
        var asked = Math.Clamp(options.Zoom, 1, 16);
        Arrangement? arranged = null;
        foreach (var zoom in SharePicture.Zooms.Where(z => z < asked).Reverse().Prepend(asked).Append(1))
        {
            arranged = ArrangeAt(cast, options, words, zoom);
            if (arranged.Width <= SharePicture.MaxSide && arranged.Height <= SharePicture.MaxSide)
                return arranged;
        }
        return arranged!;
    }

    /// <summary>The opaque part of a sprite, in its own pixels; the standing square when it draws nothing.</summary>
    public static SKRect Opaque(SKBitmap sprite)
    {
        int left = sprite.Width, top = sprite.Height, right = -1, bottom = -1;
        // Read in place: a sprite's pixels are four bytes, alpha last, in every form Paperdoll makes.
        var bytes = sprite.GetPixelSpan();
        var inPlace = sprite.BytesPerPixel == 4 && sprite.ColorType is SKColorType.Rgba8888 or SKColorType.Bgra8888;
        for (var y = 0; y < sprite.Height; y++)
        for (var x = 0; x < sprite.Width; x++)
        {
            var alpha = inPlace ? bytes[y * sprite.RowBytes + x * 4 + 3] : sprite.GetPixel(x, y).Alpha;
            if (alpha == 0)
                continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y);
        }
        return right < 0
            ? SKRect.Create(sprite.Width / 2f - Tile / 2f, sprite.Height / 2f - Tile / 2f, Tile, Tile)
            : new SKRect(left, top, right + 1, bottom + 1);
    }

    private static Arrangement ArrangeAt(IReadOnlyList<GroupFigure> cast, GroupOptions options, Words words, int zoom)
    {
        var pitch = options.Pitch;
        var perRow = options.WrapAfter > 0 ? options.WrapAfter : Math.Max(1, cast.Count);
        var rows = Math.Max(1, (cast.Count + perRow - 1) / perRow);
        var namesUnder = options.Names && options.Spacing != GroupSpacing.Tight;
        var nameSize = Math.Max(11, 3.5f * zoom);

        // In game pixels, from the middle of the first place in a row and from the row's line.
        // A row is never less than the plates the characters stand on.
        var (minX, maxX) = (-pitch / 2f, (Math.Min(cast.Count, perRow) - 0.5f) * pitch);
        var above = new float[rows];
        var below = new float[rows];
        Array.Fill(above, Tile);
        var placed = new List<(float X, float Y, float W, float H, int Row)>();
        for (var i = 0; i < cast.Count; i++)
        {
            var (sprite, (sx, sy), _) = cast[i];
            var row = i / perRow;
            var middleX = i % perRow * pitch;
            // The sprite's middle is the middle of its standing square, which ends on the line.
            var middleY = -Tile / 2f * sy;
            var (w, h) = (sprite.Width * sx, sprite.Height * sy);
            var (left, top) = (middleX - w / 2, middleY - h / 2);
            var opaque = Opaque(sprite);
            minX = Math.Min(minX, left + opaque.Left * sx);
            maxX = Math.Max(maxX, left + opaque.Right * sx);
            above[row] = Math.Max(above[row], -(top + opaque.Top * sy));
            below[row] = Math.Max(below[row], top + opaque.Bottom * sy);
            placed.Add((left, top, w, h, row));
        }

        // A name band under each row. On the floor, rows are whole tiles apart, so the plates'
        // seams meet every row's line.
        var nameBand = namesUnder ? (float)Math.Ceiling(nameSize * 1.5f / zoom) : 0;
        const int pad = 6;
        var snap = options.Background == ShareBackground.Floor;
        var lines = new float[rows];
        lines[0] = (float)Math.Ceiling(pad + above[0]);
        for (var r = 1; r < rows; r++)
        {
            var apart = below[r - 1] + nameBand + pad + above[r];
            lines[r] = lines[r - 1] + (snap ? (float)Math.Ceiling(apart / Tile) * Tile : (float)Math.Ceiling(apart));
        }
        var figuresHeight = (int)Math.Ceiling(lines[rows - 1] + below[rows - 1] + nameBand + pad) * zoom;
        var leftPad = (float)Math.Ceiling(pad - minX);
        var figuresWidth = (int)Math.Ceiling(leftPad + maxX + pad) * zoom;

        var places = placed.Select((p, i) =>
        {
            var x = leftPad + p.X;
            var line = lines[p.Row];
            var middle = leftPad + i % perRow * pitch;
            return new GroupPlace(SKRect.Create(x * zoom, (line + p.Y) * zoom, p.W * zoom, p.H * zoom), line * zoom,
                (middle - pitch / 2f) * zoom, (middle + pitch / 2f) * zoom, p.Row, (line + below[p.Row]) * zoom);
        }).ToList();

        // The words under the picture: the names when they do not go under each character, the title, the credit.
        var text = Lines(options.Names && !namesUnder ? cast.Select(c => c.Name).ToList() : [],
            rows > 1 ? "Left to right, row by row: " : "Left to right: ", options, words, zoom, figuresWidth);
        var (textWidth, textHeight) = Measure(text, zoom);

        var width = Math.Max(figuresWidth, textWidth);
        // A caption wider than the characters centres them.
        var shift = (width - figuresWidth) / 2f;
        if (shift > 0)
            places = places.Select(p => p with { Sprite = SKRect.Create(p.Sprite.Left + shift, p.Sprite.Top, p.Sprite.Width, p.Sprite.Height), SlotLeft = p.SlotLeft + shift, SlotRight = p.SlotRight + shift }).ToList();
        return new Arrangement(width, figuresHeight + textHeight, zoom, figuresHeight, places, text, namesUnder);
    }

    // The lines under a picture: the names, broken into lines about as wide as the picture so a
    // long cast does not widen it, then the title and the credit.
    private static List<(string Text, float Size, SKColor Color)> Lines(IReadOnlyList<string> names, string lead, GroupOptions options, Words words, int zoom, int width)
    {
        var text = new List<(string Text, float Size, SKColor Color)>();
        if (names.Count > 0)
        {
            var size = 4.5f * zoom;
            using var font = SharePicture.Font(size);
            var limit = Math.Max(width - 12 * zoom, 60 * zoom);
            var line = lead + names[0];
            foreach (var name in names.Skip(1))
            {
                if (font.MeasureText(line + " · " + name) > limit)
                {
                    text.Add((line, size, SharePicture.SubtitleInk));
                    line = name;
                }
                else
                    line += " · " + name;
            }
            text.Add((line, size, SharePicture.SubtitleInk));
        }
        if (words.Title.Length > 0)
            text.Add((words.Title, 6 * zoom, SharePicture.TitleInk));
        if (options.Credit && words.Credit.Length > 0)
            text.Add((words.Credit, Math.Max(11, 3 * zoom), SharePicture.CreditInk));
        return text;
    }

    private static (int Width, int Height) Measure(IReadOnlyList<(string Text, float Size, SKColor Color)> text, int zoom)
    {
        var pad = 6 * zoom;
        var width = 0;
        foreach (var (line, size, _) in text)
        {
            using var font = SharePicture.Font(size);
            width = Math.Max(width, (int)Math.Ceiling(font.MeasureText(line)) + 2 * pad);
        }
        return (width, text.Count == 0 ? 0 : (int)Math.Ceiling(text.Sum(l => l.Size * 1.35f)) + 2 * pad);
    }

    // The lines under the part the characters stand in, centred.
    private static void DrawLines(SKCanvas canvas, IReadOnlyList<(string Text, float Size, SKColor Color)> lines, int width, int top, bool edged, int zoom)
    {
        var baseline = top + 6f * zoom;
        foreach (var (line, size, color) in lines)
        {
            using var font = SharePicture.Font(size);
            baseline += (float)Math.Ceiling(size * 1.1f);
            SharePicture.DrawWords(canvas, line, width / 2f, baseline, SKTextAlign.Center, font, color, edged, zoom);
            baseline += (float)Math.Ceiling(size * 0.25f);
        }
    }

    /// <summary>
    /// The size of a picture of the demo room drawn this big, with the words under it, and where the
    /// room's left edge falls in it (a caption wider than the room centres it).
    /// </summary>
    public static (int Width, int Height, int RoomLeft) RoomSize(int roomWidth, int roomHeight, IReadOnlyList<string> namesLeftToRight, GroupOptions options, Words words, int zoom)
    {
        var (textWidth, textHeight) = Measure(Lines(options.Names ? namesLeftToRight : [], "Left to right: ", options, words, zoom, roomWidth), zoom);
        var width = Math.Max(roomWidth, textWidth);
        return (width, roomHeight + textHeight, (width - roomWidth) / 2);
    }

    /// <summary>A picture of the demo room as drawn, with the names, left to right, the title and the credit under it.</summary>
    public static SKBitmap ComposeRoom(SKBitmap room, IReadOnlyList<string> namesLeftToRight, GroupOptions options, Words words, int zoom)
    {
        var lines = Lines(options.Names ? namesLeftToRight : [], "Left to right: ", options, words, zoom, room.Width);
        var (width, height, left) = RoomSize(room.Width, room.Height, namesLeftToRight, options, words, zoom);
        var picture = new SKBitmap(Math.Max(1, width), Math.Max(1, height), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(picture);
        canvas.Clear(SharePicture.FrameColor);
        canvas.DrawBitmap(room, left, 0);
        DrawLines(canvas, lines, width, room.Height, false, zoom);
        return picture;
    }

    /// <summary>Draws a lineup; the zoom it was drawn at is <see cref="Arrange"/>'s.</summary>
    public static SKBitmap Compose(IReadOnlyList<GroupFigure> cast, GroupOptions options, Words words) =>
        Compose(cast, Arrange(cast, options, words), options);

    /// <summary>Draws a lineup as <see cref="Arrange"/> laid it out for these characters and options, words and all.</summary>
    public static SKBitmap Compose(IReadOnlyList<GroupFigure> cast, Arrangement layout, GroupOptions options)
    {
        var zoom = layout.Zoom;
        var transparent = options.Background == ShareBackground.Transparent;
        var picture = new SKBitmap(Math.Max(1, layout.Width), Math.Max(1, layout.Height), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(picture);
        canvas.Clear(transparent ? SKColors.Transparent : SharePicture.FrameColor);

        var area = SKRect.Create(0, 0, layout.Width, layout.FiguresHeight);
        if (options.Background == ShareBackground.Plain)
        {
            using var fill = new SKPaint { Color = SharePicture.PlainColor };
            canvas.DrawRect(area, fill);
        }
        else if (!transparent)
            DrawPlates(canvas, area, layout, zoom);

        var sampling = new SKSamplingOptions(SKFilterMode.Nearest);
        for (var i = 0; i < cast.Count; i++)
        {
            using var image = SKImage.FromBitmap(cast[i].Sprite);
            canvas.DrawImage(image, layout.Places[i].Sprite, sampling, null);
        }

        if (layout.NamesUnder)
        {
            using var font = SharePicture.Font(Math.Max(11, 3.5f * zoom));
            for (var i = 0; i < cast.Count; i++)
            {
                var place = layout.Places[i];
                var name = Fit(cast[i].Name, font, place.SlotRight - place.SlotLeft - 2 * zoom);
                SharePicture.DrawWords(canvas, name, (place.SlotLeft + place.SlotRight) / 2, place.NameTop + font.Size * 1.15f, SKTextAlign.Center, font,
                    SharePicture.TitleInk, transparent, zoom);
            }
        }

        DrawLines(canvas, layout.Lines, layout.Width, layout.FiguresHeight, transparent, zoom);
        return picture;
    }

    /// <summary>A name cut short with an ellipsis to fit a width, so neighbours' names never run together.</summary>
    public static string Fit(string name, SKFont font, float width)
    {
        if (font.MeasureText(name) <= width)
            return name;
        for (var length = name.Length - 1; length > 0; length--)
        {
            var cut = name[..length].TrimEnd() + "…";
            if (font.MeasureText(cut) <= width)
                return cut;
        }
        return "…";
    }

    // The station floor plates under the characters, their seams on every row's standing line and
    // each place's middle on a plate's middle, as the preview draws them.
    private static void DrawPlates(SKCanvas canvas, SKRect area, Arrangement layout, int zoom)
    {
        var plate = Tile * zoom;
        var (originX, originY) = layout.Places.Count > 0
            ? ((layout.Places[0].SlotLeft + layout.Places[0].SlotRight) / 2 - plate / 2f, layout.Places[0].Footline)
            : (0f, 0f);
        var startX = originX - (float)Math.Ceiling(originX / plate) * plate;
        var startY = originY - (float)Math.Ceiling(originY / plate) * plate;
        using var paint = new SKPaint { IsAntialias = false };
        canvas.Save();
        canvas.ClipRect(area);
        for (var y = startY; y < area.Bottom; y += plate)
        {
            for (var x = startX; x < area.Right; x += plate)
            {
                paint.Color = FloorCanvas.Plate;
                canvas.DrawRect(x, y, plate, plate, paint);
                paint.Color = PlateEdge;
                canvas.DrawRect(x, y, plate, zoom, paint);
                canvas.DrawRect(x, y, zoom, plate, paint);
                paint.Color = SharePicture.PlainColor;
                canvas.DrawRect(x, y + plate - zoom, plate, zoom, paint);
                canvas.DrawRect(x + plate - zoom, y, zoom, plate, paint);
            }
        }
        canvas.Restore();
    }

    // FloorCanvas's plate edge; its seam is the share picture's plain colour.
    private static readonly SKColor PlateEdge = new(0x34, 0x3A, 0x42);
}
