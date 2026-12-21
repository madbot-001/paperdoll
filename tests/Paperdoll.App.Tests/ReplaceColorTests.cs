using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>The Replace colour window and the saved palettes under the colour sliders, on made-up fork "a".</summary>
// Run alone: Recent is one list for the whole app, and the palettes use a settings folder of their own.
[Collection(nameof(OwnFolder))]
public class ReplaceColorTests
{
    private const string Eyes = "#336699";
    private const string Other = "#AA2222";

    // Eyes and a Scar share a colour, the skin has its own.
    private static void Dress(MainWindow window)
    {
        TabTests.Apply(window, s => s.SetEyes(Rgba.Parse(Eyes)));
        TabTests.Apply(window, s => s.AddMarking("Torso", "Chest", "Scar"));
        TabTests.Apply(window, s => s.SetMarkingColor("Torso", "Chest", 0, 0, Rgba.Parse(Eyes)));
        Dispatcher.UIThread.RunJobs();
    }

    private static ReplaceColorWindow Open(MainWindow window)
    {
        var dialog = (ReplaceColorWindow)typeof(MainWindow).GetMethod("MakeReplaceColorWindow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [])!;
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static Button Named(Window dialog, string name) => dialog.FindControl<Button>(name)!;

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static CheckBox Box(Window dialog, string name) => dialog.FindControl<CheckBox>(name)!;

    private static void Check(CheckBox box, bool on)
    {
        box.IsChecked = on;
        Dispatcher.UIThread.RunJobs();
    }

    private static string Summary(Window dialog) => dialog.FindControl<TextBlock>("SummaryText")!.Text!;

    private static string Hex(Rgba color) => color.ToHex()[..7];

    // The text of each row of the list.
    private static List<string> Rows(Window dialog) =>
        dialog.FindControl<ListBox>("InUseList")!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text!).ToList();

    [Fact]
    public Task The_menu_item_is_there_once_a_character_is_open() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var item = window.FindControl<MenuItem>("ReplaceColorItem")!;

        Assert.Equal("Replace _colour...", item.Header);
        Assert.True(item.IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_window_lists_the_colours_in_use_and_counts_what_would_change() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        Dress(window);
        var dialog = Open(window);
        try
        {
            // The list: swatch, hex, uses and what they are, the most used first and picked.
            var list = dialog.FindControl<ListBox>("InUseList")!;
            Assert.Equal(2, list.ItemCount);
            Assert.Equal(0, list.SelectedIndex);
            Assert.Equal([Eyes, "×2", "Eyes, Markings"], Rows(dialog).Take(3));
            Assert.Equal(Eyes, Hex(dialog.From!.Value));

            // Replacing a colour with itself is not offered.
            Assert.False(Named(dialog, "ReplaceButton").IsEnabled);
            Assert.Equal("Choose a different colour to replace it with.", Summary(dialog));

            dialog.Target!.Take(Rgba.Parse(Other));
            Dispatcher.UIThread.RunJobs();
            Assert.True(Named(dialog, "ReplaceButton").IsEnabled);
            Assert.Equal("Will update 2 colour entries.", Summary(dialog));

            Check(Box(dialog, "EyesBox"), false);
            Assert.Equal("Will update 1 colour entry.", Summary(dialog));
            Check(Box(dialog, "MarkingsBox"), false);
            Assert.Equal("No matching colours in the selected scope.", Summary(dialog));
            Assert.False(Named(dialog, "ReplaceButton").IsEnabled);
            Check(Box(dialog, "MarkingsBox"), true);
            Assert.True(Named(dialog, "ReplaceButton").IsEnabled);

            // Another colour of the list: the skin, which the Scar does not share.
            list.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Hex(editor.Look!.SkinColor), Hex(dialog.From!.Value));
            Assert.Equal("Will update 1 colour entry.", Summary(dialog));
            Check(Box(dialog, "SkinBox"), false);
            Assert.Equal("No matching colours in the selected scope.", Summary(dialog));
        }
        finally
        {
            dialog.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Replace_changes_the_character_in_one_undo_step_and_closes() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        Dress(window);
        var skin = Hex(editor.Look!.SkinColor);
        var before = editor.File!.ToYaml();
        var dialog = Open(window);
        var closed = false;
        dialog.Closed += (_, _) => closed = true;

        dialog.Target!.Take(Rgba.Parse(Other));
        Dispatcher.UIThread.RunJobs();
        Click(Named(dialog, "ReplaceButton"));

        Assert.True(closed);
        Assert.Equal(Other, Hex(editor.Look!.EyeColor));
        Assert.Equal(Other, Hex(editor.Look.Markings["Torso"]["Chest"][0].Colors[0]));
        Assert.Equal(skin, Hex(editor.Look.SkinColor));
        Assert.Equal("Replace colour", editor.UndoLabel);

        Assert.True(editor.Undo());
        Assert.Equal(before, editor.File.ToYaml());
        // The step before it is the Scar's colour, not another half of this edit.
        Assert.NotEqual("Replace colour", editor.UndoLabel);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Cancel_closes_the_window_and_leaves_the_character_as_it_was() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        Dress(window);
        var before = editor.File!.ToYaml();
        var undoLabel = editor.UndoLabel;
        var dialog = Open(window);
        var closed = false;
        dialog.Closed += (_, _) => closed = true;
        dialog.Target!.Take(Rgba.Parse(Other));
        Assert.True(Named(dialog, "ReplaceButton").IsEnabled);
        var cancel = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Cancel");
        Assert.True(cancel.IsCancel);
        Click(cancel);

        Assert.True(closed);
        Assert.Equal(before, editor.File.ToYaml());
        Assert.Equal(undoLabel, editor.UndoLabel);
        return Task.CompletedTask;
    });

