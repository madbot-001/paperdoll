using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Paperdoll.App.Preview;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Rooms;
using Paperdoll.Core.Tests;
using SkiaSharp;

namespace Paperdoll.App.Tests;

/// <summary>The group picture's demo room layout, on made-up fork "r" with the test room as the bar.</summary>
public class GroupRoomWindowTests
{
    private static readonly SKColor Amber = new(0xD9, 0xA4, 0x41);

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    private static string Character(string name, string job) =>
        $"forkId: x\nversion: 2\nprofile:\n  name: {name}\n  species: Human\n  age: 30\n  sex: Male\n  gender: Male\n  _jobPriorities:\n    {job}: High\n";

    // The open character as the doll (its job draws a red body), another character from a file,
    // and the window in the demo room layout; the test runs once the room is drawn.
    private static async Task InRoom(Func<GroupPictureWindow, EditorSession, Task> test, RoomCatalog? catalog = null, GroupOptions? asked = null)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await editor.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.Edit(f => f.Name = "Open Doll");
        editor.PreviewJob = "Clerk";
        var folder = Path.Combine(TestData.Directory, "group-room-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var second = Path.Combine(folder, "second.yml");
        File.WriteAllText(second, Character("Second Doll", "Porter"));
        var rooms = catalog ?? new RoomCatalog(new Dictionary<string, Room> { ["bar"] = Room.TryParse(TestRooms.Room, out _)! }, []);

        await HeadlessApp.Session.Dispatch(async () =>
        {
            var options = asked ?? new GroupOptions(Layout: GroupLayout.DemoRoom, Zoom: 2, Names: false, Credit: true);
            var window = new GroupPictureWindow(editor, editor.CastFromOpen(), options, _ => { }, rooms) { Width = 1040, Height = 640 };
            window.Show();
            await window.AddPathsAsync([second]);
            DemoRoomTests.WaitFor(() => window.RoomView != null);
            try
            {
                await test(window, editor);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    // A pixel of the saved picture at a point of the room, in tiles.
    private static SKColor At(GroupPictureWindow window, float x, float y)
    {
        var (crop, zoom, left) = window.RoomView!.Value;
        return window.Picture!.GetPixel(left + (int)((x - crop.MinX) * 32 * zoom), (int)((crop.MaxY - y) * 32 * zoom));
    }

    private static bool Shows(Avalonia.Media.IImage? source, SKColor color)
    {
        var bitmap = (WriteableBitmap)source!;
        using var pixels = bitmap.Lock();
        var bytes = new byte[pixels.RowBytes * pixels.Size.Height];
        Marshal.Copy(pixels.Address, bytes, 0, bytes.Length);
        for (var i = 0; i + 3 < bytes.Length; i += 4)
        {
            if (bytes[i] == color.Red && bytes[i + 1] == color.Green && bytes[i + 2] == color.Blue && bytes[i + 3] == 255)
                return true;
        }
        return false;
    }

    [Fact]
    public async Task A_room_that_arrives_after_the_window_closes_draws_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await editor.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.PreviewJob = "Clerk";
        var room = Room.TryParse(TestRooms.Room, out _)!;
        var rooms = new RoomCatalog(new Dictionary<string, Room> { ["bar"] = room }, []);

        await HeadlessApp.Session.Dispatch(async () =>
        {
            var options = new GroupOptions(Layout: GroupLayout.DemoRoom, Zoom: 2);
            // The room is asked for as the window opens, and the window closes before it comes.
            var window = new GroupPictureWindow(editor, editor.CastFromOpen(), options, _ => { }, rooms);
            window.Show();
            window.Close();
            await editor.RoomAsync(room, ct);
            DemoRoomTests.WaitFor(() => typeof(GroupPictureWindow).GetField("_roomCancel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window) == null);

            Assert.Null(window.Scene);
            Assert.Null(window.RoomView);
            Assert.Null(typeof(GroupPictureWindow).GetField("_roomArea", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window));
            Assert.Equal(IntPtr.Zero, window.Picture?.Handle ?? IntPtr.Zero);
            return true;
        }, ct);
    }

    [Fact]
    public Task Characters_are_placed_on_open_squares_spiralling_out_from_where_one_stands() => InRoom((window, _) =>
    {
        var places = window.Cast.Select(m => m.Place).ToList();

        // The room's standing square, then the nearest open one: the crate's square west of it is passed over.
        Assert.Equal([new Vector2(1.5f, 1.5f), new Vector2(2.5f, 1.5f)], places);
        Assert.Equal(TestRooms.Red, At(window, 1.5f, 1.8f));
        Assert.True(Find<Grid>(window, "RoomPanel").IsVisible);
        Assert.False(Find<Grid>(window, "LineupPanel").IsVisible);
        // Where each stands is not its place in the list, so the arrows say they move it in the list.
        Assert.Equal("Move earlier in the cast list", ToolTip.GetTip(Find<Button>(window, "UpButton")));
        Assert.Equal("Move later in the cast list", ToolTip.GetTip(Find<Button>(window, "DownButton")));
        Assert.Contains("The Test bar demo room around them:", window.FullCredits);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_selected_character_is_marked_on_screen_but_never_in_the_saved_picture() => InRoom((window, _) =>
    {
        Find<ListBox>(window, "CastList").SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();

        Assert.True(Shows(Find<Image>(window, "PictureImage").Source, Amber));
        var saved = window.Picture!;
        Assert.DoesNotContain(saved.Pixels, p => p == Amber);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_character_moved_in_front_of_the_railing_is_drawn_over_it() => InRoom((window, _) =>
    {
        // The railing covers y 0.5 to 1.5 on column 1: over the doll's feet while it stands on square (1, 1).
        Assert.Equal(TestRooms.Yellow, At(window, 1.5f, 1.2f));

        Find<ListBox>(window, "CastList").SelectedIndex = 0;
        window.MoveSelected(new Vector2(1.5f, 0.5f));

        Assert.Equal(new Vector2(1.5f, 0.5f), window.Cast[0].Place);
        Assert.Equal(TestRooms.Red, At(window, 1.5f, 0.7f));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Dragging_a_character_in_the_picture_moves_it_a_whole_square_at_a_time() => InRoom((window, _) =>
    {
        var image = Find<Image>(window, "PictureImage");
        var (crop, zoom, left) = window.RoomView!.Value;
        // A point of the room, in tiles, as a point of the window.
        Point Screen(float x, float y)
        {
            var px = left + (x - crop.MinX) * 32 * zoom;
            var py = (crop.MaxY - y) * 32 * zoom;
            return image.TranslatePoint(new Point(px * image.Bounds.Width / window.Picture!.Width, py * image.Bounds.Height / window.Picture.Height), window)!.Value;
        }

        window.MouseDown(Screen(1.5f, 1.6f), MouseButton.Left);
        window.MouseMove(Screen(1.7f, 2.6f));
        window.MouseUp(Screen(1.7f, 2.6f), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, Find<ListBox>(window, "CastList").SelectedIndex);
        Assert.Equal(new Vector2(1.5f, 2.5f), window.Cast[0].Place);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task The_Room_box_shows_only_when_there_is_more_than_one_room_and_an_old_room_id_gives_the_bar()
    {
        // One room, and options saved when the hallway was a room: the bar, with no box to choose it.
        await InRoom((window, _) =>
        {
            Assert.False(Find<ComboBox>(window, "RoomBox").IsVisible);
            Assert.False(Find<TextBlock>(window, "RoomLabel").IsVisible);
            Assert.Equal(0, Find<ComboBox>(window, "RoomBox").SelectedIndex);
            Assert.Equal("bar", window.Scene!.Room.Id);
            Assert.True(Find<CheckBox>(window, "LightingBox").IsEffectivelyVisible);
            return Task.CompletedTask;
        }, asked: new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "hallway", Zoom: 2));

        var bar = Room.TryParse(TestRooms.Room, out _)!;
        var lab = Room.TryParse(TestRooms.Room.Replace("id: bar", "id: lab").Replace("name: Test bar", "name: Test lab"), out _)!;
        await InRoom((window, _) =>
        {
            Assert.True(Find<ComboBox>(window, "RoomBox").IsEffectivelyVisible);
            Assert.True(Find<TextBlock>(window, "RoomLabel").IsEffectivelyVisible);
            Assert.Equal(["Test bar", "Test lab"], Find<ComboBox>(window, "RoomBox").ItemsSource!.Cast<string>());
            Assert.Equal("Test lab", Find<ComboBox>(window, "RoomBox").SelectedItem);
            return Task.CompletedTask;
        }, new RoomCatalog(new Dictionary<string, Room> { ["bar"] = bar, ["lab"] = lab }, []), new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "lab", Zoom: 2));
    }
}
