using Paperdoll.Core.Editing;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Tests;

/// <summary>Comparing two versions of a character, and fitting one to another fork to compare, over the made-up forks in <see cref="TestForks"/>.</summary>
public class CharacterDiffTests
{
    private static async Task<EditorSession> Open(Paperdoll.Core.Forks.ForkInfo fork)
    {
        // Forks B and D are downloaded already; nothing in a comparison downloads.
        var store = TestForks.Store();
        await store.SyncAsync(TestForks.B, TestContext.Current.CancellationToken);
        await store.SyncAsync(TestForks.D, TestContext.Current.CancellationToken);
        var session = new EditorSession(store);
        await session.LoadForkAsync(fork, update: false, ct: TestContext.Current.CancellationToken);
        session.NewCharacter("Human");
        session.Edit(f => f.Name = "Kept Person");
        return session;
    }

    // The open character against a copy of itself changed by the edit.
    private static IReadOnlyList<CharacterDiffRow> AfterEdit(EditorSession session, Action<EditorSession> edit)
    {
        var (before, beforeLook) = session.ReadAsWritten(session.Export());
        edit(session);
        var (after, afterLook) = session.ReadAsWritten(session.Export());
        return CharacterDiff.Compare(before, beforeLook, after, afterLook);
    }

    [Fact]
    public async Task The_same_character_has_no_differences()
    {
        await using var session = await Open(TestForks.A);
        session.AddMarking("Torso", "Chest", "Scar");
        var (file, look) = session.ReadAsWritten(session.Export());
        var (copy, copyLook) = session.ReadAsWritten(session.Export());

        var rows = CharacterDiff.Compare(file, look, copy, copyLook);

        Assert.Empty(rows);
        Assert.Equal("No differences", CharacterDiff.Summary(rows));
    }

    [Fact]
    public async Task Identity_and_colours_are_listed_field_by_field()
    {
        await using var session = await Open(TestForks.A);
        var rows = AfterEdit(session, s =>
        {
            s.Edit(f => (f.Name, f.Age) = ("New Name", 44));
            s.ChangeSpecies("Lizard");
            s.SetEyes(Rgba.Parse("#336699"));
        });

        Assert.Contains(new CharacterDiffRow("Identity", "Name", "Kept Person", "New Name", CharacterDiffKind.Changed), rows);
        Assert.Contains(rows, r => r is { Area: "Identity", Field: "Age", After: "44", Kind: CharacterDiffKind.Changed });
        Assert.Contains(new CharacterDiffRow("Identity", "Species", "Human", "Lizard", CharacterDiffKind.Changed), rows);
        Assert.Contains(rows, r => r is { Area: "Colours", Field: "Eyes", After: "#336699", Kind: CharacterDiffKind.Changed });
        Assert.DoesNotContain(rows, r => r.Kind == CharacterDiffKind.RuleFix);
        // Identity first, then colours: a fixed order.
        Assert.True(rows.ToList().FindIndex(r => r.Area == "Identity") < rows.ToList().FindIndex(r => r.Area == "Colours"));
    }

    [Fact]
    public async Task Markings_added_recoloured_reordered_and_removed_are_each_listed()
    {
        await using var session = await Open(TestForks.A);
        var added = AfterEdit(session, s => s.AddMarking("Torso", "Chest", "Scar"));
        var row = Assert.Single(added);
        Assert.Equal(("Markings", "Torso / Chest", "", CharacterDiffKind.Added), (row.Area, row.Field, row.Before, row.Kind));
        Assert.StartsWith("Scar (#", row.After);

        var recoloured = AfterEdit(session, s => s.SetMarkingColor("Torso", "Chest", 0, 0, Rgba.Parse("#AA2222")));
        row = Assert.Single(recoloured);
        Assert.Equal((CharacterDiffKind.Changed, "Recoloured", "Scar (#AA2222)"), (row.Kind, row.Note, row.After));

        // Two markings of the same kind swapped: the order changes, the set does not.
        session.AddMarking("Torso", "Chest", "Scar");
        session.SetMarkingColor("Torso", "Chest", 1, 0, Rgba.Parse("#22AA22"));
        var moved = AfterEdit(session, s => s.MoveMarking("Torso", "Chest", 0, 1));
        var move = Assert.Single(moved);
        Assert.Equal(("Reordered", "Scar (#AA2222), Scar (#22AA22)", "Scar (#22AA22), Scar (#AA2222)"), (move.Note, move.Before, move.After));

        var removed = AfterEdit(session, s => s.RemoveMarking("Torso", "Chest", 0));
        row = Assert.Single(removed, r => r.Kind == CharacterDiffKind.Removed);
        Assert.Equal(("Torso / Chest", ""), (row.Field, row.After));
    }

