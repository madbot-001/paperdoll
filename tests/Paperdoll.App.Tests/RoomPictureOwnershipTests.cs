using System.Reflection;
using Avalonia.Controls;
using Avalonia.Threading;
using Paperdoll.Core.Rooms;
using Paperdoll.Core.Tests;
using SkiaSharp;
using static Paperdoll.App.Tests.TabTests;

namespace Paperdoll.App.Tests;

/// <summary>
/// Who lets the demo room's pictures go: the main window its own, when another room takes their
/// place and when it closes; the share window the copy it is given, when it closes.
/// </summary>
public class RoomPictureOwnershipTests
{
    private static object? Field(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner);

    // The room's pictures as the main window keeps them, evenly lit.
    private static RoomPicture? Kept(MainWindow window) =>
        Field(window, "_room") is { } room ? (RoomPicture?)room.GetType().GetField("Item3")!.GetValue(room) : null;

    private static bool Gone(RoomPicture picture) => picture.Below.Handle == IntPtr.Zero && picture.Above.Handle == IntPtr.Zero;

    // Two rooms of the user's own, the test bar and a copy of it named otherwise, and the test bar shown at 2x.
    private static void ChooseBar(MainWindow window)
    {
        var folder = Path.Combine(TestData.Directory, "rooms-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "bar.yml"), TestRooms.Room);
        File.WriteAllText(Path.Combine(folder, "lab.yml"), TestRooms.Room.Replace("id: bar", "id: lab").Replace("name: Test bar", "name: Test lab"));
        typeof(MainWindow).GetField("_roomsFolder", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, folder);
        window.FindControl<ComboBox>("ZoomBox")!.SelectedItem = "2x";
        window.FindControl<ComboBox>("FloorBox")!.SelectedIndex = DemoRoomTests.RoomItem;
        Dispatcher.UIThread.RunJobs();
        Choose(window, "Test bar");
    }

    private static void Choose(MainWindow window, string room)
    {
        window.FindControl<ComboBox>("RoomBox")!.SelectedItem = room;
        Dispatcher.UIThread.RunJobs();
        var id = room == "Test bar" ? "bar" : "lab";
        DemoRoomTests.WaitFor(() => KeptId(window) == id && DemoRoomTests.Note(window) != "Loading the demo room...");
    }

    // The id of the room the main window keeps.
    private static string? KeptId(MainWindow window)
    {
        if (Field(window, "_room") is not { } room)
            return null;
        var key = room.GetType().GetField("Item1")!.GetValue(room)!;
        return (string)key.GetType().GetProperty("Room")!.GetValue(key)!;
    }

    [Fact]
    public async Task Another_room_and_closing_the_window_let_the_rooms_pictures_go()
    {
        RoomPicture? last = null;
        await OnWindow(TestRooms.Fork, (window, editor) =>
        {
            editor.PreviewJob = "Clerk";
            ChooseBar(window);
            var bar = Kept(window)!;

            Choose(window, "Test lab");

            Assert.True(Gone(bar));
            last = Kept(window)!;
            Assert.False(Gone(last));
            return Task.CompletedTask;
        });
        Assert.True(Gone(last!));
    }

    [Fact]
    public Task An_open_share_window_keeps_its_room_while_the_main_window_changes_room() => OnWindow(TestRooms.Fork, (window, editor) =>
    {
        editor.PreviewJob = "Clerk";
        ChooseBar(window);
        var share = DemoRoomTests.OpenShare(window);
        var request = (ShareRequest)Field(share, "_request")!;
        share.FindControl<RadioButton>("RoomButton")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        byte[] Picture() => SharePictureBytes((SKBitmap)Field(share, "_picture")!);
        var before = Picture();

        // The main window's pictures go; the share window's copy stays and draws as before.
        var bar = Kept(window)!;
        Choose(window, "Test lab");
        Assert.True(Gone(bar));
        Assert.False(Gone(request.Room!.Picture));
        share.FindControl<CheckBox>("CaptionBox")!.IsChecked = false;
        share.FindControl<CheckBox>("CaptionBox")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, Picture());

        share.Close();
        Assert.True(Gone(request.Room.Picture));
        Assert.False(Gone(Kept(window)!));
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_open_share_window_keeps_its_mood_lit_room_while_the_main_window_changes_mood() => OnWindow(TestRooms.Fork, (window, editor) =>
    {
        editor.PreviewJob = "Clerk";
        var folder = Path.Combine(TestData.Directory, "rooms-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "bar.yml"), TestRooms.LitRoom);
        typeof(MainWindow).GetField("_roomsFolder", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, folder);
        window.FindControl<ComboBox>("ZoomBox")!.SelectedItem = "2x";
        window.FindControl<ComboBox>("FloorBox")!.SelectedIndex = DemoRoomTests.RoomItem;
        DemoRoomTests.WaitFor(() => Kept(window) != null && DemoRoomTests.Note(window) == "");

        var normalKept = Kept(window)!;
        var moodBox = window.FindControl<ComboBox>("MoodBox")!;
        moodBox.SelectedItem = "Red alert";
        Dispatcher.UIThread.RunJobs();
        DemoRoomTests.WaitFor(() => Kept(window) is { } next && !ReferenceEquals(next, normalKept) && DemoRoomTests.Note(window) == "");

        var share = DemoRoomTests.OpenShare(window);
        var request = (ShareRequest)Field(share, "_request")!;
        share.FindControl<RadioButton>("RoomButton")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        byte[] Picture() => SharePictureBytes((SKBitmap)Field(share, "_picture")!);
        var redAlertShare = Picture();

        // Main window switches mood back to Normal: its old RedAlert pictures go, ShareWindow's copy stays intact.
        var redAlertKept = Kept(window)!;
        var redAlertLit = (RoomPicture)Field(window, "_room")!.GetType().GetField("Item4")!.GetValue(Field(window, "_room"))!;
        moodBox.SelectedItem = "Normal";
        Dispatcher.UIThread.RunJobs();
        DemoRoomTests.WaitFor(() => Kept(window) is { } next && !ReferenceEquals(next, redAlertKept) && DemoRoomTests.Note(window) == "");

        Assert.True(Gone(redAlertKept));
        Assert.True(Gone(redAlertLit));
        Assert.False(Gone(request.Room!.Picture));
        share.FindControl<CheckBox>("CaptionBox")!.IsChecked = false;
        share.FindControl<CheckBox>("CaptionBox")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(redAlertShare, Picture());

        share.Close();
        Assert.True(Gone(request.Room.Picture));
        Assert.False(Gone(Kept(window)!));
        return Task.CompletedTask;
    });

    private static byte[] SharePictureBytes(SKBitmap picture) => Preview.SharePicture.Png(picture);
}