    private static void LoadSettings(MainWindow window) =>
        typeof(MainWindow).GetMethod("LoadSettings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, []);

    private static ColorSliders EyesBlock(MainWindow window) =>
        TabTests.InPage<ColorSliders>(window).Single(c => c.Key == "eyes");

    private static Button PalettesButton(ColorSliders block) =>
        block.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Palettes...");

    private static Button In(ColorSliders block, string content) =>
        block.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == content);

    private static AppSettings ReadSettings(string folder) =>
        JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path.Combine(folder, "settings.json")))!;

    [Fact]
    public async Task A_palette_is_saved_applied_replaced_and_deleted_through_the_settings_and_not_the_character_file()
    {
        // A folder of its own under the test run's, so no other test's settings are touched.
        var data = Path.Combine(TestData.Directory, "palettes-" + Guid.NewGuid().ToString("N"));
        var before = Environment.GetEnvironmentVariable("PAPERDOLL_DATA");
        Environment.SetEnvironmentVariable("PAPERDOLL_DATA", data);
        try
        {
            await TabTests.OnWindow(TestForks.A, (window, editor) =>
            {
                LoadSettings(window);
                Dress(window);
                var exported = editor.Export();
                var eyes = EyesBlock(window);

                // Closed until asked for.
                Assert.DoesNotContain(eyes.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No saved palettes yet.");
                Click(PalettesButton(eyes));
                Assert.Contains(eyes.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No saved palettes yet.");

                // Save the character's colours under a name.
                Click(In(eyes, "Save character colours..."));
                TabTests.Type(eyes.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Name for this palette"), "Blue");
                Click(In(eyes, "Save"));

                var saved = Assert.Single(ReadSettings(data).ColorPalettes);
                Assert.Equal("Blue", saved.Name);
                Assert.Equal(Eyes, saved.Colors[0]);
                Assert.Equal(2, saved.Colors.Count);
                Assert.Equal(exported, editor.Export());

                // Its colours are chips; one click puts the colour on the eyes.
                var chips = eyes.GetVisualDescendants().OfType<Button>().Where(b => ToolTip.GetTip(b) is string tip && tip.StartsWith("Blue #")).ToList();
                Assert.Equal(2, chips.Count);
                var other = chips.Select(c => ((string)ToolTip.GetTip(c)!)[^7..]).Single(h => h != Eyes);
                Click(chips.Single(c => ((string)ToolTip.GetTip(c)!).EndsWith(other)));
                Assert.Equal(other, Hex(editor.Look!.EyeColor));
                Assert.DoesNotContain("Blue", editor.Export());

                // A name in use is asked about before it is replaced.
                TabTests.Apply(window, s => s.SetEyes(Rgba.Parse(Other)));
                // The page was built again, with its Palettes closed.
                eyes = EyesBlock(window);
                Click(PalettesButton(eyes));
                Click(In(eyes, "Save character colours..."));
                TabTests.Type(eyes.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Name for this palette"), "blue");
                Click(In(eyes, "Save"));
                Assert.Contains(eyes.GetVisualDescendants().OfType<TextBlock>(), t => t.Text != null && t.Text.StartsWith("A palette named 'blue' exists"));
                Assert.Equal(Eyes, Assert.Single(ReadSettings(data).ColorPalettes).Colors[0]);
                Click(In(eyes, "Replace"));
                var replaced = Assert.Single(ReadSettings(data).ColorPalettes);
                Assert.Equal("blue", replaced.Name);
                Assert.Contains(Other, replaced.Colors);

                // Delete it.
                Click(In(eyes, "Delete"));
                Assert.Empty(ReadSettings(data).ColorPalettes);
                Assert.Contains(eyes.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No saved palettes yet.");
                Assert.DoesNotContain("blue", editor.Export(), StringComparison.OrdinalIgnoreCase);
                return Task.CompletedTask;
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("PAPERDOLL_DATA", before);
            if (Directory.Exists(data))
                Directory.Delete(data, true);
        }
    }

    [Fact]
    public void Settings_from_before_palettes_load_with_none_and_palettes_round_trip()
    {
        Assert.Empty(JsonSerializer.Deserialize<AppSettings>("""{"Autosave": false}""")!.ColorPalettes);

        var read = JsonSerializer.Deserialize<AppSettings>("""{"ColorPalettes": [{"Name": "Warm", "Colors": ["#FF8800", "#AA2222"]}]}""")!;
        var palette = Assert.Single(read.ColorPalettes);
        Assert.Equal("Warm", palette.Name);
        Assert.Equal(["#FF8800", "#AA2222"], palette.Colors);
        Assert.Equal(palette.Colors, JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(read))!.ColorPalettes[0].Colors);
    }
}