    [Fact]
    public async Task Jobs_antags_traits_and_loadouts_are_listed()
    {
        await using var session = await Open(TestForks.C);
        var rows = AfterEdit(session, s =>
        {
            s.SetJobPriority("Passenger", "High");
            s.ToggleAntag("Thief");
            s.ToggleTrait("Stutter");
        });

        Assert.Contains(new CharacterDiffRow("Jobs", "Passenger", "Never", "High", CharacterDiffKind.Added), rows);
        Assert.Contains(new CharacterDiffRow("Antags", "Thief", "", "Yes", CharacterDiffKind.Added), rows);
        Assert.Contains(new CharacterDiffRow("Traits", "Stutter", "", "Yes", CharacterDiffKind.Added), rows);

        var lowered = AfterEdit(session, s => s.SetJobPriority("Passenger", "Low"));
        Assert.Contains(new CharacterDiffRow("Jobs", "Passenger", "High", "Low", CharacterDiffKind.Changed), lowered);
    }

    [Fact]
    public void Loadouts_allergies_records_and_cybernetics_are_compared_as_written()
    {
        var before = CharacterFile.Parse(Text("""
              _loadouts:
                JobPassenger:
                  selectedLoadouts:
                    Gloves:
                    - prototype: GlovesBlack
            """));
        var after = CharacterFile.Parse(Text("""
              _loadouts:
                JobPassenger:
                  selectedLoadouts:
                    Gloves:
                    - prototype: GlovesWhite
                    Hat:
                    - prototype: HatCap
              cosmaticDriftAllergies:
                Water: 5
              cosmaticDriftCharacterRecords:
                height: 180
                employmentEntries:
                - title: Clerk
                  involved: Nobody
                  description: Filed papers
              cybernetics:
              - ArmCyber
            """));

        var rows = CharacterDiff.Compare(before, null, after, null);

        Assert.Contains(new CharacterDiffRow("Loadouts", "JobPassenger / Gloves", "GlovesBlack", "GlovesWhite", CharacterDiffKind.Changed), rows);
        Assert.Contains(new CharacterDiffRow("Loadouts", "JobPassenger / Hat", "", "HatCap", CharacterDiffKind.Added), rows);
        Assert.Contains(new CharacterDiffRow("Allergies", "Water", "", "Severe", CharacterDiffKind.Added), rows);
        Assert.Contains(new CharacterDiffRow("Records", "height", "", "180", CharacterDiffKind.Added), rows);
        Assert.Contains(new CharacterDiffRow("Records", "employmentEntries", "", "Clerk (Nobody): Filed papers", CharacterDiffKind.Added), rows);
        Assert.Contains(new CharacterDiffRow("Cybernetics", "ArmCyber", "", "Yes", CharacterDiffKind.Added), rows);
        // Reading records does not fill in the game's defaults.
        Assert.DoesNotContain(CharacterRecords.Key, before.ToYaml());
    }

    [Fact]
    public void A_long_description_is_cut_with_its_lengths_in_the_note()
    {
        var longText = string.Concat(Enumerable.Repeat("All work and no play. ", 30));
        var before = CharacterFile.Parse(Text("  flavorText: Short\n"));
        var after = CharacterFile.Parse(Text($"  flavorText: \"{longText}\"\n  personalNotes: Likes tea\n"));

        var rows = CharacterDiff.Compare(before, null, after, null);

        var row = Assert.Single(rows, r => r.Area == "Description");
        Assert.Equal("Short", row.Before);
        Assert.Equal(CharacterDiff.ShownText, row.After.Length);
        Assert.EndsWith("…", row.After);
        Assert.Equal($"5 → {longText.Length:N0} characters", row.Note);
        Assert.Contains(new CharacterDiffRow("OOC Info", "Personal notes", "", "Likes tea", CharacterDiffKind.Added), rows);
    }

