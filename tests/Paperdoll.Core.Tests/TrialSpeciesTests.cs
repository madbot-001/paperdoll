using Paperdoll.Core.Editing;
using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Tests;

/// <summary>Trying a species on in the preview, over the made-up forks in <see cref="TestForks"/>.</summary>
public class TrialSpeciesTests
{
    private static async Task<EditorSession> Open()
    {
        var session = TestForks.Session();
        await session.LoadForkAsync(TestForks.A, update: false, ct: TestContext.Current.CancellationToken);
        session.Edit(f => f.Name = "Kept Person");
        session.AddMarking("Torso", "Chest", "Scar");
        return session;
    }

    private static byte[] Picture(EditorSession session)
    {
        using var image = session.Render();
        return image.Bytes.ToArray();
    }

    [Fact]
    public async Task Trying_a_species_changes_the_picture_and_nothing_else()
    {
        await using var session = await Open();
        var file = session.Export();
        var undo = session.CanUndo;

        session.TrySpecies("Lizard");

        Assert.Equal("Lizard", session.TrialSpecies);
        Assert.Equal("Human", session.Look!.Species);
        Assert.Equal(file, session.Export());
        Assert.Equal(undo, session.CanUndo);
        Assert.False(session.CanRedo);

        session.TrySpecies(null);
        Assert.Null(session.TrialSpecies);
        Assert.Equal(file, session.Export());
    }

    [Fact]
    public async Task The_look_tried_is_the_one_changing_to_the_species_would_give()
    {
        await using var session = await Open();
        session.TrySpecies("Lizard");
        var tried = session.TrialLook!;
        var scale = session.SpriteScale();

        session.ChangeSpecies("Lizard");

        Assert.Null(session.TrialLook);
        Assert.Equal((tried.Species, tried.Sex, tried.SkinColor, tried.EyeColor), (session.Look!.Species, session.Look.Sex, session.Look.SkinColor, session.Look.EyeColor));
        Assert.Equal(
            tried.Markings.SelectMany(o => o.Value.SelectMany(l => l.Value.Select(m => $"{o.Key}/{l.Key}/{m.Id}"))).Order(),
            session.Look.Markings.SelectMany(o => o.Value.SelectMany(l => l.Value.Select(m => $"{o.Key}/{l.Key}/{m.Id}"))).Order());
        Assert.Equal(scale, session.SpriteScale());
    }

    [Fact]
    public async Task Trying_the_characters_own_species_shows_the_character_and_any_edit_ends_the_trial()
    {
        await using var session = await Open();

        session.TrySpecies("Human");
        Assert.Null(session.TrialSpecies);

        session.TrySpecies("Lizard");
        session.Edit(f => f.Name = "Another Person");
        Assert.Null(session.TrialSpecies);

        session.TrySpecies("Lizard");
        session.Undo();
        Assert.Null(session.TrialSpecies);

        session.TrySpecies("No such species");
        Assert.Null(session.TrialSpecies);
    }
}
