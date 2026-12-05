using Avalonia.Controls;

namespace Paperdoll.App;

/// <summary>Shows or hides the columns of a table that hold details for modders (ids, file paths).</summary>
internal static class TechnicalColumns
{
    // The width each column was made with, to give back when it is shown again.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGridColumn, object> Widths = [];

    /// <summary>
    /// Hides the columns with these headers unless <paramref name="show"/>. With some hidden the last
    /// column left fills the table, so no empty strip is left at its right.
    /// </summary>
    public static void Apply(DataGrid grid, bool show, params string[] headers)
    {
        foreach (var column in grid.Columns)
        {
            if (!Widths.TryGetValue(column, out var width))
                Widths.Add(column, width = column.Width);
            column.Width = (DataGridLength)width;
            column.IsVisible = show || column.Header is not string header || !headers.Contains(header);
        }
        if (!show && grid.Columns.LastOrDefault(c => c.IsVisible) is { } last)
            last.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
    }
}
