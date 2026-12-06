using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Preview;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Tests;
using SkiaSharp;

namespace Paperdoll.App.Tests;

/// <summary>Pictures of several characters together, and the window that makes them.</summary>
public class GroupPictureTests
{
    private static readonly SKColor Body = new(200, 200, 200), Feet = new(200, 30, 30), Tail = new(30, 200, 30);
    private static readonly SKColor Frame = new(0x16, 0x19, 0x1D);

    // A character in a frame of the given size: its 32-pixel standing square in the middle, grey
    // with its bottom row red (the feet), and in a 64-pixel frame a tail hanging below the square.
    private static SKBitmap Figure(int size = 32)
    {
        var sprite = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        sprite.Erase(SKColors.Transparent);
        var square = (size - 32) / 2;
        for (var y = 8; y < 32; y++)
        for (var x = 10; x < 22; x++)
            sprite.SetPixel(square + x, square + y, y == 31 ? Feet : Body);
        if (size > 32)
        {
            for (var y = square + 32; y < square + 44; y++)
                sprite.SetPixel(square + 24, y, Tail);
        }
        return sprite;
    }

    private static readonly GroupPicture.Words NoWords = new("", "");

    private static GroupOptions Bare(ShareBackground background = ShareBackground.Transparent, GroupSpacing spacing = GroupSpacing.Normal, int wrap = 0, int zoom = 2) =>
        new(Spacing: spacing, WrapAfter: wrap, Background: background, Zoom: zoom, Names: false, Credit: false);

    // The lowest row of the picture holding a pixel of this colour between the two columns.
    private static int Lowest(SKBitmap picture, SKColor color, float left, float right)
    {
        for (var y = picture.Height - 1; y >= 0; y--)
        for (var x = (int)Math.Max(0, left); x < Math.Min(picture.Width, right); x++)
        {
            if (picture.GetPixel(x, y) == color)
                return y;
        }
        return -1;
    }

    [Fact]
    public void The_opaque_part_of_a_sprite_is_read_in_any_pixel_form()
    {
        using var figure = Figure(64);
        // The body and feet, and the tail below the standing square.
        var expected = new SKRect(16 + 10, 16 + 8, 16 + 25, 16 + 44);
        Assert.Equal(expected, GroupPicture.Opaque(figure));
        foreach (var form in new[] { SKColorType.Bgra8888, SKColorType.Rgba16161616 })
        {
            using var other = figure.Copy(form);
            Assert.Equal(expected, GroupPicture.Opaque(other));
        }
        // A sprite that draws nothing stands on its square.
        using var empty = new SKBitmap(48, 48, SKColorType.Rgba8888, SKAlphaType.Premul);
        empty.Erase(SKColors.Transparent);
        Assert.Equal(SKRect.Create(8, 8, 32, 32), GroupPicture.Opaque(empty));
    }

    [Fact]
    public void A_lineup_laid_out_once_draws_as_one_laid_out_while_drawn()
    {
        using var human = Figure();
        using var winged = Figure(64);
        var cast = new List<GroupFigure> { new(human, (1f, 1f), "Human"), new(winged, (1.2f, 1.2f), "Winged") };
        var options = new GroupOptions(Background: ShareBackground.Floor, Zoom: 3);
        var words = new GroupPicture.Words("Title", "Credit");

        using var once = GroupPicture.Compose(cast, GroupPicture.Arrange(cast, options, words), options);
        using var drawn = GroupPicture.Compose(cast, options, words);

        Assert.Equal(SharePicture.Png(drawn), SharePicture.Png(once));
    }

    [Fact]
    public void Characters_of_every_size_stand_on_one_line()
    {
        using var human = Figure();
        using var dwarf = Figure();
        using var winged = Figure(64);
        using var tall = Figure();
        var cast = new List<GroupFigure>
        {
            new(human, (1f, 1f), "Human"),
            new(dwarf, (0.75f, 0.75f), "Dwarf"),
            new(winged, (1f, 1f), "Winged"),
            new(tall, (1.25f, 1.25f), "Tall"),
        };

        var layout = GroupPicture.Arrange(cast, Bare(), NoWords);
        using var picture = GroupPicture.Compose(cast, Bare(), NoWords);

        // The bottom of each standing square is the row's line, whatever the picture's size.
        var line = layout.Places[0].Footline;
        for (var i = 0; i < cast.Count; i++)
        {
            var place = layout.Places[i];
            Assert.Equal(line, place.Footline);
            Assert.Equal(line, place.Sprite.MidY + 16 * cast[i].Scale.Y * layout.Zoom, 3);
            // The feet are drawn just above the line, not at the bottom of the 64-pixel frame.
            Assert.Equal((int)line - 1, Lowest(picture, Feet, place.SlotLeft, place.SlotRight));
        }
        // The tail hangs below the line, and the picture is tall enough for it.
        Assert.True(Lowest(picture, Tail, 0, picture.Width) > line + 10 * layout.Zoom);
        // Relative heights are kept: the dwarf's head is lower than the human's, the tall one's higher.
        Assert.True(layout.Places[1].Sprite.Top > layout.Places[0].Sprite.Top);
        Assert.True(layout.Places[3].Sprite.Top < layout.Places[0].Sprite.Top);
    }

