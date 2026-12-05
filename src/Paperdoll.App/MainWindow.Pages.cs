using Avalonia.Controls;

namespace Paperdoll.App;

public partial class MainWindow
{
    // A page that takes the height it needs (Jobs, the Outfit and Wardrobe pages) must not push its
    // table out of the pane, so it stops growing at this share and scrolls instead.
    private const double AutoPageShare = 0.6;

    private void OnPageAreaResized(object? sender, SizeChangedEventArgs e) => CapPageRow();

    private void CapPageRow()
    {
        var row = PageArea.RowDefinitions[0];
        row.MaxHeight = row.Height.IsAuto && PageArea.Bounds.Height > 0 ? PageArea.Bounds.Height * AutoPageShare : double.PositiveInfinity;
    }
}
