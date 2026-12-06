using System.Diagnostics;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Threading;
using Paperdoll.App.Preview;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;

namespace Paperdoll.App.Tests;

/// <summary>
/// Times how long the group picture takes to draw again while a character is dragged round the
/// demo room, on a real fork. Set PAPERDOLL_TIMING_OUT to a file to write the times to, and
/// PAPERDOLL_STORE to reuse a download.
/// </summary>
public class GroupDragTimingTests
{
    [Fact]
    public async Task Time_dragging_a_character_round_the_demo_room()
    {
        var output = Environment.GetEnvironmentVariable("PAPERDOLL_TIMING_OUT");
        Assert.SkipWhen(output == null, "Set PAPERDOLL_TIMING_OUT to a file to time the group picture.");
        var ct = TestContext.Current.CancellationToken;

        await using var editor = await EditorSession.OpenAsync(Environment.GetEnvironmentVariable("PAPERDOLL_STORE"), ct);
        var fork = KnownForks.Find(Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_FORK") ?? "deltav")!;
        await editor.LoadForkAsync(fork, update: false, ct: ct);

        // Made-up characters, each written to a file as the lobby would export it.
        var folder = Path.Combine(Path.GetTempPath(), "paperdoll-drag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        var seed = 3;
        foreach (var species in editor.Selectable().Select(s => s.Id).Take(4))
        {
            editor.NewCharacter(species);
            editor.Randomize(RandomParts.Markings | RandomParts.Skin | RandomParts.Eyes | RandomParts.Sex, new Random(seed++), 0.4f);
            editor.Edit(f => f.Name = "Drag Test " + seed);
            var path = Path.Combine(folder, $"drag{seed}.yml");
            await File.WriteAllTextAsync(path, editor.Export(), ct);
            files.Add(path);
        }
        editor.NewCharacter("Human");
        editor.PreviewJob = "Passenger";

        var lines = new List<string>();
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var rooms = Core.Rooms.RoomCatalog.Load(null);
            foreach (var (name, options) in new[]
            {
                ("close, lit, 4x", new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "bar", Zoom: 4, RoomTiles: 0)),
                ("whole room, lit, 4x", new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "bar", Zoom: 4, RoomTiles: ShareOptions.WholeRoom)),
                ("whole room, lit, 8x", new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "bar", Zoom: 8, RoomTiles: ShareOptions.WholeRoom)),
            })
            {
                var window = new GroupPictureWindow(editor, editor.CastFromOpen(), options, _ => { }, rooms) { Width = 1040, Height = 640 };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                await window.AddPathsAsync(files);
                var until = DateTime.UtcNow.AddSeconds(60);
                while (window.RoomView == null && DateTime.UtcNow < until)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20);
                }
                window.FindControl<ListBox>("CastList")!.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                var start = window.Cast[0].Place!.Value;
                // A square to and fro, ten steps; the first step also draws what is kept for the rest.
                var steps = new List<long>();
                for (var i = 1; i <= 10; i++)
                {
                    var watch = Stopwatch.StartNew();
                    window.MoveSelected(start + new Vector2(i % 2, 0));
                    Dispatcher.UIThread.RunJobs();
                    steps.Add(watch.ElapsedMilliseconds);
                }
                lines.Add($"{name}: first step {steps[0]} ms, then {steps.Skip(1).Average():0.0} ms a step on average "
                    + $"({window.Picture!.Width} x {window.Picture.Height} pixels)");
                // Of which the room drawn with the characters in it.
                var placed = (List<Core.Rooms.PlacedCharacter>)typeof(GroupPictureWindow).GetMethod("Placed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [])!;
                var paint = Stopwatch.StartNew();
                for (var i = 0; i < 5; i++)
                    window.Scene!.PaintGroup(FloorCanvas.Plate, placed, options.Lit && window.Scene.Light != null, window.RoomView!.Value.Zoom).Picture.Dispose();
                lines.Add($"  of which the room with the characters in it: {paint.ElapsedMilliseconds / 5.0:0.0} ms");
                window.Close();
            }
            return true;
        }, ct);
        await File.AppendAllLinesAsync(output!, lines.Prepend($"Group picture drag, {DateTime.Now:yyyy-MM-dd HH:mm}"), ct);
    }
}