    [Fact]
    public void Characters_stand_a_spacing_apart_in_the_cast_order()
    {
        using var sprite = Figure();
        var cast = Enumerable.Range(0, 3).Select(i => new GroupFigure(sprite, (1f, 1f), $"Person {i}")).ToList();

        foreach (var (spacing, pitch) in new[] { (GroupSpacing.Tight, 24), (GroupSpacing.Normal, 32), (GroupSpacing.Wide, 48) })
        {
            var places = GroupPicture.Arrange(cast, Bare(spacing: spacing), NoWords).Places;
            Assert.Equal(pitch * 2, places[1].Sprite.MidX - places[0].Sprite.MidX);
            Assert.Equal(pitch * 2, places[2].Sprite.MidX - places[1].Sprite.MidX);
        }
    }

    [Fact]
    public void A_long_cast_wraps_into_rows_whole_tiles_apart()
    {
        using var sprite = Figure();
        var cast = Enumerable.Range(0, 6).Select(i => new GroupFigure(sprite, (1f, 1f), $"Person {i}")).ToList();

        var layout = GroupPicture.Arrange(cast, Bare(ShareBackground.Floor, wrap: 4), NoWords);

        Assert.Equal([0, 0, 0, 0, 1, 1], layout.Places.Select(p => p.Row));
        Assert.Equal(layout.Places[0].Sprite.Left, layout.Places[4].Sprite.Left);
        var apart = layout.Places[4].Footline - layout.Places[0].Footline;
        Assert.True(apart > 0);
        // So the floor plates' seams meet both rows' lines.
        Assert.Equal(0, apart % (32 * layout.Zoom));
        Assert.Equal(layout.Places[0].Footline, layout.Places[3].Footline);
    }

    [Fact]
    public void Names_go_under_each_character_and_with_tight_spacing_in_a_line_below()
    {
        using var sprite = Figure();
        var cast = new[] { "Alice", "Bob", "Cassian-Vale Montgomery" }.Select(n => new GroupFigure(sprite, (1f, 1f), n)).ToList();
        var named = Bare() with { Names = true };

        var normal = GroupPicture.Arrange(cast, named, NoWords);
        var tight = GroupPicture.Arrange(cast, named with { Spacing = GroupSpacing.Tight }, NoWords);

        Assert.True(normal.NamesUnder);
        Assert.Empty(normal.Lines);
        Assert.False(tight.NamesUnder);
        Assert.StartsWith("Left to right: Alice", tight.Lines[0].Text);
        Assert.Equal("Left to right: Alice · Bob · Cassian-Vale Montgomery", string.Join(" · ", tight.Lines.Select(l => l.Text)));
        // A long cast's line is broken rather than widening the picture.
        var many = Enumerable.Range(0, 12).Select(i => new GroupFigure(sprite, (1f, 1f), $"Person Number {i}")).ToList();
        var manyLines = GroupPicture.Arrange(many, named with { Spacing = GroupSpacing.Tight }, NoWords);
        Assert.True(manyLines.Lines.Count > 1);
        Assert.Equal(GroupPicture.Arrange(many, Bare(spacing: GroupSpacing.Tight), NoWords).Width, manyLines.Width);

        // A name longer than its place is cut short, so it never runs into the next.
        using var font = new SKFont(SKTypeface.Default, 14);
        var cut = GroupPicture.Fit("Cassian-Vale Montgomery", font, 60);
        Assert.EndsWith("…", cut);
        Assert.True(font.MeasureText(cut) <= 60);
        Assert.Equal("Bob", GroupPicture.Fit("Bob", font, 60));
    }

