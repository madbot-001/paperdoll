using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;
using static Paperdoll.App.Tests.TabTests;

namespace Paperdoll.App.Tests;

/// <summary>View > Technical details: ids, file paths and the Source tab, hidden until asked for.</summary>
public class TechnicalDetailsTests
{
    internal static List<string?> Labels(MainWindow window) => InPage<TextBlock>(window).Select(t => t.Text).ToList();

    internal static List<string> Columns(MainWindow window, string grid) =>
        Find<DataGrid>(window, grid).Columns.Where(c => c.IsVisible).Select(c => (string)c.Header!).ToList();

    internal static MenuItem Technical(MainWindow window) =>
        Find<MenuItem>(window, "ViewMenu").Items.OfType<MenuItem>().Single(i => ((string)i.Header!).Replace("_", "") == "Technical details");

    [Fact]
    public Task Technical_details_are_off_until_asked_for() => OnWindow(TestForks.A, (window, _) =>
    {
        Assert.False(window.ShowTechnicalDetails);
        Assert.False(Technical(window).IsChecked);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Appearance_shows_its_File_section_only_with_technical_details() => OnWindow(TestForks.A, (window, _) =>
    {
        Assert.DoesNotContain("File", Labels(window));
        Assert.DoesNotContain("Fork label", Labels(window));
        Assert.DoesNotContain("Format", Labels(window));
        Assert.Contains("Spawn priority", Labels(window));

        window.ShowTechnicalDetails = true;
        Assert.Contains("File", Labels(window));
        Assert.Contains("Fork label", Labels(window));
        Assert.Contains("Format", Labels(window));

        window.ShowTechnicalDetails = false;
        Assert.DoesNotContain("Fork label", Labels(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_skin_hint_names_the_prototype_class_only_with_technical_details() => OnWindow(TestForks.A, (window, _) =>
    {
        static List<string?> Hints(MainWindow w) => Labels(w).Where(t => t != null && t.Contains("slider", StringComparison.OrdinalIgnoreCase) || t?.Contains("allowed colour") == true).ToList();

        var plain = Hints(window);
        Assert.Single(plain);
        Assert.DoesNotContain(":", plain[0]);

        window.ShowTechnicalDetails = true;
        var technical = Assert.Single(Hints(window));
        Assert.Contains(": ", technical!);
        Assert.EndsWith(plain[0]!.ToLowerInvariant()[1..], technical!.ToLowerInvariant());

        window.ShowTechnicalDetails = false;
        Assert.Equal(plain, Hints(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_organ_page_hides_its_entity_and_paths_and_gets_them_back() => OnWindow(TestForks.A, (window, _) =>
    {
        window.ShowPart("Torso");
        string[] technical = ["Entity", "Drawn on", "Sprite", "Per sex", "Markings group"];
        Assert.Contains("Category", Labels(window));
        Assert.Contains("Marking layers", Labels(window));
        Assert.All(technical, label => Assert.DoesNotContain(label, Labels(window)));

        window.ShowTechnicalDetails = true;
        Assert.Contains("Entity", Labels(window));
        Assert.Contains("Markings group", Labels(window));

        window.ShowTechnicalDetails = false;
        Assert.All(technical, label => Assert.DoesNotContain(label, Labels(window)));
        Assert.Contains("Category", Labels(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_marking_page_hides_its_id_sprites_and_source_and_gets_them_back() => OnWindow(TestForks.A, (window, editor) =>
    {
        editor.AddMarking("Torso", "Chest", "Scar");
        window.ShowPart("Torso/Chest/0");
        Assert.Contains("Colours", Labels(window));
        Assert.Contains("Layer", Labels(window));
        foreach (var label in new[] { "Id", "Sprites", "Source", "Defined in" })
            Assert.DoesNotContain(label, Labels(window));

        window.ShowTechnicalDetails = true;
        foreach (var label in new[] { "Id", "Sprites", "Source", "Defined in" })
            Assert.Contains(label, Labels(window));

        window.ShowTechnicalDetails = false;
        foreach (var label in new[] { "Id", "Sprites", "Source", "Defined in" })
            Assert.DoesNotContain(label, Labels(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Tables_hide_their_id_path_and_licence_columns_and_the_rest_fills_the_width() => OnWindow(TestForks.A, (window, _) =>
    {
        (string Grid, string[] Technical)[] tables =
        [
            ("SpeciesGrid", ["Skin rule", "Marking layers", "Id", "Defined in"]),
            ("MarkingGrid", ["Licence", "Id", "Defined in"]),
            ("JobGrid", ["Id"]),
            ("TraitGrid", ["Id", "Defined in"]),
            ("WardrobeGrid", ["Id"]),
            ("GearGrid", ["Id"]),
        ];
        foreach (var (grid, technical) in tables)
        {
            var all = Find<DataGrid>(window, grid).Columns.Select(c => c.Header as string).ToList();
            Assert.All(technical, header => Assert.Contains(header, all));
            Assert.All(technical, header => Assert.DoesNotContain(header, Columns(window, grid)));
            // The last column left takes the width the hidden ones had.
            var last = Find<DataGrid>(window, grid).Columns.Last(c => c.IsVisible);
            Assert.True(last.Width.IsStar, $"{grid}: {last.Header}");
        }

        window.ShowTechnicalDetails = true;
        foreach (var (grid, technical) in tables)
        {
            Assert.All(technical, header => Assert.Contains(header, Columns(window, grid)));
            Assert.Equal(1, Find<DataGrid>(window, grid).Columns.Count(c => c.Width.IsStar));
        }

        window.ShowTechnicalDetails = false;
        Assert.DoesNotContain("Id", Columns(window, "MarkingGrid"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_credits_keep_their_licences_whatever_is_shown() => OnWindow(TestForks.A, (window, _) =>
    {
        Assert.Contains("Licence", Columns(window, "CreditsGrid"));
        window.ShowTechnicalDetails = true;
        window.ShowTechnicalDetails = false;
        Assert.Contains("Licence", Columns(window, "CreditsGrid"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Source_tab_is_in_the_strip_only_with_technical_details() => OnWindow(TestForks.A, (window, _) =>
    {
        Assert.DoesNotContain(Source, window.TabsShown);
        var strip = Find<Paperdoll.App.Controls.TabStripPanel>(window, "TabStrip");
        Assert.DoesNotContain(Source, strip.Children.Select(c => c.Tag));

        window.ShowTechnicalDetails = true;
        Assert.Equal(Source, window.TabsShown[^1]);
        Assert.Contains(Source, strip.Children.Select(c => c.Tag));

        window.ShowTechnicalDetails = false;
        Assert.DoesNotContain(Source, window.TabsShown);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Wardrobe_strip_leaves_Source_out_too_until_technical_details_are_on() => OnWindow(TestForks.W, (window, editor) =>
    {
        editor.DressUpShown = true;
        window.ShowTechnicalDetails = true;
        window.ShowTechnicalDetails = false;

        Assert.Equal([Wardrobe, Credits, Messages], window.TabsShown);
        window.ShowTechnicalDetails = true;
        Assert.Equal([Wardrobe, Credits, Messages, Source], window.TabsShown);
        return Task.CompletedTask;
    });

    [Fact]
    public Task View_Source_opens_the_Source_tab_and_turns_technical_details_on() => OnWindow(TestForks.A, (window, _) =>
    {
        var source = Find<MenuItem>(window, "ViewMenu").Items.OfType<MenuItem>().Single(i => ((string)i.Header!).Replace("_", "") == "Source");
        source.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.ShowTechnicalDetails);
        Assert.True(Technical(window).IsChecked);
        Assert.Equal(Source, window.ShownTab);
        Assert.Contains("name:", Find<TextBox>(window, "SourceText").Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Turning_technical_details_off_leaves_the_Source_tab_for_Appearance() => OnWindow(TestForks.A, (window, _) =>
    {
        window.ShowTechnicalDetails = true;
        window.ShowTab(Source);
        Assert.Equal(Source, window.ShownTab);

        Technical(window).IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(window.ShowTechnicalDetails);
        Assert.Equal(Appearance, window.ShownTab);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_menu_item_turns_the_details_on_and_off_live() => OnWindow(TestForks.A, (window, _) =>
    {
        Technical(window).IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.ShowTechnicalDetails);
        Assert.Contains("Fork label", Labels(window));
        Assert.Contains(Source, window.TabsShown);

        // The menu is rebuilt with the strip, and still shows the choice.
        Assert.True(Technical(window).IsChecked);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Messages_tab_keeps_its_alert_colour_when_the_strip_is_rebuilt() => OnWindow(TestForks.A, (window, editor) =>
    {
        // An age the game would not take, which the rules change and say so.
        Apply(window, s => s.Edit(f => f.Age = 5000));
        Assert.NotEmpty(editor.LastFixes);

        window.ShowTechnicalDetails = true;
        window.ShowTechnicalDetails = false;

        var messages = Find<Paperdoll.App.Controls.TabStripPanel>(window, "TabStrip").Children.OfType<RadioButton>().Single(b => b.Tag is Messages);
        Assert.Contains("alert", messages.Classes);
        Assert.Equal($"Messages ({editor.LastFixes.Count})", messages.Content);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task The_Forks_window_hides_Model_and_Repository_without_technical_details()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await HeadlessApp.Session.Dispatch(() =>
        {
            List<string> Shown(bool technical)
            {
                var window = new ForksWindow(editor, showTechnical: technical) { Width = 720, Height = 420 };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var headers = window.FindControl<DataGrid>("ForkGrid")!.Columns.Where(c => c.IsVisible).Select(c => c.Header as string ?? "Last played").ToList();
                window.Close();
                return headers;
            }

            Assert.Equal(["Fork", "Editable", "Source", "Version", "Last played"], Shown(false));
            Assert.Equal(["Fork", "Model", "Editable", "Source", "Version", "Last played", "Repository"], Shown(true));
            return true;
        }, ct);
    }
}

/// <summary>The Technical details choice, kept in the settings file of a folder of its own.</summary>
[Collection(nameof(OwnFolder))]
public class TechnicalDetailsSettingsTests
{
    [Fact]
    public async Task The_choice_is_kept_for_the_next_start()
    {
        var data = Path.Combine(TestData.Directory, "technical-" + Guid.NewGuid().ToString("N"));
        var before = Environment.GetEnvironmentVariable("PAPERDOLL_DATA");
        Environment.SetEnvironmentVariable("PAPERDOLL_DATA", data);
        static void LoadSettings(MainWindow window) =>
            typeof(MainWindow).GetMethod("LoadSettings", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, []);
        try
        {
            await OnWindow(TestForks.A, (window, _) =>
            {
                LoadSettings(window);
                window.ShowTechnicalDetails = true;
                return Task.CompletedTask;
            });
            var saved = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path.Combine(data, "settings.json")))!;
            Assert.True(saved.ShowTechnicalDetails);

            await OnWindow(TestForks.A, (window, _) =>
            {
                LoadSettings(window);
                Assert.True(window.ShowTechnicalDetails);
                Assert.True(TechnicalDetailsTests.Technical(window).IsChecked);
                Assert.Contains(Source, window.TabsShown);
                Assert.Contains("Fork label", TechnicalDetailsTests.Labels(window));
                Assert.Contains("Id", TechnicalDetailsTests.Columns(window, "MarkingGrid"));
                window.ShowTechnicalDetails = false;
                return Task.CompletedTask;
            });
            Assert.False(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path.Combine(data, "settings.json")))!.ShowTechnicalDetails);

            // Settings written before this one existed load with the details off.
            File.WriteAllText(Path.Combine(data, "settings.json"), """{"Autosave":true}""");
            await OnWindow(TestForks.A, (window, _) =>
            {
                LoadSettings(window);
                Assert.False(window.ShowTechnicalDetails);
                return Task.CompletedTask;
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("PAPERDOLL_DATA", before);
        }
    }
}
