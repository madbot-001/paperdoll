using System.Reflection;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Rooms;
using SkiaSharp;

namespace Paperdoll.Core.Tests;

/// <summary>
/// Who lets the demo room's pictures go, on made-up fork "r": a scene its own decoded pictures,
/// the session its scenes and the tile pictures it lends them, and a room picture's holder that picture.
/// </summary>
public class RoomDisposalTests
{
    private static async Task<EditorSession> ForkR()
    {
        var session = new EditorSession(TestForks.Store());
        await session.LoadForkAsync(TestRooms.Fork, update: false, ct: TestContext.Current.CancellationToken);
        return session;
    }

    private static Room Bar(string name = "Test bar") => Room.TryParse(TestRooms.Room.Replace("name: Test bar", "name: " + name), out _)!;

    private static IReadOnlyList<SKImage> Owned(RoomScene scene) =>
        (IReadOnlyList<SKImage>)typeof(RoomScene).GetField("_owned", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(scene)!;

    // The test floor's picture, which the session lends the scene.
    private static SKImage Lent(RoomScene scene) => scene.Tiles.Select(t => t.Picture.Strip).OfType<SKImage>().First();

    [Fact]
    public async Task A_scene_lets_go_of_the_pictures_it_decoded_but_not_those_lent_to_it()
    {
        await using var session = await ForkR();
        var scene = await session.RoomAsync(Bar(), TestContext.Current.CancellationToken);
        var owned = Owned(scene);
        var lent = Lent(scene);
        Assert.NotEmpty(owned);
        Assert.DoesNotContain(lent, owned);

        scene.Dispose();

        Assert.True(scene.IsDisposed);
        Assert.All(owned, image => Assert.Equal(IntPtr.Zero, image.Handle));
        Assert.NotEqual(IntPtr.Zero, lent.Handle);
        Assert.Throws<ObjectDisposedException>(() => scene.Paint(SKColors.Black));
        Assert.Throws<ObjectDisposedException>(() => scene.PaintGroup(SKColors.Black, []));
        // What needs no picture still answers.
        Assert.NotEmpty(scene.CreditsWithin(scene.Extent()));
        scene.Dispose();
    }

    [Fact]
    public async Task A_room_drawn_again_for_an_edited_file_lets_the_last_one_go()
    {
        await using var session = await ForkR();
        var ct = TestContext.Current.CancellationToken;
        var first = await session.RoomAsync(Bar(), ct);

        var edited = await session.RoomAsync(Bar("Edited bar"), ct);

        Assert.True(first.IsDisposed);
        Assert.False(edited.IsDisposed);
        // The pictures lent to both stay for the new one.
        using var picture = edited.Paint(SKColors.Black);
        Assert.True(picture.Below.Width > 0);
    }

    [Fact]
    public async Task Closing_the_session_stops_its_work_and_lets_its_rooms_and_their_pictures_go()
    {
        var session = await ForkR();
        var scene = await session.RoomAsync(Bar(), TestContext.Current.CancellationToken);
        var lent = Lent(scene);
        var dressUp = session.DressUpToken;

        await session.DisposeAsync();

        Assert.True(scene.IsDisposed);
        Assert.Equal(IntPtr.Zero, lent.Handle);
        Assert.True(dressUp.IsCancellationRequested);
        // Closing it again does nothing more.
        await session.DisposeAsync();
    }

    [Fact]
    public async Task A_round_of_dress_up_or_of_store_work_that_ends_is_cancelled_then_let_go()
    {
        await using var session = await ForkR();
        CancellationTokenSource Source(string name) =>
            (CancellationTokenSource)typeof(EditorSession).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!;
        var round = Source("_dressUpRound");
        var token = session.DressUpToken;

        session.ResetDressUp();

        Assert.True(token.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => round.Token);
        // A token from it still reads as stopped wherever it is linked.
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token))
            Assert.True(linked.IsCancellationRequested);

        // A fork load is store work: the downloads under way before it end.
        var downloads = Source("_downloads");
        await session.LoadForkAsync(TestRooms.Fork, update: false, ct: TestContext.Current.CancellationToken);
        Assert.NotSame(downloads, Source("_downloads"));
        Assert.Throws<ObjectDisposedException>(() => downloads.Token);
    }

    [Fact]
    public async Task A_room_picture_and_its_copy_are_let_go_each_by_its_own_holder()
    {
        await using var session = await ForkR();
        var scene = await session.RoomAsync(Bar(), TestContext.Current.CancellationToken);
        var picture = scene.Paint(SKColors.Black);
        byte[] Pixels(SKImage image)
        {
            using var bitmap = SKBitmap.FromImage(image);
            return bitmap.Bytes;
        }
        var below = Pixels(picture.Below);

        using var copy = picture.Copy();
        picture.Dispose();

        Assert.Equal(IntPtr.Zero, picture.Below.Handle);
        Assert.Equal(IntPtr.Zero, picture.Above.Handle);
        Assert.Equal(below, Pixels(copy.Below));
        Assert.Equal((picture.StandLeft, picture.StandTop, picture.StandCentre), (copy.StandLeft, copy.StandTop, copy.StandCentre));
    }
}
