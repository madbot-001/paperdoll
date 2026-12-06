using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Tests;

/// <summary>Undo and redo, over the made-up forks in <see cref="TestForks"/>.</summary>
public class UndoTests
{
    private static async Task<EditorSession> Open(ForkInfo? fork = null)
    {
        var session = TestForks.Session();
        await session.LoadForkAsync(fork ?? TestForks.A, update: false, ct: TestContext.Current.CancellationToken);
        return session;
    }

    [Fact]
    public async Task A_new_session_has_nothing_to_undo_or_redo()
    {
        await using var session = await Open();

        Assert.False(session.CanUndo);
        Assert.False(session.CanRedo);
        Assert.False(session.Undo());
        Assert.False(session.Redo());
    }

    [Fact]
    public async Task Big_edits_have_a_name_that_follows_them_through_undo_and_redo()
    {
        await using var session = await Open();
        Assert.Null(session.UndoLabel);

        session.Edit(f => f.Name = "First Person");
        Assert.Null(session.UndoLabel);
        session.Randomize(Characters.RandomParts.All, new Random(1));
        Assert.Equal("Random", session.UndoLabel);
        session.ChangeSpecies("Lizard");
        Assert.Equal("species change", session.UndoLabel);

        Assert.True(session.Undo());
        Assert.Equal("species change", session.RedoLabel);
        Assert.Equal("Random", session.UndoLabel);
        Assert.True(session.Undo());
        Assert.Equal("Random", session.RedoLabel);
        Assert.Null(session.UndoLabel);
        Assert.True(session.Redo());
        Assert.Equal("Random", session.UndoLabel);
        Assert.Equal("species change", session.RedoLabel);
    }

    [Fact]
    public async Task Every_kind_of_edit_can_be_undone_and_redone()
    {
        await using var session = await Open();
        var start = session.File!.ToYaml();

        session.Edit(f => f.Name = "First Person");
        var named = session.File!.ToYaml();
        session.ChangeSpecies("Lizard");
        var lizard = session.File!.ToYaml();
        session.AddMarking("Torso", "Chest", "Scar");
        var scarred = session.File!.ToYaml();

        Assert.True(session.Undo());
        Assert.Equal(lizard, session.File!.ToYaml());
        Assert.Empty(session.Look!.Markings.GetValueOrDefault("Torso")?.GetValueOrDefault("Chest") ?? []);
        Assert.True(session.Undo());
        Assert.Equal(named, session.File!.ToYaml());
        Assert.Equal("Human", session.Look!.Species);
        Assert.True(session.Undo());
        Assert.Equal(start, session.File!.ToYaml());
        Assert.False(session.CanUndo);

        Assert.True(session.Redo());
        Assert.Equal("First Person", session.File!.Name);
        Assert.True(session.Redo());
        Assert.True(session.Redo());
        Assert.Equal(scarred, session.File!.ToYaml());
        Assert.Equal("Scar", Assert.Single(session.Look!.Markings["Torso"]["Chest"]).Id);
        Assert.False(session.CanRedo);
    }

    [Fact]
    public async Task A_new_edit_after_an_undo_drops_what_could_be_redone()
    {
        await using var session = await Open();
        session.Edit(f => f.Name = "First Person");
        session.Undo();
        Assert.True(session.CanRedo);

        session.Edit(f => f.Name = "Second Person");

        Assert.False(session.CanRedo);
        Assert.True(session.Undo());
        Assert.False(session.CanUndo);
        Assert.NotEqual("Second Person", session.File!.Name);
    }

    [Fact]
    public async Task An_edit_that_changes_nothing_is_not_a_step()
    {
        await using var session = await Open();
        var name = session.File!.Name;

        session.Edit(f => f.Name = name);

        Assert.False(session.CanUndo);
    }

    [Fact]
    public async Task Only_the_last_fifty_steps_are_kept()
    {
        await using var session = await Open();
        for (var i = 0; i < EditorSession.UndoLimit + 10; i++)
        {
            var name = $"Person {(char)('a' + i / 26)}{(char)('a' + i % 26)}";
            session.Edit(f => f.Name = name);
        }

        var undone = 0;
        while (session.Undo())
            undone++;

        Assert.Equal(EditorSession.UndoLimit, undone);
    }

