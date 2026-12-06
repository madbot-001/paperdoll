using System.Reflection;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Paperdoll.Core.Tests;
using static Paperdoll.App.Tests.TabTests;

namespace Paperdoll.App.Tests;

/// <summary>The four small facings are drawn again only when the character changes, not with the big picture.</summary>
public class PreviewRedrawTests
{
    private static T Field<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

    // Each bitmap is replaced when its picture is drawn again, so a changed one means a redraw.
    private static Bitmap?[] Facings(MainWindow window) =>
        Field<Image[]>(window, "_facingImages").Select(i => i.Source as Bitmap).ToArray();

    private static Bitmap? Big(MainWindow window) => Find<Image>(window, "PreviewImage").Source as Bitmap;

    private static void Settle(MainWindow window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [Fact]
    public Task Zoom_size_floor_and_facing_redraw_the_big_picture_only() => OnWindow(TestForks.A, (window, editor) =>
    {
        Settle(window);
        var facings = Facings(window);
        Assert.All(facings, f => Assert.NotNull(f));
        var main = Big(window);

        // Zoom.
        Find<ComboBox>(window, "ZoomBox").SelectedItem = "4x";
        Settle(window);
        Assert.NotSame(main, Big(window));
        Assert.Equal(facings, Facings(window));
        main = Big(window);

        // The window's size.
        window.Width -= 120;
        window.Height -= 80;
        Settle(window);
        Assert.NotSame(main, Big(window));
        Assert.Equal(facings, Facings(window));
        main = Big(window);

        // The floor.
        var floor = Find<ComboBox>(window, "FloorBox");
        floor.SelectedIndex = floor.SelectedIndex == 1 ? 0 : 1;
        Settle(window);
        Assert.NotSame(main, Big(window));
        Assert.Equal(facings, Facings(window));
        main = Big(window);

        // A click on a facing.
        var cells = Field<Button[]>(window, "_facingCells");
        cells[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.NotSame(main, Big(window));
        Assert.Equal(facings, Facings(window));
        Assert.Contains("chosen", cells[2].Classes);
        Assert.DoesNotContain("chosen", cells[0].Classes);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_change_to_the_character_redraws_the_facings_too() => OnWindow(TestForks.A, (window, editor) =>
    {
        Settle(window);
        var facings = Facings(window);
        var main = Big(window);

        editor.ChangeSpecies("Lizard");
        typeof(MainWindow).GetMethod("RefreshAll", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [false, false]);
        Settle(window);

        Assert.NotSame(main, Big(window));
        Assert.All(Facings(window).Zip(facings), pair => Assert.NotSame(pair.Second, pair.First));
        return Task.CompletedTask;
    });
}
