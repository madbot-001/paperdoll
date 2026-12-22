using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Paperdoll.App;

/// <summary>Double-clicks on a table, which reach it from anywhere inside it.</summary>
internal static class TableRows
{
    /// <summary>The item of the row a double-click landed on; null for the header, a scroll bar or the space below the rows.</summary>
    public static object? Tapped(TappedEventArgs e) =>
        (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<DataGridRow>().FirstOrDefault()?.DataContext;
}
