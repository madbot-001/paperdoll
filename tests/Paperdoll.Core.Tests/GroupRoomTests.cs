using System.Numerics;
using System.Reflection;
using Paperdoll.Core.Lighting;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Rooms;
using SkiaSharp;

namespace Paperdoll.Core.Tests;

/// <summary>Several characters standing in one demo room, on made-up fork "r".</summary>
public class GroupRoomTests
{
    private static readonly SKColor Magenta = new(200, 30, 200), Cyan = new(30, 200, 200);

    private static SKBitmap Solid(SKColor color)
    {
        var sprite = new SKBitmap(32, 32, SKColorType.Rgba8888, SKAlphaType.Premul);
        sprite.Erase(color);
        return sprite;
    }

    private static async Task<RoomScene> Scene(string text)
    {
        var session = TestForks.Session();
        await session.LoadForkAsync(TestRooms.Fork, update: false, ct: TestContext.Current.CancellationToken);
        return await session.RoomAsync(Room.TryParse(text, out var problem) ?? throw new InvalidDataException(problem), TestContext.Current.CancellationToken);
    }

    // The picture's pixel at a point of the room, in tiles.
    private static SKColor At(GroupRoomPicture picture, float x, float y) =>
        picture.Picture.GetPixel((int)((x - picture.Extent.MinX) * 32 * picture.Zoom), (int)((picture.Extent.MaxY - y) * 32 * picture.Zoom));

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task A_railing_between_two_rows_draws_over_the_one_behind_and_under_the_one_in_front(int zoom)
    {
        // The railing stands on square (1, 0), its picture raised half a square: it covers y 0.5 to 1.5.
        var scene = await Scene(TestRooms.Room);
        using var behind = Solid(Magenta);
        using var front = Solid(Cyan);

        var picture = scene.PaintGroup(SKColors.Black, [new(behind, 1, 1, new Vector2(1.5f, 1.5f)), new(front, 1, 1, new Vector2(1.5f, 0.5f))], zoom: zoom);

        Assert.Equal(Magenta, At(picture, 1.5f, 1.8f));
        Assert.Equal(TestRooms.Yellow, At(picture, 1.5f, 1.2f));
        Assert.Equal(Cyan, At(picture, 1.5f, 0.7f));
        Assert.Equal(Cyan, At(picture, 1.5f, 0.2f));
        // The crate west of the back character's square is still drawn, the paint east of it and the floor north-east.
        Assert.Equal(TestRooms.Green, At(picture, 0.5f, 1.5f));
        Assert.Equal(new SKColor(0xFF, 0x80, 0x00), At(picture, 2.5f, 1.8f));
        Assert.Equal(TestRooms.Blue, At(picture, 2.5f, 2.5f));
        Assert.Equal((picture.Extent.MaxX - picture.Extent.MinX) * 32 * zoom, picture.Picture.Width);
        picture.Picture.Dispose();
    }

