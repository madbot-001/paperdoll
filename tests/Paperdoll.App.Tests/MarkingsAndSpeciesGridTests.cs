using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;
using static Paperdoll.App.Tests.TabTests;

namespace Paperdoll.App.Tests;

/// <summary>
/// The Markings side list, the hair on Appearance, a marking's page, the grids of markings and
/// species, on a made-up fork "p" whose head takes hair, facial hair, markings and a crest.
/// </summary>
public class MarkingsAndSpeciesGridTests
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
            - map: [ "enum.HumanoidVisualLayers.FacialHair" ]
            - map: [ "enum.HumanoidVisualLayers.HeadTop" ]
            - map: [ "enum.HumanoidVisualLayers.LArm" ]
            - map: [ "enum.HumanoidVisualLayers.Eyes" ]
          - type: InitialBody
            organs:
              Torso: PTorso
              Head: PHead
              ArmLeft: PArm
              Eyes: PEyes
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
              layers: [ Hair, FacialHair, Head, HeadTop ]
              group: HeadGroup
        - type: entity
          id: PArm
          components:
          - type: Organ
            category: ArmLeft
          - type: VisualOrganMarkings
            markingData:
              layers: [ LArm ]
              group: ArmGroup
        - type: entity
          id: PEyes
          components:
          - type: Organ
            category: Eyes
          - type: VisualOrganMarkings
            markingData:
              layers: [ Eyes ]
              group: EyesGroup
        - type: markingsGroup
          id: TorsoGroup
          limits:
            enum.HumanoidVisualLayers.Chest: { limit: 2 }
        - type: markingsGroup
          id: HeadGroup
          limits:
            enum.HumanoidVisualLayers.Hair: { limit: 1 }
            enum.HumanoidVisualLayers.FacialHair: { limit: 1 }
            enum.HumanoidVisualLayers.Head: { limit: 3 }
            enum.HumanoidVisualLayers.HeadTop: { limit: 1 }
        - type: markingsGroup
          id: ArmGroup
          limits:
            enum.HumanoidVisualLayers.LArm: { limit: 2 }
        - type: markingsGroup
          id: EyesGroup
          limits:
            enum.HumanoidVisualLayers.Eyes: { limit: 1, required: true, default: [ EyesA ] }
        - type: marking
          id: ChestScar
          bodyPart: Chest
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: ChestMole
          bodyPart: Chest
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: HairA
          bodyPart: Hair
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: HairB
          bodyPart: Hair
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: Beard
          bodyPart: FacialHair
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: HeadMark
          bodyPart: Head
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: Crest
          bodyPart: HeadTop
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: ArmScar
          bodyPart: LArm
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: EyesA
          bodyPart: Eyes
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        - type: marking
          id: EyesB
          bodyPart: Eyes
          sprites: [ { sprite: Mobs/m.rsi, state: scar } ]
        """;

    private static readonly ForkInfo P = new("p", "Fork P", "o/p", "main", AppearanceModel.New, false, ["p"]);

    private static async Task OnP(Func<MainWindow, EditorSession, Task> test, double width = 1100, double height = 720)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = new EditorSession(TestForks.Store()
            .Add("p", "Resources/Prototypes/body.yml", Prototypes)
            .Add("p", "Resources/Locale/en-US/species.ftl", "species-name-human = Human\nspecies-name-lizard = Lizard\n")
            .Add("p", "Resources/Textures/Mobs/m.rsi/meta.json", """{"version":1,"size":{"x":32,"y":32},"states":[{"name":"scar"}]}"""));
        await editor.LoadForkAsync(P, update: false, ct: ct);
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

    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static string HeaderText(TreeViewItem item) =>
        string.Join(' ', ((Panel)item.Header!).Children.OfType<TextBlock>().Select(t => t.Text));

    private static List<TreeViewItem> Rows(MainWindow window) => Find<TreeView>(window, "Explorer").Items.OfType<TreeViewItem>().ToList();

    private static void ClickButton(Control button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    // Lays the window out, so that the tiles in view are built.
    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static Button Tile(MainWindow window, string gridName, string key)
    {
        var grid = Find<TileGrid>(window, gridName);
        Settle(window);
        return (Button)grid.TileFor(key)!;
    }

    [Fact]
    public Task The_side_list_puts_hair_first_and_flattens_an_organ_whose_one_layer_is_its_name() => OnP((window, _) =>
    {
        window.ShowTab(Markings);

        // Head keeps its other layers; Torso's one layer is not called Torso, so it stays grouped.
        Assert.Equal(["Hair 0/1", "Facial hair 0/1", "Torso", "Head", "Left arm 0/2", "Eyes 1/1"], Rows(window).Select(HeaderText));
        var head = Rows(window).First(r => HeaderText(r) == "Head");
        Assert.Equal(["Head 0/3", "Head top 0/1"], head.Items.OfType<TreeViewItem>().Select(HeaderText));
        Assert.Empty(Rows(window).First(r => HeaderText(r).StartsWith("Left arm")).Items.OfType<TreeViewItem>());
        Assert.Equal("Hair", ((TreeViewItem)Find<TreeView>(window, "Explorer").SelectedItem!).Tag!.GetType().GetProperty("Layer")!.GetValue(((TreeViewItem)Find<TreeView>(window, "Explorer").SelectedItem!).Tag));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_species_that_takes_no_hair_has_none_pinned() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        window.ShowTab(Markings);
        Assert.Equal(["Torso"], Rows(window).Select(r => HeaderText(r).Split(' ')[0]));
        Assert.DoesNotContain(InPage<Button>(window), b => b.Content as string == "Pick hairstyle...");
        window.ShowTab(Appearance);
        Assert.DoesNotContain(InPage<Button>(window), b => b.Content as string == "Pick hairstyle...");
        return Task.CompletedTask;
    });

    [Fact]
    public Task Parts_named_by_organ_still_open_their_row_and_the_path_names_it_once() => OnP((window, editor) =>
    {
        editor.AddMarking("ArmLeft", "LArm", "ArmScar");

        window.ShowPart("ArmLeft");
        var explorer = Find<TreeView>(window, "Explorer");
        Assert.Equal(Markings, window.ShownTab);
        Assert.StartsWith("Left arm", HeaderText((TreeViewItem)explorer.SelectedItem!));
        Assert.Equal(["Fork P", "Human", "Left arm"], Crumbs(window));

        window.ShowPart("ArmLeft/LArm/0");
        Assert.Equal(["Fork P", "Human", "Left arm", "ArmScar"], Crumbs(window));
        Assert.StartsWith("Marking:", Find<TextBlock>(window, "InspectorTitle").Text);

        window.ShowPart("Head/Hair");
        Assert.StartsWith("Hair", HeaderText((TreeViewItem)explorer.SelectedItem!));
        Assert.Equal(["Fork P", "Human", "Head", "Hair"], Crumbs(window));

        window.ShowPart("Head");
        Assert.StartsWith("Head", HeaderText((TreeViewItem)explorer.SelectedItem!));
        return Task.CompletedTask;
    });

    private static List<string> Crumbs(MainWindow window) =>
        Find<WrapPanel>(window, "Breadcrumbs").Children.Select(c => c is Button b ? (string)b.Content! : (c as TextBlock)?.Text ?? "").Where(t => t != "›").ToList();

    [Fact]
    public Task Appearance_shows_the_hair_and_jumps_to_where_it_is_picked() => OnP((window, editor) =>
    {
        // None yet: the row says so and the button opens the hair layer of Markings.
        Assert.Contains(InPage<TextBlock>(window), t => t.Text == "Facial hair");
        var pick = InPage<Button>(window).Single(b => b.Content as string == "Pick hairstyle...");
        Assert.Contains(InPage<TextBlock>(window), t => t.Text == "None");
        ClickButton(pick);
        Assert.Equal(Markings, window.ShownTab);
        Assert.StartsWith("Hair", HeaderText((TreeViewItem)Find<TreeView>(window, "Explorer").SelectedItem!));

        editor.AddMarking("Head", "Hair", "HairB");
        editor.AddMarking("Head", "FacialHair", "Beard");
        window.ShowTab(Appearance);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(InPage<TextBlock>(window), t => t.Text == "HairB");
        Assert.Contains(InPage<TextBlock>(window), t => t.Text == "Beard");
        // The colour is there to change, as a swatch with its hex.
        Assert.Equal(2, InPage<Button>(window).Count(b => b.Flyout != null));

        var choose = InPage<Button>(window).Single(b => b.Content as string == "Choose...");
        ClickButton(choose);
        Assert.StartsWith("Facial hair", HeaderText((TreeViewItem)Find<TreeView>(window, "Explorer").SelectedItem!));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Appearance_puts_the_hair_right_after_the_identity_section() => OnP((window, _) =>
    {
        var headings = InPage<TextBlock>(window).Select(t => t.Text).Where(t => t is "Identity" or "Hair" or "Colours" or "Round start").Distinct().ToList();

        Assert.Equal(["Identity", "Hair", "Colours", "Round start"], headings);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Appearance_shows_hair_on_the_old_model_too() => TabTests.OnWindow(TestForks.D, (window, editor) =>
    {
        editor.AddMarking("Hair", "Hair", "HairShort");
        window.ShowTab(Appearance);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(InPage<TextBlock>(window), t => t.Text == "HairShort");
        ClickButton(InPage<Button>(window).Single(b => b.Content as string == "Pick hairstyle..."));
        Assert.Equal(Markings, window.ShownTab);
        // On the old model hair is a category of its own, one row in the list.
        Assert.Equal("Hair", Rows(window)[0].Tag!.GetType().GetProperty("Organ")!.GetValue(Rows(window)[0].Tag));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_marking_page_has_up_down_and_remove_in_its_caption_and_sliders_in_place() => OnP((window, editor) =>
    {
        editor.AddMarking("Torso", "Chest", "ChestScar");
        editor.AddMarking("Torso", "Chest", "ChestMole");
        window.ShowPart("Torso/Chest/0");
        Settle(window);

        var actions = Find<StackPanel>(window, "PageActions");
        Assert.True(actions.IsEffectivelyVisible);
        Assert.Contains(Find<Border>(window, "PageCaption"), actions.GetVisualAncestors());
        var buttons = actions.Children.OfType<Button>().ToList();
        Assert.Equal(["Up", "Down", "Remove"], buttons.Select(b => (string)b.Content!));
        Assert.Equal([false, true, true], buttons.Select(b => b.IsEnabled));
        // Nowhere on the page's scrolling part.
        Assert.DoesNotContain(InPage<Button>(window), b => b.Content as string is "Up" or "Down" or "Remove");

        // The colour has its sliders, which edit the marking.
        var sliders = Assert.Single(InPage<ColorSliders>(window));
        Assert.Equal("marking/Torso/Chest/0/0", sliders.Key);
        editor.SetMarkingColor("Torso", "Chest", 0, 0, Rgba.Parse("#336699"));
        window.ShowPart("Torso/Chest/0");
        sliders = Assert.Single(InPage<ColorSliders>(window));
        Type(sliders.Rows[0].Number, "120");
        sliders.Rows[1].Number.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Rgba.Parse("#329932"), editor.Look!.Markings["Torso"]["Chest"][0].Colors[0]);

        // Down moves it below the other and the page follows it.
        ClickButton(Find<StackPanel>(window, "PageActions").Children.OfType<Button>().Single(b => (string)b.Content! == "Down"));
        Assert.Equal("ChestMole", editor.Look.Markings["Torso"]["Chest"][0].Id);
        Assert.Equal("Marking: ChestScar", Find<TextBlock>(window, "InspectorTitle").Text);
        Assert.Equal([true, false, true], Find<StackPanel>(window, "PageActions").Children.OfType<Button>().Select(b => b.IsEnabled));

        ClickButton(Find<StackPanel>(window, "PageActions").Children.OfType<Button>().Single(b => (string)b.Content! == "Remove"));
        Assert.Equal(["ChestMole"], editor.Look.Markings["Torso"]["Chest"].Select(e => e.Id));
        Assert.False(Find<StackPanel>(window, "PageActions").IsVisible);

        // On a page that is not a marking's there is nothing there.
        window.ShowTab(Appearance);
        Assert.False(Find<StackPanel>(window, "PageActions").IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Markings_gives_the_browser_most_of_the_height_unless_the_user_moved_the_split() => OnP((window, _) =>
    {
        var rows = Find<Grid>(window, "PageArea").RowDefinitions;
        window.ShowTab(Markings);
        Assert.Equal(new GridLength(2, GridUnitType.Star), rows[0].Height);
        Assert.Equal(new GridLength(3, GridUnitType.Star), rows[2].Height);

        window.ShowTab(Jobs);
        Assert.NotEqual(new GridLength(3, GridUnitType.Star), rows[2].Height);

        window.ShowTab(Markings);
        rows[0].Height = new GridLength(150);
        window.ShowTab(Appearance);
        window.ShowTab(Markings);
        Assert.Equal(new GridLength(150), rows[0].Height);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_markings_open_as_a_grid_and_the_list_button_swaps_to_the_table() => OnP((window, _) =>
    {
        window.ShowTab(Markings);
        Settle(window);
        var tiles = Find<TileGrid>(window, "MarkingTiles");
        var table = Find<DataGrid>(window, "MarkingGrid");
        Assert.True(window.MarkingsAsGrid);
        Assert.True(tiles.IsEffectivelyVisible);
        Assert.False(table.IsVisible);
        Assert.Contains("on", Find<Button>(window, "MarkingsGridButton").Classes);

        ClickButton(Find<Button>(window, "MarkingsListButton"));
        Assert.False(window.MarkingsAsGrid);
        Assert.False(tiles.IsVisible);
        Assert.True(table.IsVisible);
        Assert.Contains("on", Find<Button>(window, "MarkingsListButton").Classes);
        Assert.DoesNotContain("on", Find<Button>(window, "MarkingsGridButton").Classes);

        ClickButton(Find<Button>(window, "MarkingsGridButton"));
        Assert.True(window.MarkingsAsGrid);
        return Task.CompletedTask;
    });

    [Fact]
    public Task One_click_on_a_one_marking_layer_puts_the_marking_on_swaps_it_or_takes_it_off() => OnP((window, editor) =>
    {
        window.ShowPart("Head/Hair", "Markings");
        var tiles = Find<TileGrid>(window, "MarkingTiles");
        Settle(window);
        // None first, as the layer is not required, then the markings by name.
        Assert.Equal(["none/Head/Hair", "Head/Hair/HairA", "Head/Hair/HairB"], tiles.Keys);
        Assert.Equal("none/Head/Hair", tiles.SelectedKey);

        ClickButton(Tile(window, "MarkingTiles", "Head/Hair/HairA"));
        Assert.Equal(["HairA"], editor.Look!.Markings["Head"]["Hair"].Select(e => e.Id));
        // The page opens on the marking, for its colours, and the picture is the one chosen.
        Assert.Equal("Marking: HairA", Find<TextBlock>(window, "InspectorTitle").Text);
        Assert.Equal("Head/Hair/HairA", tiles.SelectedKey);
        Assert.Contains("marked", Tile(window, "MarkingTiles", "Head/Hair/HairA").Classes);

        ClickButton(Tile(window, "MarkingTiles", "Head/Hair/HairB"));
        Assert.Equal(["HairB"], editor.Look.Markings["Head"]["Hair"].Select(e => e.Id));
        Assert.Equal("Head/Hair/HairB", tiles.SelectedKey);
        Assert.Contains("Replaced HairA with HairB", Find<TextBlock>(window, "StatusText").Text);

        // The marking worn: a click opens its page and changes nothing.
        window.ShowPart("Head/Hair");
        ClickButton(Tile(window, "MarkingTiles", "Head/Hair/HairB"));
        Assert.Equal(["HairB"], editor.Look.Markings["Head"]["Hair"].Select(e => e.Id));
        Assert.Equal("Marking: HairB", Find<TextBlock>(window, "InspectorTitle").Text);

        window.ShowPart("Head/Hair");
        ClickButton(Tile(window, "MarkingTiles", "none/Head/Hair"));
        Assert.Empty(editor.Look.Markings["Head"].GetValueOrDefault("Hair") ?? []);
        Assert.Equal("none/Head/Hair", tiles.SelectedKey);
        Assert.StartsWith("Layer:", Find<TextBlock>(window, "InspectorTitle").Text);
        // Nothing to take off now: a second click does nothing.
        ClickButton(Tile(window, "MarkingTiles", "none/Head/Hair"));
        Assert.Empty(editor.Look.Markings["Head"].GetValueOrDefault("Hair") ?? []);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Each_marking_picture_is_drawn_sharp_a_moment_after_its_tile_shows_and_the_scope_names_the_layer() => OnP((window, _) =>
    {
        window.ShowPart("ArmLeft", "Markings");
        var tile = Tile(window, "MarkingTiles", "ArmLeft/LArm/ArmScar");
        // Drawn a turn after the tile is up, so that a page of them never holds the window.
        Dispatcher.UIThread.RunJobs();
        var picture = Assert.Single(tile.GetVisualDescendants().OfType<Image>());
        Assert.NotNull(picture.Source);
        Assert.Equal((48, 48), (picture.Width, picture.Height));
        Assert.Equal(Avalonia.Media.Imaging.BitmapInterpolationMode.None, Avalonia.Media.RenderOptions.GetBitmapInterpolationMode(picture));
        Assert.Equal("For Left arm", Find<TextBlock>(window, "MarkingScope").Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_required_one_marking_layer_has_no_none_picture() => OnP((window, editor) =>
    {
        window.ShowPart("Eyes", "Markings");
        var tiles = Find<TileGrid>(window, "MarkingTiles");
        Settle(window);
        Assert.Equal(["Eyes/Eyes/EyesA", "Eyes/Eyes/EyesB"], tiles.Keys);
        Assert.Equal("Eyes/Eyes/EyesA", tiles.SelectedKey);

        ClickButton(Tile(window, "MarkingTiles", "Eyes/Eyes/EyesB"));
        Assert.Equal(["EyesB"], editor.Look!.Markings["Eyes"]["Eyes"].Select(e => e.Id));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_layer_that_takes_several_chooses_on_a_click_and_adds_with_the_button_or_a_double_click() => OnP((window, editor) =>
    {
        window.ShowPart("Torso/Chest", "Markings");
        var tiles = Find<TileGrid>(window, "MarkingTiles");
        var add = Find<Button>(window, "AddMarkingButton");
        Settle(window);
        Assert.Equal(["Torso/Chest/ChestMole", "Torso/Chest/ChestScar"], tiles.Keys);
        Assert.False(add.IsEnabled);

        ClickButton(Tile(window, "MarkingTiles", "Torso/Chest/ChestScar"));
        Assert.Equal("Torso/Chest/ChestScar", tiles.SelectedKey);
        Assert.True(add.IsEnabled);
        Assert.False(editor.Look!.Markings.TryGetValue("Torso", out var chest) && chest.GetValueOrDefault("Chest")?.Count > 0);

        ClickButton(add);
        Assert.Equal(["ChestScar"], editor.Look.Markings["Torso"]["Chest"].Select(e => e.Id));
        Assert.False(add.IsEnabled);
        Assert.Contains("marked", Tile(window, "MarkingTiles", "Torso/Chest/ChestScar").Classes);

        var mole = Tile(window, "MarkingTiles", "Torso/Chest/ChestMole");
        ClickButton(mole);
        var pointer = new Pointer(0, PointerType.Mouse, true);
        var release = new PointerReleasedEventArgs(mole, pointer, window, default, 0, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left);
        mole.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, release));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["ChestScar", "ChestMole"], editor.Look.Markings["Torso"]["Chest"].Select(e => e.Id));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_pictures_are_reached_by_keyboard() => OnP((window, editor) =>
    {
        window.ShowPart("Head/Hair", "Markings");
        var tiles = Find<TileGrid>(window, "MarkingTiles");
        Settle(window);

        // Tab stops on one picture, the chosen one, not on every picture in view.
        var none = Tile(window, "MarkingTiles", "none/Head/Hair");
        Assert.Equal(["none/Head/Hair"], Enumerable.Range(0, tiles.Keys.Count).Select(i => tiles.TileFor(tiles.Keys[i])).Where(t => t != null && t.IsTabStop).Select(t => (string)t!.DataContext!));
        none.Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();
        Assert.True(none.IsFocused);

        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(tiles.TileFor("Head/Hair/HairA")!.IsFocused);
        window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(tiles.TileFor("Head/Hair/HairB")!.IsFocused);
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(tiles.TileFor("Head/Hair/HairA")!.IsFocused);

        // Enter picks the one with the focus, as a click does.
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["HairA"], editor.Look!.Markings["Head"]["Hair"].Select(e => e.Id));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task A_long_list_builds_only_the_pictures_in_view_and_keeps_its_place()
    {
        var ct = TestContext.Current.CancellationToken;
        await HeadlessApp.Session.Dispatch(() =>
        {
            var built = new List<string>();
            var grid = new TileGrid { TileWidth = 80, TileHeight = 90 };
            grid.Build = key =>
            {
                built.Add(key);
                return new TextBlock { Text = key };
            };
            var window = new Window { Width = 500, Height = 400, Content = grid };
            window.Show();
            var keys = Enumerable.Range(0, 5000).Select(i => $"k{i}").ToList();
            grid.SetKeys(keys, "one");
            Settle(window);
            Assert.True(grid.Viewport.Height > 0, $"before: offset {grid.Offset.Y}, viewport {grid.Viewport.Height}, extent {grid.Extent.Height}, built {grid.BuiltCount}");
            Assert.InRange(grid.BuiltCount, 10, 150);
            Assert.InRange(built.Count, 10, 150);

            // Far down: those are built, and the first ones no longer.
            grid.FocusTile(4000);
            Dispatcher.UIThread.RunJobs();
            Settle(window);
            Assert.True(grid.TileFor("k4000") != null, $"offset {grid.Offset.Y}, viewport {grid.Viewport.Height}, extent {grid.Extent.Height}, built {grid.BuiltCount}");
            Assert.True(grid.TileFor("k4000")!.IsFocused);
            Assert.Null(grid.TileFor("k0"));
            Assert.InRange(grid.BuiltCount, 10, 150);

            // The same tiles again leave the scroll and the focus; the stamp changing builds them anew, in place.
            var offset = grid.Offset.Y;
            grid.SetKeys(keys, "one");
            Assert.Equal(offset, grid.Offset.Y);
            grid.SetKeys(keys, "two");
            Settle(window);
            Assert.Equal(offset, grid.Offset.Y);
            Assert.True(grid.TileFor("k4000")!.IsFocused);
            window.Close();
            return true;
        }, ct);
    }

    [Fact]
    public Task The_species_open_as_portraits_a_click_chooses_and_a_double_click_uses() => OnP((window, editor) =>
    {
        window.ShowSpeciesPicker();
        Settle(window);
        var tiles = Find<TileGrid>(window, "SpeciesTiles");
        var use = Find<Button>(window, "UseSpeciesButton");
        Assert.True(window.SpeciesAsGrid);
        Assert.Equal(["Human", "Lizard"], tiles.Keys);
        // The character's own species is the one chosen, and the button names it.
        Assert.Equal("Human", tiles.SelectedKey);
        Assert.Equal("Use Human", use.Content);
        Assert.Contains("primary", use.Classes);

        // Each tile has its portrait (put in a moment after the tile shows), its name and a line of what the species is.
        var lizard = Tile(window, "SpeciesTiles", "Lizard");
        Assert.Contains(lizard.GetVisualDescendants().OfType<Image>(), i => i.Source != null && i.Width == 64);
        Assert.Contains(lizard.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == editor.DisplayName(editor.Content!.Characters.Species["Lizard"]));
        Assert.Contains(lizard.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("ages") == true);

        ClickButton(lizard);
        Assert.Equal("Lizard", tiles.SelectedKey);
        Assert.Equal("Human", editor.Look!.Species);
        Assert.Contains("chosen", lizard.Classes);

        var pointer = new Pointer(0, PointerType.Mouse, true);
        var release = new PointerReleasedEventArgs(lizard, pointer, window, default, 0, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left);
        lizard.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, release));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Lizard", editor.Look.Species);
        Assert.False(window.PickingSpecies);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_species_table_is_one_click_away_and_follows_the_choice() => OnP((window, editor) =>
    {
        window.ShowSpeciesPicker();
        Settle(window);
        ClickButton(Tile(window, "SpeciesTiles", "Lizard"));

        ClickButton(Find<Button>(window, "SpeciesListButton"));
        Settle(window);
        var table = Find<DataGrid>(window, "SpeciesGrid");
        Assert.False(window.SpeciesAsGrid);
        Assert.True(table.IsEffectivelyVisible);
        Assert.False(Find<TileGrid>(window, "SpeciesTiles").IsVisible);
        Assert.Equal("Lizard", ((SpeciesRow)table.SelectedItem!).Id);

        // A row picked in the table is the one the button takes, and the portraits show it too.
        table.SelectedItem = ((IEnumerable<SpeciesRow>)table.ItemsSource!).First(r => r.Id == "Human");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Use Human", Find<Button>(window, "UseSpeciesButton").Content);
        ClickButton(Find<Button>(window, "SpeciesGridButton"));
        Assert.Equal("Human", Find<TileGrid>(window, "SpeciesTiles").SelectedKey);
        return Task.CompletedTask;
    });

    private static bool Dirty(MainWindow window) =>
        (bool)typeof(MainWindow).GetField("_dirty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;

    [Fact]
    public Task Choosing_a_species_previews_it_without_changing_the_character() => OnP((window, editor) =>
    {
        window.ShowSpeciesPicker();
        Settle(window);
        var file = editor.Export();
        Assert.Null(editor.TrialSpecies);

        ClickButton(Tile(window, "SpeciesTiles", "Lizard"));

        // The preview shows a Lizard; the character, its file, undo and the working copy are as they were.
        Assert.Equal("Lizard", editor.TrialSpecies);
        Assert.Equal("Human", editor.Look!.Species);
        Assert.Equal(file, editor.Export());
        Assert.False(editor.CanUndo);
        Assert.False(Dirty(window));
        Assert.Contains("Previewing as", Find<TextBlock>(window, "StatusText").Text);

        // The character's own species shown again is no preview.
        ClickButton(Tile(window, "SpeciesTiles", "Human"));
        Assert.Null(editor.TrialSpecies);

        // The table's rows preview too.
        ClickButton(Find<Button>(window, "SpeciesListButton"));
        var table = Find<DataGrid>(window, "SpeciesGrid");
        table.SelectedItem = ((IEnumerable<SpeciesRow>)table.ItemsSource!).First(r => r.Id == "Lizard");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Lizard", editor.TrialSpecies);
        Assert.False(editor.CanUndo);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Leaving_the_species_choice_puts_the_characters_own_species_back_in_the_preview() => OnP((window, editor) =>
    {
        window.ShowSpeciesPicker();
        Settle(window);
        ClickButton(Tile(window, "SpeciesTiles", "Lizard"));
        Assert.Equal("Lizard", editor.TrialSpecies);

        ClickButton(Find<Button>(window, "SpeciesBackButton"));
        Assert.False(window.PickingSpecies);
        Assert.Null(editor.TrialSpecies);
        Assert.Equal("Human", editor.Look!.Species);
        Assert.False(editor.CanUndo);

        // Another tab ends it as well.
        window.ShowSpeciesPicker();
        Settle(window);
        ClickButton(Tile(window, "SpeciesTiles", "Lizard"));
        Assert.Equal("Lizard", editor.TrialSpecies);
        window.ShowTab(Jobs);
        Assert.Null(editor.TrialSpecies);
        Assert.False(editor.CanUndo);
        Assert.False(Dirty(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Using_the_previewed_species_changes_the_character_in_one_undo_step() => OnP((window, editor) =>
    {
        window.ShowSpeciesPicker();
        Settle(window);
        ClickButton(Tile(window, "SpeciesTiles", "Lizard"));

        ClickButton(Find<Button>(window, "UseSpeciesButton"));

        Assert.Null(editor.TrialSpecies);
        Assert.Equal("Lizard", editor.Look!.Species);
        Assert.True(editor.CanUndo);
        editor.Undo();
        Assert.Equal("Human", editor.Look.Species);
        Assert.False(editor.CanUndo);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Enter_on_a_species_tile_uses_it_as_a_double_click_does() => OnP((window, editor) =>
    {
        window.ShowSpeciesPicker();
        Settle(window);
        var lizard = Tile(window, "SpeciesTiles", "Lizard");
        lizard.Focus();
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs();

        Assert.False(window.PickingSpecies);
        Assert.Equal("Lizard", editor.Look!.Species);
        return Task.CompletedTask;
    });

    // How many steps Undo takes back, which leaves the character as it was first.
    private static int Steps(EditorSession editor)
    {
        var steps = 0;
        while (editor.Undo())
            steps++;
        return steps;
    }

    [Fact]
    public Task A_single_click_marking_swap_is_one_undo_step() => OnP((window, editor) =>
    {
        window.ShowPart("Head/Hair", "Markings");
        var start = editor.File!.ToYaml();

        ClickButton(Tile(window, "MarkingTiles", "Head/Hair/HairA"));
        Assert.Equal(["HairA"], editor.Look!.Markings["Head"]["Hair"].Select(e => e.Id));
        var hairA = editor.File.ToYaml();
        window.ShowPart("Head/Hair", "Markings");
        ClickButton(Tile(window, "MarkingTiles", "Head/Hair/HairB"));
        Assert.Equal(["HairB"], editor.Look.Markings["Head"]["Hair"].Select(e => e.Id));

        // The swap is one step: undoing it brings the first marking back, not an empty layer.
        Assert.True(editor.Undo());
        Assert.Equal(hairA, editor.File.ToYaml());
        Assert.Equal(1, Steps(editor));
        Assert.Equal(start, editor.File.ToYaml());
        return Task.CompletedTask;
    });

    [Fact]
    public Task Dragging_the_inline_colour_sliders_on_a_marking_page_is_one_undo_step() => OnP((window, editor) =>
    {
        editor.AddMarking("Head", "Hair", "HairA");
        window.ShowPart("Head/Hair/0", "Markings");
        var sliders = InPage<ColorSliders>(window).First();
        // Value: the colour is white, so a hue would not change it.
        var slider = sliders.Rows[2].Slider;
        var before = editor.File!.ToYaml();
        var color = editor.Look!.Markings["Head"]["Hair"][0].Colors[0];

        window.UpdateLayout();
        slider.BringIntoView();
        window.UpdateLayout();
        var thumb = slider.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>().Single();
        var from = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
        window.MouseDown(from, MouseButton.Left);
        // Several ticks of one drag.
        foreach (var along in new[] { 0.2, 0.4, 0.6, 0.8 })
            window.MouseMove(slider.TranslatePoint(new Point(slider.Bounds.Width * along, slider.Bounds.Height / 2), window)!.Value, RawInputModifiers.LeftMouseButton);
        var to = slider.TranslatePoint(new Point(slider.Bounds.Width * 0.9, slider.Bounds.Height / 2), window)!.Value;
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.NotEqual(color, editor.Look.Markings["Head"]["Hair"][0].Colors[0]);
        // One step takes the whole drag back; the only other step is the marking being added.
        Assert.True(editor.Undo());
        Assert.Equal(before, editor.File.ToYaml());
        Assert.Equal(1, Steps(editor));
        return Task.CompletedTask;
    });

    private static void Choose(MainWindow window, string item)
    {
        Find<MenuItem>(window, item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task Undo_while_choosing_a_species_leaves_the_choice_and_keeps_the_undone_character() => OnP((window, editor) =>
    {
        editor.AddMarking("Head", "Hair", "HairA");
        window.ShowTab(Appearance);
        window.ShowSpeciesPicker();
        Settle(window);
        ClickButton(Tile(window, "SpeciesTiles", "Lizard"));
        Assert.Equal("Lizard", editor.TrialSpecies);

        Choose(window, "UndoItem");

        Assert.False(window.PickingSpecies);
        Assert.Null(editor.TrialSpecies);
        Assert.Equal("Human", editor.Look!.Species);
        Assert.Empty(editor.Look.Markings["Head"].GetValueOrDefault("Hair") ?? []);

        // Redo does the same.
        window.ShowSpeciesPicker();
        Settle(window);
        ClickButton(Tile(window, "SpeciesTiles", "Lizard"));
        Assert.Equal("Lizard", editor.TrialSpecies);
        Choose(window, "RedoItem");
        Assert.False(window.PickingSpecies);
        Assert.Null(editor.TrialSpecies);
        Assert.Equal("HairA", editor.Look.Markings["Head"]["Hair"][0].Id);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Undo_and_redo_name_a_big_edit_and_keep_the_plain_line_for_the_rest() => OnP((window, editor) =>
    {
        string Status() => Find<TextBlock>(window, "StatusText").Text!;
        editor.AddMarking("Head", "Hair", "HairA");
        editor.Randomize(Core.Characters.RandomParts.All, new Random(3));
        editor.ChangeSpecies("Lizard");
        window.ShowTab(Appearance);

        Choose(window, "UndoItem");
        Assert.Equal("Undid species change.", Status());
        Choose(window, "UndoItem");
        Assert.Equal("Undid Random.", Status());
        Choose(window, "UndoItem");
        Assert.Equal("Took back the last change.", Status());

        Choose(window, "RedoItem");
        Assert.Equal("Did the change again.", Status());
        Choose(window, "RedoItem");
        Assert.Equal("Redid Random.", Status());
        return Task.CompletedTask;
    });

    [Fact]
    public Task Buttons_that_add_are_hidden_on_a_one_marking_layer_shown_as_pictures_only() => OnP((window, editor) =>
    {
        static Button? AddLine(MainWindow w) => InPage<Button>(w).FirstOrDefault(b => b.Content as string is "Add a marking..." or "Swap for another...");
        var add = Find<Button>(window, "AddMarkingButton");

        window.ShowPart("Head/Hair", "Markings");
        Settle(window);
        Assert.False(add.IsVisible);
        Assert.False(AddLine(window)!.IsVisible);

        // The table has no click-to-swap, so there the buttons are needed.
        ClickButton(Find<Button>(window, "MarkingsListButton"));
        Assert.True(add.IsVisible);
        Assert.True(AddLine(window)!.IsVisible);
        ClickButton(Find<Button>(window, "MarkingsGridButton"));
        Assert.False(add.IsVisible);
        Assert.False(AddLine(window)!.IsVisible);

        // A layer that takes several keeps them.
        window.ShowPart("Torso/Chest", "Markings");
        Settle(window);
        Assert.True(add.IsVisible);
        Assert.True(AddLine(window)!.IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_marking_page_has_its_picture_and_name_in_one_row_above_the_colours() => OnP((window, editor) =>
    {
        editor.AddMarking("Torso", "Chest", "ChestScar");
        window.ShowPart("Torso/Chest/0", "Markings");
        Settle(window);

        var name = InPage<TextBlock>(window).Single(t => t.Text == "ChestScar" && t.Parent is StackPanel);
        var row = (StackPanel)name.Parent!;
        var picture = Assert.Single(row.Children.OfType<Image>());
        Assert.Equal((48, 48), (picture.Width, picture.Height));
        // No row of its own for the picture.
        Assert.DoesNotContain(InPage<TextBlock>(window), t => t.Text == "Picture");
        Assert.Single(InPage<ColorSliders>(window));
        Assert.True(InPage<ColorSliders>(window).Single().Bounds.Bottom < 700, "the sliders are below the fold");
        return Task.CompletedTask;
    });

    [Fact]
    public Task Swapping_hair_names_the_hair_it_replaces_not_a_marking_on_another_layer_of_the_head() => OnP((window, editor) =>
    {
        // Worn first, so it comes first among the head's layers.
        editor.AddMarking("Head", "Head", "HeadMark");
        editor.AddMarking("Head", "Hair", "HairA");
        window.ShowPart("Head/Hair", "Markings");

        ClickButton(Tile(window, "MarkingTiles", "Head/Hair/HairB"));

        Assert.Equal(["HairB"], editor.Look!.Markings["Head"]["Hair"].Select(e => e.Id));
        Assert.Equal(["HeadMark"], editor.Look.Markings["Head"]["Head"].Select(e => e.Id));
        var status = Find<TextBlock>(window, "StatusText").Text;
        Assert.Contains("Replaced HairA with HairB", status);
        Assert.DoesNotContain("HeadMark", status);
        return Task.CompletedTask;
    });
}
