using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

/// <summary>Pictures are let go when nothing shows them, timers stop when the window closes, and caches stay small.</summary>
public class PictureLifetimeTests
{
    private const string Prototypes = """
        - type: species
          id: Human
          name: species-name-human
          roundStart: true
          dollPrototype: PDoll
        - type: species
          id: Lizard
          name: species-name-lizard
          roundStart: true
          dollPrototype: PDoll
        - type: entity
          id: PDoll
          components:
          - type: Sprite
            layers:
            - map: [ "enum.HumanoidVisualLayers.Chest" ]
            - map: [ "enum.HumanoidVisualLayers.Head" ]
            - map: [ "enum.HumanoidVisualLayers.Hair" ]
          - type: InitialBody
            organs:
              Torso: PTorso
              Head: PHead
        - type: entity
          id: PTorso
          components:
          - type: Organ
            category: Torso
          - type: VisualOrganMarkings
            markingData:
              layers: [ Chest ]
              group: TorsoGroup
        - type: entity
          id: PHead
          components:
          - type: Organ
            category: Head
          - type: VisualOrganMarkings
            markingData:
              layers: [ Hair ]
              group: HeadGroup
        - type: markingsGroup
          id: TorsoGroup
          limits:
            enum.HumanoidVisualLayers.Chest: { limit: 2 }
        - type: markingsGroup
          id: HeadGroup
          limits:
            enum.HumanoidVisualLayers.Hair: { limit: 1 }
        - type: marking
          id: ChestScar
          bodyPart: Chest
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: ChestTint
          bodyPart: Chest
          coloring: { default: { type: !type:EyeColoring {} } }
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: HairA
          bodyPart: Hair
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: HairB
          bodyPart: Hair
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        """;

    private static readonly ForkInfo Q = new("q", "Fork Q", "o/q", "main", AppearanceModel.New, false, ["q"]);

