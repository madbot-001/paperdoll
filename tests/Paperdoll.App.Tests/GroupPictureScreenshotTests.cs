using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Paperdoll.App.Preview;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;

namespace Paperdoll.App.Tests;

public class GroupPictureScreenshotTests
{
    // Made-up characters: species, name and the job set to High.
    private static readonly (string Species, string Name, string Job)[] Wanted =
    [
        ("Dwarf", "Bram Ironfoot", "Bartender"),
        ("Felinid", "Cinder Vance", "Chef"),
        ("Reptilian", "Sssal Vex", "SecurityOfficer"),
        ("Moth", "Mothra Loom", "Botanist"),
        ("Harpy", "Pippa Quill", "Musician"),
        ("Vulpkanin", "Rusty Fenn", "Borg"),
        ("Oni", "Kaito Brann", "Scientist"),
    ];

    /// <summary>
    /// Opens the group picture window on a real fork with made-up characters of mixed species and
    /// saves the window and the picture, for each layout. Set PAPERDOLL_GROUP_OUT to a folder and
    /// PAPERDOLL_STORE to a download of the fork (PAPERDOLL_SCREENSHOT_FORK names it; Delta-V by default).
    /// </summary>
    [Fact]
    public async Task Group_picture_screenshots()
    {
        var output = Environment.GetEnvironmentVariable("PAPERDOLL_GROUP_OUT");
        Assert.SkipWhen(output == null, "Set PAPERDOLL_GROUP_OUT to a folder to take pictures of the group picture window.");
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(output!);

        await using var editor = await EditorSession.OpenAsync(Environment.GetEnvironmentVariable("PAPERDOLL_STORE"), ct);
        var fork = KnownForks.Find(Environment.GetEnvironmentVariable("PAPERDOLL_SCREENSHOT_FORK") ?? "deltav")
            ?? throw new InvalidOperationException("PAPERDOLL_SCREENSHOT_FORK names no known fork.");
        await editor.LoadForkAsync(fork, update: false, ct: ct);

        // Each made-up character written to a file, as the lobby would export it, with a seeded look.
        var folder = Path.Combine(output!, "characters");
        Directory.CreateDirectory(folder);
        var species = editor.Selectable().Select(s => s.Id).ToHashSet();
        var files = new List<string>();
        var seed = 7;
        foreach (var (id, name, job) in Wanted.Where(w => species.Contains(w.Species)))
        {
            editor.NewCharacter(id);
            editor.Randomize(RandomParts.Markings | RandomParts.Skin | RandomParts.Eyes | RandomParts.Sex | RandomParts.Size, new Random(seed++), 0.4f);
            editor.Edit(f => f.Name = name);
            editor.SetJobPriority(job, "High");
            var path = Path.Combine(folder, name.Replace(' ', '_') + ".yml");
            await File.WriteAllTextAsync(path, editor.Export(), ct);
            files.Add(path);
        }
        // The open character: a human dressed as a passenger.
        editor.NewCharacter("Human");
        editor.Randomize(RandomParts.Markings | RandomParts.Skin | RandomParts.Eyes, new Random(1), 0.4f);
        editor.Edit(f => f.Name = "Ada Open");
        editor.PreviewJob = "Passenger";

        await HeadlessApp.Session.Dispatch(async () =>
        {
            void Save(Window window, GroupPictureWindow group, string name)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                window.CaptureRenderedFrame()!.Save(Path.Combine(output!, name + "-window.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                File.WriteAllBytes(Path.Combine(output!, name + ".png"), SharePicture.Png(group.Picture!));
            }

            foreach (var (name, options) in new[]
            {
                ("lineup", new GroupOptions()),
                ("lineup-tight-clear", new GroupOptions(Spacing: GroupSpacing.Tight, WrapAfter: 4, Background: ShareBackground.Transparent)),
            })
            {
                var window = new GroupPictureWindow(editor, editor.CastFromOpen(), options, _ => { }) { Width = 1040, Height = 640 };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                await window.AddPathsAsync(files);
                window.FindControl<TextBox>("TitleBox")!.Text = "Night shift";
                window.FindControl<ListBox>("CastList")!.SelectedIndex = 3;
                Dispatcher.UIThread.RunJobs();
                Save(window, window, name);
                window.Close();
            }

            // The demo room, close round the cast and whole, lit by its lamps.
            var rooms = Core.Rooms.RoomCatalog.Load(null);
            foreach (var (name, options) in new[]
            {
                ("room", new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "bar", RoomTiles: 0)),
                ("room-whole", new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "bar", RoomTiles: ShareOptions.WholeRoom, Zoom: 3)),
                ("room-whole-unlit", new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "bar", RoomTiles: ShareOptions.WholeRoom, Zoom: 3, Lit: false)),
            })
            {
                var window = new GroupPictureWindow(editor, editor.CastFromOpen(), options, _ => { }, rooms) { Width = 1040, Height = 640 };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                await window.AddPathsAsync(files.Take(4));
                var until = DateTime.UtcNow.AddSeconds(60);
                while (window.RoomView == null && DateTime.UtcNow < until)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20);
                }
                var timer = System.Diagnostics.Stopwatch.StartNew();
                window.FindControl<TextBox>("TitleBox")!.Text = "Last orders";
                window.FindControl<ListBox>("CastList")!.SelectedIndex = 1;
                window.MoveSelected(window.Cast[1].Place!.Value + new System.Numerics.Vector2(-1, 0));
                Dispatcher.UIThread.RunJobs();
                File.WriteAllText(Path.Combine(output!, name + "-timing.txt"), $"redraw after a move: {timer.ElapsedMilliseconds} ms; {window.FindControl<TextBlock>("SizeText")!.Text}; {window.FindControl<TextBlock>("StatusText")!.Text}");
                Save(window, window, name);
                window.Close();
            }

            // Seven characters about the bar: behind it, on two stools, on the stage, in the booth and at the games table, lit and unlit.
            foreach (var (name, lit) in new[] { ("room-zones", true), ("room-zones-unlit", false) })
            {
                var window = new GroupPictureWindow(editor, editor.CastFromOpen(), new GroupOptions(Layout: GroupLayout.DemoRoom, Room: "bar", Zoom: 3, Lit: lit), _ => { }, rooms) { Width = 1240, Height = 800 };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                await window.AddPathsAsync(files.Take(6));
                var until = DateTime.UtcNow.AddSeconds(60);
                while (window.RoomView == null && DateTime.UtcNow < until)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20);
                }
                var cast = window.FindControl<ListBox>("CastList")!;
                (float X, float Y)[] zones = [(9.5f, 8.5f), (9.5f, 6.5f), (11.5f, 6.5f), (2.5f, 8.5f), (1.5f, 8.5f), (2.5f, 5.5f)];
                for (var i = 0; i < Math.Min(zones.Length, window.Cast.Count); i++)
                {
                    cast.SelectedIndex = i;
                    window.MoveSelected(new System.Numerics.Vector2(zones[i].X, zones[i].Y));
                }
                window.FindControl<TextBox>("TitleBox")!.Text = "Last orders";
                var image = window.FindControl<Image>("PictureImage")!;
                Point At(float x, float y)
                {
                    var (crop, zoom, left) = window.RoomView!.Value;
                    var (px, py) = (left + (x - crop.MinX) * 32 * zoom, (crop.MaxY - y) * 32 * zoom);
                    return image.TranslatePoint(new Point(px * image.Bounds.Width / window.Picture!.Width, py * image.Bounds.Height / window.Picture.Height), window)!.Value;
                }
                // One more clicked onto the games table's west chair, which turns it to face the table.
                if (window.Cast.Count > zones.Length)
                {
                    cast.SelectedIndex = zones.Length;
                    window.MouseDown(At(10.5f, 3.3f), Avalonia.Input.MouseButton.Left);
                    window.MouseUp(At(10.5f, 3.3f), Avalonia.Input.MouseButton.Left);
                }
                cast.SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs();
                // The pointer over an open square, which shows the outline of where a click would put the character picked.
                window.MouseMove(At(6.5f, 4.5f));
                Dispatcher.UIThread.RunJobs();
                Save(window, window, name);
                window.Close();
            }
            return true;
        }, ct);
    }
}