    [Fact]
    public void On_a_transparent_picture_the_names_and_words_get_a_dark_edge()
    {
        using var sprite = Figure();
        var cast = new[] { new GroupFigure(sprite, (1f, 1f), "Alice"), new GroupFigure(sprite, (1f, 1f), "Bob") };
        var options = Bare() with { Names = true, Credit = true, Zoom = 4 };
        var words = new GroupPicture.Words("Service and Crew", "Sprites from Test for Space Station 14, CC-BY-SA-3.0");

        var layout = GroupPicture.Arrange(cast, options, words);
        using var clear = GroupPicture.Compose(cast, options, words);
        using var floor = GroupPicture.Compose(cast, options with { Background = ShareBackground.Floor }, words);

        Assert.Equal(0, clear.GetPixel(1, 1).Alpha);
        Assert.Equal(255, floor.GetPixel(1, 1).Alpha);
        // The edge, in the frame's colour, round the names under the line and round the words under the picture.
        bool Edged(float top, float bottom)
        {
            for (var y = (int)top; y < Math.Min(clear.Height, bottom); y++)
            for (var x = 0; x < clear.Width; x++)
            {
                if (clear.GetPixel(x, y) == Frame)
                    return true;
            }
            return false;
        }
        Assert.True(Edged(layout.Places[0].NameTop, layout.FiguresHeight));
        Assert.True(Edged(layout.FiguresHeight, clear.Height));
        Assert.Equal(2, layout.Lines.Count);
    }

    [Fact]
    public void A_picture_too_big_is_drawn_smaller_to_stay_within_bounds()
    {
        using var sprite = Figure(64);
        var cast = Enumerable.Range(0, 120).Select(i => new GroupFigure(sprite, (1f, 1f), $"Person {i}")).ToList();

        var layout = GroupPicture.Arrange(cast, Bare(spacing: GroupSpacing.Wide, zoom: 8), NoWords);

        Assert.True(layout.Zoom < 8);
        Assert.True(layout.Width <= SharePicture.MaxSide);
        Assert.True(GroupPicture.Arrange(cast, Bare(spacing: GroupSpacing.Wide, zoom: layout.Zoom), NoWords).Width <= SharePicture.MaxSide);
    }

    [Theory]
    [InlineData("", "Group picture.png")]
    [InlineData("Service: Crew/2?", "Service Crew 2.png")]
    [InlineData("  ..  ", "Group picture.png")]
    [InlineData("Night shift", "Night shift.png")]
    public void A_title_makes_a_safe_file_name(string title, string expected) =>
        Assert.Equal(expected, GroupPictureWindow.SuggestedFileName(title));

    // ----- The window, on made-up fork "r" -----

