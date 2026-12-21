using Avalonia.Interactivity;
using Paperdoll.Core.Editing;

namespace Paperdoll.App;

/// <summary>Edit &gt; Replace colour...: one colour of the character changed to another everywhere, as one undo step.</summary>
public partial class MainWindow
{
    private async void OnReplaceColor(object? sender, RoutedEventArgs e)
    {
        if (_loading || _session?.Look == null || _session.File == null)
            return;
        // What is being typed is part of the character before the colours are read.
        CommitTyping();
        // A species tried in the picker is only previewed; the colours are the character's own.
        if (_picking)
            EndSpeciesPicker();
        try
        {
            await MakeReplaceColorWindow().ShowDialog(this);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not open Replace colour: {ex.Message}");
        }
    }

    /// <summary>The Replace colour window for the open character; pressing Replace changes it through <see cref="Apply"/>.</summary>
    internal ReplaceColorWindow MakeReplaceColorWindow() => new(_session!, DescribeColor, (from, to, scope) =>
    {
        var count = _session!.CountColorUses(from, scope);
        Apply(s => s.ReplaceColor(from, to, scope));
        // A rule that adjusted the result has said so; otherwise say what was done.
        if (_session.UndoLabel == EditorSession.ReplaceColorLabel && _session.LastFixes.Count == 0)
            SetStatus($"Replaced {from.ToHex()[..7]} with {to.ToHex()[..7]} in {count} {(count == 1 ? "place" : "places")}.");
    }, PalettesControl);
}
