using Paperdoll.Core.Profiles;

namespace Paperdoll.Core.Editing;

/// <summary>
/// Undo and redo. Every change to the character passes through <see cref="Edit"/> or
/// <see cref="EditLook"/>, which keep the character as it was, so any tab's edits can be undone
/// without the tab knowing. Opening a file, a new character and a fork switch start a new history.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>How many steps are kept; the oldest go first.</summary>
    public const int UndoLimit = 50;

    // The character as it was: its text, the text from before a fork switch if still kept, and
    // what the rules had changed. The label names the edit this state is the one before (or, in the
    // redo list, the one after), for edits big enough to be worth naming.
    private sealed record Snapshot(string Yaml, string? BeforeSwitch, IReadOnlyList<RuleFix> Fixes, string? Label = null);

    private readonly List<Snapshot> _undo = [];
    private readonly List<Snapshot> _redo = [];

    // A run of live edits (a slider being dragged) is under way and has its one step.
    private bool _liveOpen;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>What the next Undo takes back, when that edit has a name (such as "Random"); otherwise null.</summary>
    public string? UndoLabel => _undo.Count > 0 ? _undo[^1].Label : null;

    /// <summary>What the next Redo does again, when that edit has a name; otherwise null.</summary>
    public string? RedoLabel => _redo.Count > 0 ? _redo[^1].Label : null;

    /// <summary>
    /// Set while the edits made are one tick of a drag: the first starts a step and the rest
    /// join it, until <see cref="EndLiveEdit"/> or an edit that is not live.
    /// </summary>
    public bool LiveEdit { get; set; }

    /// <summary>Ends a run of live edits, so the next edit is a step of its own.</summary>
    public void EndLiveEdit()
    {
        if (!_liveOpen)
            return;
        _liveOpen = false;
        // Dragged back to where it began: nothing to undo.
        if (_undo.Count > 0 && File != null && _undo[^1].Yaml == File.ToYaml())
            _undo.RemoveAt(_undo.Count - 1);
    }

    /// <summary>Forgets every step, for a different character or fork.</summary>
    private void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _liveOpen = false;
    }

    private Snapshot Snap(string? label = null) => new(RequireFile().ToYaml(), _beforeSwitch, LastFixes, label);

    // The state to go back to when the edit about to run is undone; null when the edit joins a
    // live run that has its step already.
    private Snapshot? BeginEdit(string? label = null)
    {
        if (_liveOpen && LiveEdit)
            return null;
        EndLiveEdit();
        return Snap(label);
    }

    private void EndEdit(Snapshot? before)
    {
        if (before == null)
            return;
        // An edit that left the character as it was is not a step.
        if (RequireFile().ToYaml() == before.Yaml)
            return;
        _undo.Add(before);
        if (_undo.Count > UndoLimit)
            _undo.RemoveAt(0);
        _redo.Clear();
        _liveOpen = LiveEdit;
    }

    /// <summary>Takes back the last change. False when there is none.</summary>
    public bool Undo() => Step(_undo, _redo);

    /// <summary>Does again what was undone. False when there is none.</summary>
    public bool Redo() => Step(_redo, _undo);

    private bool Step(List<Snapshot> from, List<Snapshot> to)
    {
        EndLiveEdit();
        if (from.Count == 0 || File == null)
            return false;
        var target = from[^1];
        var file = CharacterFile.Parse(target.Yaml);
        // Checked first, so a character the rules would not take leaves everything as it was.
        var (_, look) = Checked(file);
        to.Add(Snap(target.Label));
        from.RemoveAt(from.Count - 1);
        if (to.Count > UndoLimit)
            to.RemoveAt(0);
        (File, LastFixes, Look, _beforeSwitch) = (file, target.Fixes, look, target.BeforeSwitch);
        return true;
    }
}
