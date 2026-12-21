using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Paperdoll.App;

/// <summary>Undo and redo of the character's changes, which the session keeps.</summary>
public partial class MainWindow
{
    private void SetUpUndo()
    {
        // Ctrl+Z and Ctrl+Y are the menu items' keys; Ctrl+Shift+Z is the other way to redo.
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.Z, KeyModifiers.Control | KeyModifiers.Shift),
            Command = new Step(() => StepHistory(redo: true)),
        });
    }

    private sealed class Step(Action run) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => run();
    }

    private void OnUndo(object? sender, RoutedEventArgs e) => StepHistory(redo: false);

    private void OnRedo(object? sender, RoutedEventArgs e) => StepHistory(redo: true);

    /// <summary>Whether Undo and Redo have anything to do, as the menu and toolbar show.</summary>
    private void UpdateUndoState()
    {
        var (undo, redo) = (_session?.CanUndo == true, _session?.CanRedo == true);
        UndoItem.IsEnabled = UndoButton.IsEnabled = undo;
        RedoItem.IsEnabled = redo;
        ReplaceColorItem.IsEnabled = _session?.Look != null;
    }

    private void StepHistory(bool redo)
    {
        if (_loading || _session?.File == null)
            return;
        CommitTyping();
        var label = redo ? _session.RedoLabel : _session.UndoLabel;
        if (!(redo ? _session.Redo() : _session.Undo()))
        {
            UpdateUndoState();
            return;
        }
        // The undo drops the trial species; leaving the picker keeps the preview from putting it back.
        _picking = false;
        MarkChanged();
        RefreshAll();
        // Big edits are named; the rest keep the plain line.
        SetStatus(label != null ? $"{(redo ? "Redid" : "Undid")} {label}." : redo ? "Did the change again." : "Took back the last change.");
    }
}