    private static async Task OnQ(Func<MainWindow, EditorSession, Task> test, double width = 1100, double height = 720)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = new EditorSession(TestForks.Store()
            .Add("q", "Resources/Prototypes/body.yml", Prototypes)
            .Add("q", "Resources/Locale/en-US/species.ftl", "species-name-human = Human\nspecies-name-lizard = Lizard\n")
            .Add("q", "Resources/Textures/Mobs/m.rsi/meta.json", """{"version":1,"size":{"x":32,"y":32},"states":[{"name":"scar"}]}"""));
        await editor.LoadForkAsync(Q, update: false, ct: ct);
        editor.NewCharacter("Human");
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new MainWindow(editor) { Width = width, Height = height };
            window.Show();
            Dispatcher.UIThread.RunJobs();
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

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static T Call<T>(object owner, string name, params object?[] args) =>
        (T)owner.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args)!;

    // A disposed picture cannot be read.
    private static bool Disposed(Bitmap bitmap)
    {
        try
        {
            using var stream = new MemoryStream();
#pragma warning disable CS0618 // the overload with options needs an encoder this test has no use for
            bitmap.Save(stream);
#pragma warning restore CS0618
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    // Lets the pictures drawn a little at a time finish, and the ones let go a moment later go.
    private static void Settle(Window window)
    {
        for (var i = 0; i < 6; i++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        }
    }

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    [Fact]
    public Task A_marking_tip_lets_go_of_its_picture_when_it_closes() => OnQ((window, editor) =>
    {
        window.ShowTab(Markings);
        Settle(window);
        var rows = Field<List<MarkingRow>>(window, "_markingRows");
        var tip = Call<Control>(window, "MarkingTip", (Func<MarkingRow?>)(() => rows[0]));
        var image = tip.GetVisualDescendants().OfType<Image>().FirstOrDefault() ?? (Image)((Panel)tip).Children[0];
        var host = new Window { Content = tip, Width = 200, Height = 200 };
        host.Show();
        Settle(host);

        var shown = Assert.IsAssignableFrom<Bitmap>(image.Source);
        Assert.False(Disposed(shown));
        // Shown again, the old picture is replaced and let go.
        host.Content = null;
        Settle(host);
        Assert.True(Disposed(shown));
        Assert.Null(image.Source);

        host.Content = tip;
        Settle(host);
        var second = Assert.IsAssignableFrom<Bitmap>(image.Source);
        Assert.NotSame(shown, second);
        Assert.False(Disposed(second));
        host.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Marking_pictures_of_an_old_look_are_let_go_once_the_new_ones_replace_them() => OnQ((window, editor) =>
    {
        window.ShowPart("Torso/Chest", "Markings");
        Settle(window);
        var cache = Field<Dictionary<string, Bitmap?>>(window, "_tilePictures");
        var before = cache.Values.OfType<Bitmap>().ToList();
        Assert.NotEmpty(before);

        // A new skin colour changes every picture.
        editor.SetSkin(Rgba.Parse("#336699"));
        window.ShowPart("Torso/Chest", "Markings");
        Settle(window);

        Assert.All(before, b => Assert.True(Disposed(b)));
        var after = cache.Values.OfType<Bitmap>().ToList();
        Assert.NotEmpty(after);
        Assert.All(after, b => Assert.False(Disposed(b)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Species_portraits_are_drawn_when_shown_not_when_the_fork_loads_and_the_list_reuses_them() => OnQ((window, editor) =>
    {
        var cache = Field<Dictionary<string, Bitmap?>>(window, "_speciesPictures");
        Settle(window);
        Assert.Empty(cache);

        window.ShowSpeciesPicker();
        Settle(window);
        Assert.Equal(["Human", "Lizard"], cache.Keys.Order());

        // The list shows the same pictures, not a second set.
        Find<Button>(window, "SpeciesListButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        var rows = Find<DataGrid>(window, "SpeciesGrid").ItemsSource!.Cast<SpeciesRow>().ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Same(cache[r.Id], r.Portrait));
        Assert.Equal(2, cache.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Another_fork_lets_go_of_the_last_forks_species_portraits() => OnQ(async (window, editor) =>
    {
        window.ShowSpeciesPicker();
        Settle(window);
        var cache = Field<Dictionary<string, Bitmap?>>(window, "_speciesPictures");
        var before = cache.Values.OfType<Bitmap>().ToList();
        Assert.NotEmpty(before);

        // Content read afresh is another content, as another fork's is.
        await editor.LoadForkAsync(Q, update: true, ct: TestContext.Current.CancellationToken);
        Call<object?>(window, "OnForkLoaded");
        window.ShowSpeciesPicker();
        Settle(window);

        Assert.All(before, b => Assert.True(Disposed(b)));
        Assert.All(cache.Values.OfType<Bitmap>(), b => Assert.False(Disposed(b)));
    });

    [Fact]
    public Task The_inspectors_marking_pictures_are_let_go_when_the_page_is_built_again() => OnQ((window, editor) =>
    {
        editor.AddMarking("Torso", "Chest", "ChestScar");
        window.ShowPart("Torso/Chest/0", "Markings");
        Settle(window);
        var kept = Field<List<Bitmap>>(window, "_inspectorBitmaps");
        var before = kept.ToList();
        Assert.NotEmpty(before);

        window.ShowPart("Torso", "Markings");
        Settle(window);
        window.ShowPart("Torso/Chest/0", "Markings");
        Settle(window);

        Assert.All(before, b => Assert.True(Disposed(b)));
        Assert.NotEmpty(kept);
        Assert.All(kept, b => Assert.False(Disposed(b)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_marking_tables_pictures_are_let_go_when_its_rows_are_replaced() => OnQ((window, editor) =>
    {
        window.ShowPart("Torso/Chest", "Markings");
        Find<Button>(window, "MarkingsListButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        var drawn = Field<List<MarkingRow>>(window, "_markingRows")
            .Select(r => r.PictureSource is { IsValueCreated: true } lazy ? lazy.Value : null).OfType<Bitmap>().ToList();
        Assert.NotEmpty(drawn);

        // Another layer has other rows.
        window.ShowPart("Head/Hair", "Markings");
        Settle(window);

        Assert.All(drawn, b => Assert.True(Disposed(b)));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Closing_the_window_stops_its_timers_and_lets_go_of_its_pictures()
    {
        Bitmap? tile = null;
        MainWindow? closed = null;
        List<Bitmap>? inspector = null;
        await OnQ((window, editor) =>
        {
            editor.AddMarking("Torso", "Chest", "ChestScar");
            window.ShowPart("Torso/Chest/0", "Markings");
            Settle(window);
            window.ShowPart("Torso/Chest", "Markings");
            Settle(window);
            tile = Field<Dictionary<string, Bitmap?>>(window, "_tilePictures").Values.OfType<Bitmap>().First();
            inspector = Field<List<Bitmap>>(window, "_inspectorBitmaps").ToList();
            // A timer left running: the settle timer after a drag, and a button's flash.
            Field<DispatcherTimer>(window, "_settle").Start();
            Call<object?>(window, "Flash", Find<Button>(window, "MarkingsGridButton"), "Grid", "Saved");
            Assert.True(Field<DispatcherTimer>(window, "_settle").IsEnabled);
            Assert.NotEmpty(Field<Dictionary<Button, DispatcherTimer>>(window, "_flashes"));
            window.Close();
            closed = window;
            return Task.CompletedTask;
        });

        Assert.False(Field<DispatcherTimer>(closed!, "_settle").IsEnabled);
        Assert.False(Field<DispatcherTimer>(closed!, "_autosave").IsEnabled);
        Assert.False(Field<DispatcherTimer?>(closed!, "_animation")?.IsEnabled == true);
        Assert.Empty(Field<Dictionary<Button, DispatcherTimer>>(closed!, "_flashes"));
        Assert.Empty(Field<Dictionary<string, Bitmap?>>(closed!, "_tilePictures"));
        Assert.Empty(Field<Dictionary<string, Bitmap?>>(closed!, "_speciesPictures"));
        Assert.Empty(Field<List<Bitmap>>(closed!, "_inspectorBitmaps"));
        Assert.True(Disposed(tile!));
        Assert.All(inspector!, b => Assert.True(Disposed(b)));
    }

    [Fact]
    public async Task A_new_fork_forgets_the_kept_slider_positions()
    {
        var sliders = await HeadlessApp.Session.Dispatch(() =>
        {
            ColorSliders.ClearKept();
            _ = new ColorSliders(Rgba.Parse("#808080"), (_, _) => { }, _ => null, key: "eyes");
            Assert.True(ColorSliders.KeptCount == 0);
            return Task.FromResult(true);
        }, TestContext.Current.CancellationToken);
        Assert.True(sliders);

        await OnQ(async (window, editor) =>
        {
            var one = new ColorSliders(Rgba.Parse("#808080"), (_, _) => { }, _ => null, key: "kept/one");
            one.Rows[2].Slider.Value = 40;
            Assert.True(ColorSliders.KeptCount > 0);

            await editor.LoadForkAsync(Q, update: true, ct: TestContext.Current.CancellationToken);
            Call<object?>(window, "OnForkLoaded");

            Assert.Equal(0, ColorSliders.KeptCount);
        });
    }

    [Fact]
    public async Task The_kept_slider_positions_stay_within_a_cap()
    {
        await HeadlessApp.Session.Dispatch(() =>
        {
            ColorSliders.ClearKept();
            for (var i = 0; i < 200; i++)
            {
                var sliders = new ColorSliders(Rgba.Parse("#336699"), (_, _) => { }, _ => null, key: $"field/{i}");
                sliders.Rows[1].Slider.Value = 10 + i % 50;
            }
            Assert.InRange(ColorSliders.KeptCount, 1, 64);
            ColorSliders.ClearKept();
            return Task.FromResult(true);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Dragging_a_slider_leaves_its_own_track_and_redraws_the_others() =>
        await HeadlessApp.Session.Dispatch(() =>
        {
            var sliders = new ColorSliders(Rgba.Parse("#336699"), (_, _) => { }, _ => null);
            var window = new Window { Content = sliders, Width = 400, Height = 300 };
            window.Show();
            var tracks = sliders.Rows.Select(r => r.Slider.Background).ToList();
            Assert.All(tracks, Assert.NotNull);

            // The middle slider moves: its own track leads to the same colours, the others' do not.
            sliders.Rows[1].Slider.Value = sliders.Rows[1].Slider.Value > 50 ? 20 : 80;

            Assert.Same(tracks[1], sliders.Rows[1].Slider.Background);
            Assert.NotSame(tracks[0], sliders.Rows[0].Slider.Background);
            Assert.NotSame(tracks[2], sliders.Rows[2].Slider.Background);
            window.Close();
            return Task.FromResult(true);
        }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Nudging_the_eyes_colour_leaves_marking_pictures_alone_unless_one_follows_the_eyes() => OnQ((window, editor) =>
    {
        string Stamp() => Call<string>(window, "LookStamp");
        var skin = Rgba.Parse("#336699");

        // The hair on this species does not follow the eyes.
        window.ShowPart("Head/Hair", "Markings");
        Settle(window);
        var hair = Stamp();
        editor.SetEyes(Rgba.Parse("#aa2222"));
        Assert.Equal(hair, Stamp());
        editor.SetSkin(skin);
        Assert.NotEqual(hair, Stamp());

        // The chest has a marking coloured like the eyes.
        window.ShowPart("Torso/Chest", "Markings");
        Settle(window);
        var chest = Stamp();
        editor.SetEyes(Rgba.Parse("#22aa22"));
        Assert.NotEqual(chest, Stamp());
        return Task.CompletedTask;
    });
}