    [Fact]
    public void Old_model_files_compare_hair_by_its_colour()
    {
        var before = CharacterFile.Parse(Text("  appearance:\n    hair: HairShort\n    hairColor: '#112233'\n    skinColor: '#FFCC99'\n    markings: []\n"));
        var after = CharacterFile.Parse(Text("  appearance:\n    hair: HairShort\n    hairColor: '#445566'\n    skinColor: '#FFCC99'\n    markings: []\n"));
        Assert.True(before.IsOldModel);

        var rows = CharacterDiff.Compare(before, null, after, null);

        Assert.Equal([new CharacterDiffRow("Colours", "Hair", "#112233", "#445566", CharacterDiffKind.Changed)], rows);
    }

    [Fact]
    public async Task Old_model_looks_list_hair_colour_once_not_as_a_recoloured_marking()
    {
        await using var session = await Open(TestForks.D);
        var yaml = session.Export();
        var (before, beforeLook) = session.ReadAsWritten(yaml.Replace("hair: HairBald", "hair: HairShort", StringComparison.Ordinal));
        var changed = yaml.Replace("hair: HairBald", "hair: HairShort", StringComparison.Ordinal);
        var (after, afterLook) = session.ReadAsWritten(System.Text.RegularExpressions.Regex.Replace(changed, "hairColor: .*", "hairColor: '#445566'"));

        var rows = CharacterDiff.Compare(before, beforeLook, after, afterLook);

        var row = Assert.Single(rows);
        Assert.Equal(("Colours", "Hair", "#445566"), (row.Area, row.Field, row.After));
    }

    [Fact]
    public async Task Fitting_to_another_fork_lists_its_rule_fixes_and_leaves_the_session_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = await Open(TestForks.A);
        session.ChangeSpecies("Lizard");
        session.AddMarking("Torso", "Chest", "Scar");
        var text = session.Export();
        var undo = session.CanUndo;

        var preview = await session.PreviewOnForkAsync(TestForks.B, text, ct: ct);
        var rows = CharacterDiff.Compare(session.File!, session.Look, preview.File, preview.Look, preview.Fixes);

        Assert.Equal("b", preview.Fork.Id);
        Assert.Contains(new CharacterDiffRow("Identity", "Species", "Lizard", "Human", CharacterDiffKind.Changed), rows);
        Assert.Contains(rows, r => r is { Area: "Markings", Kind: CharacterDiffKind.Removed } && r.Before.StartsWith("Scar", StringComparison.Ordinal));
        var fix = Assert.Single(rows, r => r.Kind == CharacterDiffKind.RuleFix && r.Field == "species");
        Assert.Contains("Lizard", fix.Note);
        Assert.Matches(@"^\d+ changes?, \d+ rule fix(es)?$", CharacterDiff.Summary(rows));
        // The session is as it was.
        Assert.Equal("a", session.Fork!.Id);
        Assert.Equal(text, session.Export());
        Assert.Equal(undo, session.CanUndo);
        Assert.False(session.ChangedBySwitch);
        using var picture = EditorSession.RenderForCompare(preview);
        Assert.True(picture.Width > 0);
    }

    [Fact]
    public async Task A_new_model_character_previewed_on_an_old_model_fork_is_compared()
    {
        await using var session = await Open(TestForks.A);
        var preview = await session.PreviewOnForkAsync(TestForks.D, session.Export(), ct: TestContext.Current.CancellationToken);

        var rows = CharacterDiff.Compare(session.File!, session.Look, preview.File, preview.Look, preview.Fixes);

        Assert.Equal("Human", preview.Look.Species);
        Assert.DoesNotContain(rows, r => r is { Area: "Identity", Field: "Name" });
        Assert.Equal("a", session.Fork!.Id);
    }

    [Fact]
    public async Task Forks_not_downloaded_or_already_loaded_are_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = await Open(TestForks.A);
        var missing = TestForks.A with { Id = "nowhere", Name = "Nowhere" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.PreviewOnForkAsync(missing, session.Export(), ct: ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.PreviewOnForkAsync(TestForks.A, session.Export(), ct: ct));
    }

    private static string Text(string profile) => $"forkId: a\nversion: 2\nprofile:\n  name: Same\n  species: Human\n{profile}";
}