    [Fact]
    public async Task A_character_alone_is_drawn_as_the_single_picture_draws_it()
    {
        var scene = await Scene(TestRooms.Room);
        using var sprite = Solid(Magenta);
        var single = scene.Paint(SKColors.Black);
        var stand = new Vector2(scene.Room.Stand.X + 0.5f, scene.Room.Stand.Y + 0.5f);

        var group = scene.PaintGroup(SKColors.Black, [new(sprite, 1, 1, stand)]);

        // The single picture: what is under the character, the character, then what is over it.
        using var expected = new SKBitmap(single.Below.Width, single.Below.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(expected))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawImage(single.Below, 0, 0);
            canvas.DrawBitmap(sprite, single.StandLeft, single.StandTop);
            canvas.DrawImage(single.Above, 0, 0);
        }
        Assert.Equal((expected.Width, expected.Height), (group.Picture.Width, group.Picture.Height));
        Assert.Equal(expected.Pixels, group.Picture.Pixels);
        group.Picture.Dispose();
    }

    [Fact]
    public async Task Drawing_again_with_a_character_moved_draws_what_a_fresh_room_draws()
    {
        // What is kept from one drawing to the next leaves nothing of where the character stood.
        var kept = await Scene(TestRooms.LitRoom);
        var fresh = await Scene(TestRooms.LitRoom.Replace("name: Lit bar", "name: Lit bar again"));
        using var doll = TestRooms.Wearing("PlainVest");
        kept.PaintGroup(SKColors.Black, [new(doll, 1, 1, new Vector2(1.5f, 1.5f))], lit: true, zoom: 3).Picture.Dispose();

        using var moved = kept.PaintGroup(SKColors.Black, [new(doll, 1, 1, new Vector2(2.5f, 1.5f))], lit: true, zoom: 3).Picture;
        using var drawn = fresh.PaintGroup(SKColors.Black, [new(doll, 1, 1, new Vector2(2.5f, 1.5f))], lit: true, zoom: 3).Picture;

        Assert.Equal(drawn.Bytes, moved.Bytes);
    }

    [Fact]
    public async Task A_room_drawn_bigger_is_lit_as_at_32_pixels_a_tile_scaled_up()
    {
        // The room is lit as the preview lights it, a room's pixel at a time, however big it is drawn.
        var scene = await Scene(TestRooms.LitRoom);
        using var doll = TestRooms.Wearing("PlainVest");
        PlacedCharacter[] cast = [new(doll, 1, 1, new Vector2(1.5f, 1.5f))];
        var small = scene.PaintGroup(SKColors.Black, cast, lit: true);
        var big = scene.PaintGroup(SKColors.Black, cast, lit: true, zoom: 3);

        Assert.Equal(small.Extent, big.Extent);
        for (var y = 0; y < small.Picture.Height; y++)
        for (var x = 0; x < small.Picture.Width; x++)
        {
            Assert.Equal(small.Picture.GetPixel(x, y), big.Picture.GetPixel(3 * x, 3 * y));
            Assert.Equal(small.Picture.GetPixel(x, y), big.Picture.GetPixel(3 * x + 2, 3 * y + 2));
        }
        small.Picture.Dispose();
        big.Picture.Dispose();
    }

    [Fact]
    public async Task Each_character_is_lit_where_it_stands_and_its_unshaded_layers_keep_their_colour()
    {
        // The lamp is on square (0, 1); one character stands beside it, one three squares east.
        var scene = await Scene(TestRooms.LitRoom);
        Assert.NotNull(scene.Light);
        using var near = TestRooms.Wearing("GlowVest");
        using var far = TestRooms.Wearing("GlowVest");

        var picture = scene.PaintGroup(SKColors.Black, [new(near, 1, 1, new Vector2(1.5f, 1.5f)), new(far, 1, 1, new Vector2(3.5f, 2.5f))], lit: true);

        // A pixel of each vest's green, and of its strip, which is drawn unshaded.
        SKColor Vest(Vector2 place, int x, int y) => picture.Picture.GetPixel(
            (int)((place.X - 0.5f - picture.Extent.MinX) * 32) + x, (int)((picture.Extent.MaxY - place.Y - 0.5f) * 32) + y);
        var nearVest = Vest(new(1.5f, 1.5f), 16, 20);
        var farVest = Vest(new(3.5f, 2.5f), 16, 20);
        Assert.True(nearVest.Green > farVest.Green, $"{nearVest} beside the lamp, {farVest} away from it");
        Assert.True(farVest.Green < TestRooms.Vest.Green);
        Assert.Equal(TestRooms.VestStrip, Vest(new(1.5f, 1.5f), 16, 12));
        Assert.Equal(TestRooms.VestStrip, Vest(new(3.5f, 2.5f), 16, 12));
        picture.Picture.Dispose();
    }

    [Fact]
    public async Task A_character_outside_the_room_widens_the_picture()
    {
        var scene = await Scene(TestRooms.Room);
        using var sprite = Solid(Magenta);

        var picture = scene.PaintGroup(SKColors.Black, [new(sprite, 1, 1, new Vector2(scene.Extent().MaxX + 2.5f, 1.5f))]);

        Assert.Equal(scene.Extent().MaxX + 3, picture.Extent.MaxX);
        Assert.Equal(Magenta, At(picture, scene.Extent().MaxX + 2.5f, 1.5f));
        picture.Picture.Dispose();
    }

    [Fact]
    public async Task Switching_moods_in_PaintGroup_invalidates_and_disposes_cached_floor_and_lit_entities()
    {
        using var kept = await Scene(TestRooms.LitRoom);
        using var fresh = await Scene(TestRooms.LitRoom.Replace("name: Lit bar", "name: Lit bar fresh"));
        using var doll = TestRooms.Wearing("GlowVest");
        PlacedCharacter[] cast = [new(doll, 1, 1, new Vector2(1.5f, 1.5f))];

        using var normal = kept.PaintGroup(SKColors.Black, cast, lit: true, zoom: 2, mood: RoomMood.Normal).Picture;
        var floorField = typeof(RoomScene).GetField("_floor", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var litItemsField = typeof(RoomScene).GetField("_litItems", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var floorNormal = (SKImage)floorField.GetValue(kept)!.GetType().GetField("Item4")!.GetValue(floorField.GetValue(kept))!;
        var litItemsNormal = ((System.Collections.IDictionary)litItemsField.GetValue(kept)!).Values.Cast<object?>()
            .Where(v => v != null)
            .Select(v => (SKImage)v!.GetType().GetField("Item1")!.GetValue(v)!)
            .ToList();
        Assert.NotEmpty(litItemsNormal);

        using var redKept = kept.PaintGroup(SKColors.Black, cast, lit: true, zoom: 2, mood: RoomMood.RedAlert).Picture;
        using var redFresh = fresh.PaintGroup(SKColors.Black, cast, lit: true, zoom: 2, mood: RoomMood.RedAlert).Picture;

        Assert.Equal(IntPtr.Zero, floorNormal.Handle);
        Assert.All(litItemsNormal, img => Assert.Equal(IntPtr.Zero, img.Handle));
        Assert.Equal(redFresh.Bytes, redKept.Bytes);
        Assert.NotEqual(normal.Bytes, redKept.Bytes);
    }
}
