using Avalonia.Controls;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

/// <summary>The Traits tab's page and table, on made-up fork "c".</summary>
public class TraitsTabTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    [Fact]
    public Task A_category_page_has_the_pane_to_itself_and_the_overview_keeps_the_table() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        var rows = Find<Grid>(window, "PageArea").RowDefinitions;
        var table = Find<DockPanel>(window, "TraitsPanel");

        window.ShowPart("Traits");
        Assert.Equal(Traits, window.ShownTab);
        Assert.True(table.IsVisible);
        Assert.True(rows[2].Height.IsStar);

        window.ShowPart("Traits/Speech");
        Assert.False(table.IsVisible);
        Assert.False(Find<Border>(window, "TablePane").IsVisible);
        Assert.True(rows[0].Height.IsStar);
        Assert.Equal(0, rows[2].Height.Value);
        // The page lists the category's traits to pick from.
        Assert.Contains(TabTests.InPage<CheckBox>(window), c => c.Content is string text && text.Contains("stutter", StringComparison.OrdinalIgnoreCase));

        window.ShowPart("Traits");
        Assert.True(table.IsVisible);
        Assert.True(Find<Border>(window, "TablePane").IsVisible);
        return Task.CompletedTask;
    });
}