    private static string Character(string name, string species, string job = "Porter") =>
        $"forkId: x\nversion: 2\nprofile:\n  name: {name}\n  species: {species}\n  age: 30\n  sex: Male\n  gender: Male\n  _jobPriorities:\n    {job}: High\n";

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    // The open character and two more, in a lineup at 2x, without words; the test runs in the window.
    private static async Task InLineup(Func<GroupPictureWindow, Task> test)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await editor.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.Edit(f => f.Name = "Open Doll");
        editor.PreviewJob = "Clerk";
        var folder = Path.Combine(TestData.Directory, "lineup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var files = new[] { "Second Doll", "Third Doll" }.Select(name =>
        {
            var path = Path.Combine(folder, name.Replace(' ', '_') + ".yml");
            File.WriteAllText(path, Character(name, "Human", "Clerk"));
            return path;
        }).ToList();

        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new GroupPictureWindow(editor, editor.CastFromOpen(), new GroupOptions(Zoom: 2, Names: false, Credit: false), _ => { }) { Width = 1040, Height = 640 };
            window.Show();
            await window.AddPathsAsync(files);
            Dispatcher.UIThread.RunJobs();
            try
            {
                await test(window);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    private static bool Shows(Avalonia.Media.IImage? source, SKColor color)
    {
        var bitmap = (Avalonia.Media.Imaging.WriteableBitmap)source!;
        using var pixels = bitmap.Lock();
        var bytes = new byte[pixels.RowBytes * pixels.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(pixels.Address, bytes, 0, bytes.Length);
        for (var i = 0; i + 3 < bytes.Length; i += 4)
        {
            if (bytes[i] == color.Red && bytes[i + 1] == color.Green && bytes[i + 2] == color.Blue && bytes[i + 3] == 255)
                return true;
        }
        return false;
    }

    private static readonly SKColor Amber = new(0xD9, 0xA4, 0x41);

    [Fact]
    public Task Clicking_a_character_in_a_lineup_picks_it_and_marks_it_on_screen_only() => InLineup(window =>
    {
        var list = Find<ListBox>(window, "CastList");
        list.SelectedIndex = -1;
        Dispatcher.UIThread.RunJobs();
        Assert.False(Shows(Find<Image>(window, "PictureImage").Source, Amber));

        // The middle of a character's picture, as a point of the window.
        var layout = (GroupPicture.Arrangement)typeof(GroupPictureWindow).GetField("_lineup", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        var image = Find<Image>(window, "PictureImage");
        void Click(int index)
        {
            var middle = layout.Places[index].Sprite;
            var point = image.TranslatePoint(new Avalonia.Point(middle.MidX * image.Bounds.Width / window.Picture!.Width, middle.MidY * image.Bounds.Height / window.Picture.Height), window)!.Value;
            window.MouseDown(point, Avalonia.Input.MouseButton.Left);
            window.MouseUp(point, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        // The open character is the red doll.
        Click(0);

        Assert.Equal(0, list.SelectedIndex);
        Assert.Equal("Open Doll", Find<TextBox>(window, "NameBox").Text);
        Assert.True(Shows(image.Source, Amber));
        // The picture saved or copied has no mark, and the lineup is as it was.
        Assert.DoesNotContain(window.Picture!.Pixels, p => p == Amber);
        Assert.Equal(["Open Doll", "Second Doll", "Third Doll"], window.Cast.Select(m => m.Name));

        // The others draw nothing in this fork: clicking where they stand picks nobody else.
        Click(1);
        Assert.Equal(0, list.SelectedIndex);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Copying_says_so_on_the_button_for_a_moment() => InLineup(async window =>
    {
        var copy = Find<Button>(window, "CopyCreditsButton");
        copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Copied", copy.Content);
        Assert.Equal(window.FullCredits, await window.Clipboard!.TryGetTextAsync());
        window.Close();
        Assert.Equal("Copy full credits", copy.Content);
    });

    [Fact]
    public Task Save_is_the_main_button_and_up_and_down_say_what_they_move_in_each_layout() => InLineup(window =>
    {
        Assert.Contains("primary", window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Save as PNG...").Classes);
        Assert.Equal("Move to the left in the picture", ToolTip.GetTip(Find<Button>(window, "UpButton")));
        Assert.Equal("Move to the right in the picture", ToolTip.GetTip(Find<Button>(window, "DownButton")));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task A_file_read_after_the_window_closes_adds_and_draws_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await editor.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        editor.NewCharacter("Human");

        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new GroupPictureWindow(editor, editor.CastFromOpen(), new GroupOptions(), _ => { });
            window.Show();
            Dispatcher.UIThread.RunJobs();
            // A file still opening when the window closes.
            var opened = new TaskCompletionSource<Stream>();
            var files = new List<(string Name, Func<Task<Stream>> Open)> { ("late.yml", () => opened.Task) };
            var adding = (Task)typeof(GroupPictureWindow).GetMethod("AddAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(window, [files])!;
            window.Close();
            opened.SetResult(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Character("Late Person", "Human"))));
            await adding;
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(window.Cast);
            Assert.Equal(IntPtr.Zero, window.Picture?.Handle ?? IntPtr.Zero);
            return true;
        }, ct);
    }

    [Fact]
    public async Task Added_files_join_the_cast_and_bad_ones_are_named_without_changing_anything()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await editor.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.Edit(f => f.Name = "Open Person");
        editor.PreviewJob = "Clerk";
        var before = editor.Export();

        var folder = Path.Combine(TestData.Directory, "group-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var visitor = Path.Combine(folder, "visitor.yml");
        File.WriteAllText(visitor, Character("Moth Visitor", "Moth"));
        var keeper = Path.Combine(folder, "keeper.yml");
        File.WriteAllText(keeper, Character("Doll Keeper", "Human", "Clerk"));
        var broken = Path.Combine(folder, "broken.yml");
        File.WriteAllText(broken, "profile: [ open");
        var notes = Path.Combine(folder, "notes.yml");
        File.WriteAllText(notes, "just: text\n");
        var written = Directory.GetFiles(folder).ToDictionary(p => p, File.ReadAllText);

        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new GroupPictureWindow(editor, editor.CastFromOpen(), new GroupOptions(), _ => { });
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                await window.AddPathsAsync([visitor, broken, keeper, notes]);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(["Open Person", "Moth Visitor", "Doll Keeper"], window.Cast.Select(m => m.Name));
                var status = Find<TextBlock>(window, "StatusText").Text ?? "";
                Assert.Contains("Added 2 characters", status);
                Assert.Contains("broken.yml", status);
                Assert.Contains("notes.yml", status);
                Assert.DoesNotContain("visitor.yml", status);

                // The visitor's species is not in this fork: it is shown as a Human, marked.
                Assert.Equal("Human", window.Cast[1].Look.Species);
                Assert.Contains(window.Cast[1].Fixes, f => f.Field == "species");
                // The open character keeps the job its preview showed, its own body; the keeper,
                // whose High job draws one too, starts on a job that shows the character.
                Assert.Equal("Clerk", window.Cast[0].Job);
                Assert.NotEqual("Clerk", window.Cast[2].Job);

                // The doll's sprites are credited once, though only one member draws it.
                Assert.Single(window.FullCredits.Split('\n'), l => l.Contains("Mobs/doll.rsi"));
                Assert.Contains("Open Person, Moth Visitor and Doll Keeper", window.FullCredits);
                Assert.NotNull(window.Picture);
            }
            finally
            {
                window.Close();
            }
            Assert.Equal(IntPtr.Zero, window.Picture?.Handle ?? IntPtr.Zero);
            return true;
        }, ct);

        Assert.Equal(before, editor.Export());
        Assert.Equal("Clerk", editor.PreviewJob);
        Assert.Equal(written, Directory.GetFiles(folder).ToDictionary(p => p, File.ReadAllText));
    }

    [Fact]
    public Task The_file_menu_opens_the_window_on_the_open_character() => TabTests.OnWindow(TestRooms.Fork, (window, editor) =>
    {
        editor.Edit(f => f.Name = "Open Person");
        var item = window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().First()
            .Items.OfType<MenuItem>().Single(i => i.Header as string == "_Group Picture...");
        Assert.Equal(Avalonia.Input.KeyGesture.Parse("Ctrl+Shift+P"), item.HotKey);

        typeof(MainWindow).GetMethod("OnGroupPicture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(window, [null, new Avalonia.Interactivity.RoutedEventArgs()]);
        Dispatcher.UIThread.RunJobs();
        var group = window.OwnedWindows.OfType<GroupPictureWindow>().Single();
        try
        {
            Assert.Equal("Open Person", Assert.Single(group.Cast).Name);
            Assert.NotNull(group.Picture);
        }
        finally
        {
            group.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Editing_a_cast_member_changes_only_the_copy()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await editor.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.Edit(f => f.Name = "Open Person");
        editor.PreviewJob = "Porter";
        var before = editor.Export();

        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new GroupPictureWindow(editor, editor.CastFromOpen(), new GroupOptions(), _ => { });
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                Find<ListBox>(window, "CastList").SelectedIndex = 0;
                Find<TextBox>(window, "NameBox").Text = "Photo Name";
                Dispatcher.UIThread.RunJobs();
                Find<ComboBox>(window, "FacingBox").SelectedIndex = 1;
                var jobs = Find<ComboBox>(window, "JobBox");
                jobs.SelectedIndex = ((IEnumerable<string>)jobs.ItemsSource!).ToList().FindIndex(n => n.Contains("lerk", StringComparison.OrdinalIgnoreCase));
                Dispatcher.UIThread.RunJobs();

                var member = Assert.Single(window.Cast);
                Assert.Equal(("Photo Name", Core.Rendering.Direction.North, "Clerk"), (member.Name, member.Facing, member.Job));
                // A job drawn as its own body wears no clothes, so the box is off limits.
                Assert.False(Find<CheckBox>(window, "ClothesBox").IsEnabled);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);

        Assert.Equal(before, editor.Export());
        Assert.Equal("Open Person", editor.File!.Name);
        Assert.Equal("Porter", editor.PreviewJob);
    }

    [Fact]
    public async Task A_copied_picture_stays_readable_after_the_window_closes_until_another_replaces_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new Window { Width = 100, Height = 100 };
            window.Show();
            var clipboard = window.Clipboard!;
            using var first = new SKBitmap(8, 8);
            first.Erase(new SKColor(0xD9, 0xA4, 0x41));
            using var second = new SKBitmap(8, 8);
            second.Erase(new SKColor(0x41, 0x90, 0xD9));

            await ClipboardPicture.CopyAsync(clipboard, first);
            var held = await Avalonia.Input.Platform.ClipboardExtensions.TryGetBitmapAsync(clipboard);
            Assert.NotNull(held);
            // X11 reads the bitmap lazily on paste, even after the source window has closed.
            using (var stream = new MemoryStream())
            {
                held.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                Assert.True(stream.Length > 0);
            }

            await ClipboardPicture.CopyAsync(clipboard, second);
            var next = await Avalonia.Input.Platform.ClipboardExtensions.TryGetBitmapAsync(clipboard);
            Assert.NotNull(next);
            Assert.Throws<ObjectDisposedException>(() => held.Save(Stream.Null, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default));
            using (var stream = new MemoryStream())
            {
                next.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                Assert.True(stream.Length > 0);
            }
            window.Close();
            return true;
        }, ct);
    }
}