    [Fact]
    public async Task A_drag_of_live_edits_is_one_step_and_a_commit_after_it_another()
    {
        await using var session = await Open();
        var start = session.File!.ToYaml();

        session.LiveEdit = true;
        for (var age = 21; age <= 25; age++)
            session.Edit(f => f.Age = age);
        session.LiveEdit = false;
        session.EndLiveEdit();
        session.Edit(f => f.Name = "After Drag");

        Assert.True(session.Undo());
        Assert.Equal(25, session.File!.Age);
        Assert.NotEqual("After Drag", session.File.Name);
        Assert.True(session.Undo());
        Assert.Equal(start, session.File!.ToYaml());
        Assert.False(session.CanUndo);
    }

    [Fact]
    public async Task A_drag_back_to_where_it_began_leaves_no_step()
    {
        await using var session = await Open();
        var age = session.File!.Age;

        session.LiveEdit = true;
        session.Edit(f => f.Age = age + 3);
        session.Edit(f => f.Age = age);
        session.LiveEdit = false;
        session.EndLiveEdit();

        Assert.False(session.CanUndo);
    }

    [Fact]
    public async Task An_edit_that_is_not_live_ends_a_drag_that_was_never_ended()
    {
        await using var session = await Open();
        session.LiveEdit = true;
        session.Edit(f => f.Age = 22);
        session.Edit(f => f.Age = 23);
        session.LiveEdit = false;

        session.Edit(f => f.Name = "Separate Step");

        Assert.True(session.Undo());
        Assert.Equal(23, session.File!.Age);
        Assert.True(session.Undo());
        Assert.False(session.CanUndo);
    }

    [Fact]
    public async Task Random_can_be_undone_again_and_again()
    {
        await using var session = await Open();
        var start = session.File!.ToYaml();

        session.Randomize(Characters.RandomParts.All, new Random(1));
        var first = session.File!.ToYaml();
        session.Randomize(Characters.RandomParts.All, new Random(2));

        Assert.True(session.Undo());
        Assert.Equal(first, session.File!.ToYaml());
        Assert.True(session.Undo());
        Assert.Equal(start, session.File!.ToYaml());
    }

    [Fact]
    public async Task Opening_a_file_a_new_character_and_a_fork_switch_start_a_new_history()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = await Open();

        session.Edit(f => f.Name = "First Person");
        session.Open(session.File!.ToYaml());
        Assert.False(session.CanUndo);

        session.Edit(f => f.Name = "Second Person");
        session.NewCharacter("Human");
        Assert.False(session.CanUndo);
        Assert.False(session.CanRedo);

        session.Edit(f => f.Name = "Third Person");
        session.Undo();
        Assert.True(session.CanRedo);
        await session.LoadForkAsync(TestForks.B, update: false, ct: ct);
        Assert.False(session.CanUndo);
        Assert.False(session.CanRedo);
    }

    [Fact]
    public async Task Undoing_the_first_edit_after_a_fork_switch_brings_back_the_switch_and_its_restore()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = await Open();
        session.Edit(f => f.Name = "Kept Person");
        session.ChangeSpecies("Lizard");
        await session.LoadForkAsync(TestForks.B, update: false, ct: ct);
        Assert.True(session.ChangedBySwitch);

        // Editing keeps what the switch changed; undoing the edit goes back to the switch.
        session.Edit(f => f.Name = "Renamed Person");
        Assert.False(session.ChangedBySwitch);
        Assert.True(session.Undo());

        Assert.Equal("Kept Person", session.File!.Name);
        Assert.True(session.ChangedBySwitch);
        Assert.Contains("Lizard", session.WorkingCopy());
        await session.LoadForkAsync(TestForks.A, update: false, ct: ct);
        Assert.Equal("Lizard", session.Look!.Species);
    }
}
