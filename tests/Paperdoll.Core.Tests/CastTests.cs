using Paperdoll.Core.Editing;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.Core.Tests;

/// <summary>Characters read for a group picture, fitted to the loaded fork without opening them.</summary>
public class CastTests
{
    private static string Character(string name, string species, string extra = "") =>
        $"forkId: x\nversion: 2\nprofile:\n  name: {name}\n  species: {species}\n  age: 30\n  sex: Male\n  gender: Male\n{extra}";

    private static async Task<EditorSession> LizardInA()
    {
        var session = TestForks.Session();
        await session.LoadForkAsync(TestForks.A, update: false, ct: TestContext.Current.CancellationToken);
        session.Edit(f => f.Name = "Kept Person");
        session.ChangeSpecies("Lizard");
        session.AddMarking("Torso", "Chest", "Scar");
        return session;
    }

    [Fact]
    public async Task A_file_from_another_fork_is_fitted_without_touching_the_open_character()
    {
        await using var session = await LizardInA();
        var before = session.Export();
        var text = Character("Moth Visitor", "Moth");

        var member = session.CastFromText(text, "visitor.yml");

        Assert.Equal("Human", member.Look.Species);
        Assert.Equal("Moth Visitor", member.Name);
        var fix = Assert.Single(member.Fixes);
        Assert.Equal("species", fix.Field);
        Assert.Contains("Moth", fix.Message);
        Assert.Equal(before, session.Export());
        Assert.Equal("Lizard", session.Look!.Species);
        // The text it came from is left as it was.
        Assert.Contains("species: Moth", text);
    }

    [Fact]
    public async Task Only_fixes_that_change_the_picture_are_shown()
    {
        await using var session = await LizardInA();

        // Age and pronouns are fixed too, but they do not show in a picture.
        var member = session.CastFromText(Character("Old Lizard", "Lizard").Replace("age: 30", "age: 900").Replace("gender: Male", "gender: Robot"), "old.yml");

        Assert.Equal("Lizard", member.Look.Species);
        Assert.Empty(member.Fixes);
    }

    [Fact]
    public async Task A_blank_name_is_shown_as_the_file_name_and_then_as_unnamed()
    {
        await using var session = await LizardInA();

        Assert.Equal("cousin", session.CastFromText(Character("\"\"", "Lizard"), "cousin.yml").Name);
        Assert.Equal("Unnamed", session.CastFromText(Character("\"\"", "Lizard"), ".yml").Name);
    }

    [Fact]
    public async Task A_size_for_another_fork_is_noted()
    {
        await using var session = await LizardInA();

        var member = session.CastFromText(Character("Tall Lizard", "Lizard", "  cosmaticDriftCharacterHeight: 1.2\n"), "tall.yml");

        Assert.Contains(member.Fixes, f => f.Field == "height" && f.Message.Contains("another fork"));
    }

    [Fact]
    public async Task A_copy_of_the_open_character_keeps_its_look_when_the_character_changes()
    {
        await using var session = await LizardInA();
        var member = session.CastFromOpen();

        session.ChangeSpecies("Human");

        Assert.Equal("Lizard", member.Look.Species);
        Assert.Equal("Kept Person", member.Name);
        Assert.Equal("Scar", Assert.Single(member.Look.Markings["Torso"]["Chest"]).Id);
        Assert.Empty(member.Fixes);
    }

    [Fact]
    public async Task A_high_job_drawn_as_its_own_body_starts_on_a_humanoid_job_and_can_still_be_picked()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = TestForks.Session();
        await session.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);

        var member = session.CastFromText(Character("Doll Keeper", "Human", "  _jobPriorities:\n    Clerk: High\n"), "keeper.yml");

        Assert.NotEqual("Clerk", member.Job);
        Assert.NotNull(member.Job);
        Assert.Null(session.CastEntity(member));

        // Picked again, the job draws its own body, at its own size, whether clothes are on or off.
        var doll = member with { Job = "Clerk", Clothes = false };
        Assert.Equal("TestDoll", session.CastEntity(doll));
        Assert.Equal((1f, 1f), session.CastScale(doll));
        using var picture = session.RenderCast(doll);
        Assert.Equal(TestRooms.Red, picture.GetPixel(16, 16));
        Assert.Equal("Mobs/doll.rsi", Assert.Single(session.CastCredits(doll)).Rsi);

        // Back on a humanoid job, the character is drawn again.
        using var back = session.RenderCast(doll with { Job = member.Job });
        Assert.NotEqual(TestRooms.Red, back.GetPixel(16, 16));
    }

    [Fact]
    public async Task Credits_across_the_cast_name_each_sprite_folder_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = TestForks.Session();
        await session.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        var one = session.CastFromText(Character("One Doll", "Human"), "one.yml") with { Job = "Clerk" };
        var two = session.CastFromText(Character("Two Statue", "Human"), "two.yml") with { Job = "Sculptor" };

        var credits = session.CastCredits([one, two, one with { Facing = Direction.North }]);

        Assert.Equal(["Mobs/doll.rsi", "Mobs/statue.rsi"], credits.Select(c => c.Rsi));
        Assert.Equal("CC0-1.0", credits[0].License);
    }

    [Fact]
    public async Task A_file_that_is_not_a_character_is_refused()
    {
        await using var session = await LizardInA();

        Assert.Throws<FormatException>(() => session.CastFromText("just: text\n", "notes.yml"));
        Assert.Throws<FormatException>(() => session.CastFromText("profile: [ open", "broken.yml"));
    }
}
