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
using Paperdoll.Core.Lighting;
using Paperdoll.Core.Rendering;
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

    // A room of five by three squares: a wall on the east side, a counter in the north-east, a
    // stool in the south-east and one turned to face east north of the middle. The doll stands on
    // square (1, 1), the second character west of it.
    private const string Placing = """
        id: bar
        name: Test bar
        stand: "1,1"
        legend: { f: FloorTest }
        tiles:
        - "fffff"
        - "fffff"
        - "fffff"
        entities:
        - { proto: TestWall, pos: "4.5,1.5" }
        - { proto: TestCounter, pos: "3.5,2.5" }
        - { proto: TestStool, pos: "3.5,0.5" }
        - { proto: TestStool, pos: "2.5,2.5", rot: 90 }
        """;

    private static Task InPlacingRoom(Func<GroupPictureWindow, EditorSession, Task> test) =>
        InRoom(test, new RoomCatalog(new Dictionary<string, Room> { ["bar"] = Room.TryParse(Placing, out _)! }, []));

    // A point of the room, in tiles, as a point of the window.
    private static Point Screen(GroupPictureWindow window, float x, float y)
    {
        var image = Find<Image>(window, "PictureImage");
        var (crop, zoom, left) = window.RoomView!.Value;
        var px = left + (x - crop.MinX) * 32 * zoom;
        var py = (crop.MaxY - y) * 32 * zoom;
        return image.TranslatePoint(new Point(px * image.Bounds.Width / window.Picture!.Width, py * image.Bounds.Height / window.Picture.Height), window)!.Value;
    }

    private static void Click(GroupPictureWindow window, float x, float y, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseDown(Screen(window, x, y), MouseButton.Left, modifiers);
        window.MouseUp(Screen(window, x, y), MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(GroupPictureWindow window, (float X, float Y) from, (float X, float Y) to, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseDown(Screen(window, from.X, from.Y), MouseButton.Left, modifiers);
        window.MouseMove(Screen(window, to.X, to.Y), modifiers);
        window.MouseUp(Screen(window, to.X, to.Y), MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static List<Vector2?> Places(GroupPictureWindow window) => window.Cast.Select(m => m.Place).ToList();

    [Fact]
    public Task The_whole_room_is_shown_at_first_and_both_characters_stand_round_the_standing_square() => InPlacingRoom((window, _) =>
    {
        Assert.Equal(ShareOptions.WholeRoom, new GroupOptions().RoomTiles);
        Assert.Equal("Whole room", Find<ComboBox>(window, "RoomShownBox").SelectedItem);
        Assert.Equal([new Vector2(1.5f, 1.5f), new Vector2(0.5f, 1.5f)], Places(window));
        Assert.Equal("Click a character to pick it, click a tile or drag to move it, right-click or scroll to turn. Hold Shift for half squares.",
            Find<Grid>(window, "RoomPanel").Children.OfType<TextBlock>().Last().Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Clicking_a_square_moves_the_character_picked_there_without_dragging() => InPlacingRoom((window, _) =>
    {
        Find<ListBox>(window, "CastList").SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();

        Click(window, 2.3f, 0.3f);
        Assert.Equal([new Vector2(2.5f, 0.5f), new Vector2(0.5f, 1.5f)], Places(window));
        Assert.Equal(0, Find<ListBox>(window, "CastList").SelectedIndex);
        // With Shift, the nearest half square.
        Click(window, 1.9f, 2.4f, RawInputModifiers.Shift);
        Assert.Equal(new Vector2(2f, 2.5f), window.Cast[0].Place);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_character_goes_onto_a_seat_but_never_into_a_wall_solid_furniture_or_outside_the_room() => InPlacingRoom((window, _) =>
    {
        Find<ListBox>(window, "CastList").SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        var start = window.Cast[0].Place;

        // Clicking the wall or the counter, or moving outside the room, leaves it where it was.
        Click(window, 4.5f, 1.5f);
        Click(window, 3.5f, 2.5f);
        window.MoveSelected(new Vector2(-0.5f, 1.5f));
        window.MoveSelected(new Vector2(1.5f, 3.5f));
        Assert.Equal(start, window.Cast[0].Place);
        // Dragged into the wall, it stays on the last square it could stand on.
        Drag(window, (1.5f, 1.6f), (4.5f, 1.6f));
        Assert.Equal(start, window.Cast[0].Place);

        // The stool is a seat: it may sit there.
        Click(window, 3.5f, 0.5f);
        Assert.Equal(new Vector2(3.5f, 0.5f), window.Cast[0].Place);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Dropped_on_another_character_the_two_change_squares_unless_Shift_is_held() => InPlacingRoom((window, _) =>
    {
        Drag(window, (1.5f, 1.6f), (0.5f, 1.6f));
        Assert.Equal([new Vector2(0.5f, 1.5f), new Vector2(1.5f, 1.5f)], Places(window));

        // Clicking a square the other stands on, the two change squares too.
        Find<ListBox>(window, "CastList").SelectedIndex = 1;
        Click(window, 0.5f, 0.3f);
        Assert.Equal(new Vector2(0.5f, 0.5f), window.Cast[1].Place);
        Drag(window, (0.5f, 0.6f), (0.5f, 1.6f));
        Assert.Equal([new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1.5f)], Places(window));

        // With Shift, half a square over, the other stays where it is.
        Drag(window, (0.5f, 0.6f), (1f, 1.6f), RawInputModifiers.Shift);
        Assert.Equal([new Vector2(1f, 1.5f), new Vector2(0.5f, 1.5f)], Places(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Reset_positions_puts_everyone_back_round_the_standing_square() => InPlacingRoom((window, _) =>
    {
        var start = Places(window);
        Find<ListBox>(window, "CastList").SelectedIndex = 0;
        Click(window, 3.5f, 0.5f);
        Find<ListBox>(window, "CastList").SelectedIndex = 1;
        Click(window, 0.5f, 2.5f);
        Assert.NotEqual(start, Places(window));

        Find<Button>(window, "ResetPlacesButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(start, Places(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_square_under_the_pointer_is_outlined_without_drawing_the_room_again() => InPlacingRoom((window, _) =>
    {
        Find<ListBox>(window, "CastList").SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        var field = typeof(GroupPictureWindow).GetField("_roomArea", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var hover = typeof(GroupPictureWindow).GetField("_hoverSquare", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        // The room as drawn with the cast in it, which only a full redraw replaces.
        object? Area() => field.GetValue(window) is { } area ? area.GetType().GetField("Item6")!.GetValue(area) : null;
        var drawn = Area();
        Assert.NotNull(drawn);
        var image = Find<Image>(window, "PictureImage");
        var shown = image.Source;

        window.MouseMove(Screen(window, 2.5f, 0.5f));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((2, 0), ((int X, int Y)?)hover.GetValue(window));
        Assert.NotSame(shown, image.Source);
        Assert.Same(drawn, Area());
        // Within the same square, nothing is drawn again.
        shown = image.Source;
        window.MouseMove(Screen(window, 2.7f, 0.2f));
        Dispatcher.UIThread.RunJobs();
        Assert.Same(shown, image.Source);
        // The outline is on what is shown, never on the picture saved.
        Assert.DoesNotContain(window.Picture!.Pixels, p => p == Amber);

        window.MouseMove(new Point(1, 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(hover.GetValue(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_character_put_on_a_seat_turns_the_seat_s_way() => InPlacingRoom((window, _) =>
    {
        var cast = Find<ListBox>(window, "CastList");
        cast.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();

        Click(window, 2.5f, 2.5f);
        Assert.Equal((new Vector2(2.5f, 2.5f), Direction.East), (window.Cast[0].Place!.Value, window.Cast[0].Facing));
        Assert.Equal("East", Find<ComboBox>(window, "FacingBox").SelectedItem);
        Assert.Equal(0, cast.SelectedIndex);
        // The stool facing south turns it back; moved half a square onto it with Shift, it keeps its facing.
        Drag(window, (2.5f, 2.6f), (3.5f, 0.6f));
        Assert.Equal((new Vector2(3.5f, 0.5f), Direction.South), (window.Cast[0].Place!.Value, window.Cast[0].Facing));
        Click(window, 0.5f, 0.3f);
        Find<ComboBox>(window, "FacingBox").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Click(window, 2.4f, 2.4f, RawInputModifiers.Shift);
        Assert.Equal((new Vector2(2.5f, 2.5f), Direction.North), (window.Cast[0].Place!.Value, window.Cast[0].Facing));

        // Picking a character already on a seat without moving it keeps the facing the user gave it.
        Click(window, 2.5f, 2.6f);
        Assert.Equal((new Vector2(2.5f, 2.5f), Direction.North), (window.Cast[0].Place!.Value, window.Cast[0].Facing));

        // Swapping two characters between two seats turns both to face their new seats, keeping the dragged one picked.
        cast.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Click(window, 3.5f, 0.5f);
        Assert.Equal((new Vector2(3.5f, 0.5f), Direction.South), (window.Cast[1].Place!.Value, window.Cast[1].Facing));
        Drag(window, (3.5f, 0.6f), (2.5f, 2.6f));
        Assert.Equal((new Vector2(2.5f, 2.5f), Direction.East), (window.Cast[1].Place!.Value, window.Cast[1].Facing));
        Assert.Equal((new Vector2(3.5f, 0.5f), Direction.South), (window.Cast[0].Place!.Value, window.Cast[0].Facing));
        Assert.Equal(1, cast.SelectedIndex);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Right_clicking_or_scrolling_on_the_picture_turns_a_character() => InPlacingRoom((window, _) =>
    {
        var cast = Find<ListBox>(window, "CastList");
        cast.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Direction.South, window.Cast[0].Facing);

        // Right-clicking another character (Cast[0], the opaque TestDoll) picks it and turns it clockwise (South -> West).
        var first = Screen(window, 1.5f, 1.6f);
        window.MouseDown(first, MouseButton.Right);
        window.MouseUp(first, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, cast.SelectedIndex);
        Assert.Equal(Direction.West, window.Cast[0].Facing);
        Assert.Equal("West", Find<ComboBox>(window, "FacingBox").SelectedItem);

        // Scrolling down turns clockwise (West -> North); scrolling up turns back (North -> West).
        var open = Screen(window, 2.5f, 0.5f);
        window.MouseWheel(open, new Avalonia.Vector(0, -1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Direction.North, window.Cast[0].Facing);
        Assert.Equal("North (back)", Find<ComboBox>(window, "FacingBox").SelectedItem);
        window.MouseWheel(open, new Avalonia.Vector(0, 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Direction.West, window.Cast[0].Facing);

        // Turning with the wheel while dragging onto an east-facing seat keeps the chosen facing on drop.
        var eastSeat = Screen(window, 2.5f, 2.6f);
        window.MouseDown(first, MouseButton.Left);
        window.MouseMove(eastSeat);
        window.MouseWheel(eastSeat, new Avalonia.Vector(0, -1)); // West -> North
        window.MouseUp(eastSeat, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((new Vector2(2.5f, 2.5f), Direction.North), (window.Cast[0].Place!.Value, window.Cast[0].Facing));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Mood_box_tracks_demo_room_and_lighting_and_relights_the_group_room() => InRoom((window, _) =>
    {
        var moodBox = Find<ComboBox>(window, "MoodBox");
        var lightingBox = Find<CheckBox>(window, "LightingBox");
        var areaField = typeof(GroupPictureWindow).GetField("_roomArea", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        SKBitmap? Area() => areaField.GetValue(window) is { } area ? (SKBitmap?)area.GetType().GetField("Item6")!.GetValue(area) : null;

        Assert.True(moodBox.IsEffectivelyVisible);
        Assert.True(moodBox.IsEnabled);
        Assert.Equal("Normal", moodBox.SelectedItem);
        var normalArea = Area()!;
        var normalPixel = At(window, 0.5f, 2.5f);

        // Changing mood disposes the old baked area, updates options and re-lights the room.
        moodBox.SelectedItem = "Red alert";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(RoomMood.RedAlert, window.Options.Mood);
        Assert.Equal(IntPtr.Zero, normalArea.Handle);
        Assert.NotEqual(normalPixel, At(window, 0.5f, 2.5f));

        // Turning off lighting disables mood; switching to lineup hides RoomPanel.
        lightingBox.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(moodBox.IsEnabled);
        lightingBox.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(moodBox.IsEnabled);

        Find<RadioButton>(window, "LineupButton").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(moodBox.IsEnabled);
        return Task.CompletedTask;
    }, new RoomCatalog(new Dictionary<string, Room> { ["bar"] = Room.TryParse(TestRooms.LitRoom, out _)! }, []),
        new GroupOptions(Layout: GroupLayout.DemoRoom, Zoom: 2, Names: false, Credit: true, Lit: true));

    [Fact]
    public Task Opening_group_picture_from_main_window_reads_newly_added_rooms() => TabTests.OnWindow(TestRooms.Fork, (window, _) =>
    {
        var folder = Path.Combine(TestData.Directory, "group-reload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "bar.yml"), TestRooms.Room);
        typeof(MainWindow).GetField("_roomsFolder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, folder);

        // Prime MainWindow's cached _rooms before adding a second room.
        window.FindControl<ComboBox>("FloorBox")!.SelectedIndex = DemoRoomTests.RoomItem;
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.FindControl<ComboBox>("RoomBox")!.IsVisible);

        File.WriteAllText(Path.Combine(folder, "lounge.yml"), TestRooms.Room
            .Replace("id: bar", "id: lounge", StringComparison.Ordinal)
            .Replace("name: Test bar", "name: Lounge", StringComparison.Ordinal));

        typeof(MainWindow).GetMethod("OnGroupPicture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(window, [null, new Avalonia.Interactivity.RoutedEventArgs()]);
        Dispatcher.UIThread.RunJobs();
        var group = window.OwnedWindows.OfType<GroupPictureWindow>().Single();
        try
        {
            Assert.Equal(["Lounge", "Test bar"], group.FindControl<ComboBox>("RoomBox")!.ItemsSource!.Cast<string>());
        }
        finally
        {
            group.Close();
        }
        return Task.CompletedTask;
    });
}
