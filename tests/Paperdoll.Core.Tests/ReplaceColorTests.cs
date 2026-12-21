using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Tests;

/// <summary>Replace colour and the colours in use, on a new-model fork with hair and markings, and on the old model.</summary>
public class ReplaceColorTests
{
    // A human with a head (hair and facial hair, one each) and a torso (Chest, two), and a
    // species whose skin may not go below half brightness.
    private const string Yaml = """
        - type: species
          id: Human
          name: species-name-human
          roundStart: true
          dollPrototype: Doll
        - type: species
          id: Dim
          name: species-name-dim
          roundStart: true
          dollPrototype: Doll
          skinColoration: HalfBright
        - type: skinColoration
          id: HalfBright
          strategy: !type:ClampedHsvColoration
            value: [0.5, 1]
        - type: entity
          id: Doll
          components:
          - type: InitialBody
            organs:
              Head: OrganHead
              Torso: OrganTorso
        - type: entity
          id: OrganHead
          components:
          - type: Organ
            category: Head
          - type: VisualOrganMarkings
            markingData: { layers: [ Hair, FacialHair ], group: Body }
        - type: entity
          id: OrganTorso
          components:
          - type: Organ
            category: Torso
          - type: VisualOrganMarkings
            markingData: { layers: [ Chest ], group: Body }
        - type: markingsGroup
          id: Body
          limits:
            enum.HumanoidVisualLayers.Hair: { limit: 1 }
            enum.HumanoidVisualLayers.FacialHair: { limit: 1 }
            enum.HumanoidVisualLayers.Chest: { limit: 2 }
        - type: marking
          id: Fringe
          bodyPart: Hair
          sprites: [ { sprite: Mobs/h.rsi, state: fringe } ]
        - type: marking
          id: Stubble
          bodyPart: FacialHair
          sprites: [ { sprite: Mobs/h.rsi, state: stubble } ]
        - type: marking
          id: Scar
          bodyPart: Chest
          sprites: [ { sprite: Mobs/h.rsi, state: scar } ]
        - type: marking
          id: Stripes
          bodyPart: Chest
          sprites: [ { sprite: Mobs/h.rsi, state: stripes } ]
        """;

    private static readonly ForkInfo H = new("h", "Fork H", "o/h", "main", AppearanceModel.New, false, ["h"]);

    private const string Skin = "#C08050";
    private const string Eyes = "#336699";
    private const string Other = "#118833";

    private static async Task<EditorSession> OpenAsync(ForkInfo fork, Func<MemoryForkStore, MemoryForkStore>? extra = null)
    {
        var store = TestForks.Store().Add("h", "Resources/Prototypes/h.yml", Yaml);
        var session = new EditorSession(extra?.Invoke(store) ?? store);
        await session.LoadForkAsync(fork, update: false, ct: TestContext.Current.CancellationToken);
        return session;
    }

    // A human with eyes and the Fringe hair in Eyes, Stubble and one Scar in Skin, and a Stripes in Other.
    private static async Task<EditorSession> DressedAsync()
    {
        var session = await OpenAsync(H);
        session.NewCharacter("Human");
        session.SetSkin(Rgba.Parse(Skin));
        session.SetEyes(Rgba.Parse(Eyes));
        session.AddMarking("Head", "Hair", "Fringe");
        session.SetMarkingColor("Head", "Hair", 0, 0, Rgba.Parse(Eyes));
        session.AddMarking("Head", "FacialHair", "Stubble");
        session.SetMarkingColor("Head", "FacialHair", 0, 0, Rgba.Parse(Skin));
        session.AddMarking("Torso", "Chest", "Scar");
        session.SetMarkingColor("Torso", "Chest", 0, 0, Rgba.Parse(Eyes));
        session.AddMarking("Torso", "Chest", "Stripes");
        session.SetMarkingColor("Torso", "Chest", 1, 0, Rgba.Parse(Other));
        return session;
    }

    private static string Hex(Rgba color) => color.ToHex()[..7];

    [Fact]
    public async Task Colours_in_use_are_listed_once_each_most_used_first_with_what_uses_them()
    {
        await using var session = await DressedAsync();

        var colors = session.ColorsInUse();

        Assert.Equal([Eyes, Skin, Other], colors.Select(c => Hex(c.Color)));
        // Eyes: the eyes, the hair and one scar.
        Assert.Equal(3, colors[0].Uses);
        Assert.Equal(ReplaceColorScope.Eyes | ReplaceColorScope.Hair | ReplaceColorScope.Markings, colors[0].Scopes);
        // Skin: the skin and the facial hair.
        Assert.Equal(2, colors[1].Uses);
        Assert.Equal(ReplaceColorScope.Skin | ReplaceColorScope.Hair, colors[1].Scopes);
        Assert.Equal((1, ReplaceColorScope.Markings), (colors[2].Uses, colors[2].Scopes));
        Assert.All(colors, c => Assert.Equal(1f, c.Color.A));
    }

    [Fact]
    public async Task Without_a_character_nothing_is_in_use_and_nothing_counts()
    {
        await using var session = TestForks.Session();

        Assert.Empty(session.ColorsInUse());
        Assert.Equal(0, session.CountColorUses(Rgba.Parse(Eyes), ReplaceColorScope.All));
    }

    [Fact]
    public async Task Fully_transparent_colours_are_not_in_use_and_are_left_alone()
    {
        await using var session = await DressedAsync();
        session.SetMarkingColor("Torso", "Chest", 1, 0, Rgba.Parse("#11883300"));

        Assert.DoesNotContain(session.ColorsInUse(), c => Hex(c.Color) == Other);
        Assert.Equal(0, session.CountColorUses(Rgba.Parse(Other), ReplaceColorScope.All));
        var before = session.File!.ToYaml();

        Assert.Empty(session.ReplaceColor(Rgba.Parse(Other), Rgba.Parse("#FFFFFF"), ReplaceColorScope.All));

        Assert.Equal(before, session.File!.ToYaml());
    }

    [Fact]
    public async Task The_count_follows_the_scope()
    {
        await using var session = await DressedAsync();
        var eyes = Rgba.Parse(Eyes);

        Assert.Equal(3, session.CountColorUses(eyes, ReplaceColorScope.All));
        Assert.Equal(1, session.CountColorUses(eyes, ReplaceColorScope.Eyes));
        Assert.Equal(1, session.CountColorUses(eyes, ReplaceColorScope.Hair));
        Assert.Equal(1, session.CountColorUses(eyes, ReplaceColorScope.Markings));
        Assert.Equal(2, session.CountColorUses(eyes, ReplaceColorScope.Eyes | ReplaceColorScope.Hair));
        Assert.Equal(0, session.CountColorUses(eyes, ReplaceColorScope.Skin));
        Assert.Equal(0, session.CountColorUses(eyes, ReplaceColorScope.None));
        // Red, green and blue are what is compared, not the alpha.
        Assert.Equal(3, session.CountColorUses(eyes.WithAlpha(0.5f), ReplaceColorScope.All));
    }

    [Fact]
    public async Task Replacing_a_colour_changes_every_field_that_has_it_in_one_undo_step()
    {
        await using var session = await DressedAsync();
        var before = session.File!.ToYaml();
        var replacement = Rgba.Parse("#AA2222");

        session.ReplaceColor(Rgba.Parse(Eyes), replacement, ReplaceColorScope.All);

        var look = session.Look!;
        Assert.Equal("#AA2222", Hex(look.EyeColor));
        Assert.Equal("#AA2222", Hex(look.Markings["Head"]["Hair"][0].Colors[0]));
        Assert.Equal("#AA2222", Hex(look.Markings["Torso"]["Chest"][0].Colors[0]));
        // The others are as they were.
        Assert.Equal(Skin, Hex(look.SkinColor));
        Assert.Equal(Skin, Hex(look.Markings["Head"]["FacialHair"][0].Colors[0]));
        Assert.Equal(Other, Hex(look.Markings["Torso"]["Chest"][1].Colors[0]));
        Assert.Equal(0, session.CountColorUses(Rgba.Parse(Eyes), ReplaceColorScope.All));
        Assert.Equal("Replace colour", session.UndoLabel);

        // One Undo takes all of it back, and one Redo does it all again.
        var replaced = session.File!.ToYaml();
        Assert.True(session.Undo());
        Assert.Equal(before, session.File!.ToYaml());
        Assert.Equal("Replace colour", session.RedoLabel);
        Assert.Equal("Fringe", session.Look!.Markings["Head"]["Hair"][0].Id);
        Assert.Equal(Eyes, Hex(session.Look.EyeColor));
        Assert.Equal(Eyes, Hex(session.Look.Markings["Head"]["Hair"][0].Colors[0]));
        Assert.Equal(Eyes, Hex(session.Look.Markings["Torso"]["Chest"][0].Colors[0]));
        Assert.True(session.Redo());
        Assert.Equal(replaced, session.File!.ToYaml());
    }

    [Fact]
    public async Task Only_the_chosen_scope_changes()
    {
        await using var session = await DressedAsync();
        var eyes = Rgba.Parse(Eyes);
        var to = Rgba.Parse("#AA2222");

        session.ReplaceColor(eyes, to, ReplaceColorScope.Hair);
        Assert.Equal(Eyes, Hex(session.Look!.EyeColor));
        Assert.Equal("#AA2222", Hex(session.Look.Markings["Head"]["Hair"][0].Colors[0]));
        Assert.Equal(Eyes, Hex(session.Look.Markings["Torso"]["Chest"][0].Colors[0]));
        session.Undo();

        session.ReplaceColor(eyes, to, ReplaceColorScope.Markings);
        Assert.Equal(Eyes, Hex(session.Look!.EyeColor));
        Assert.Equal(Eyes, Hex(session.Look.Markings["Head"]["Hair"][0].Colors[0]));
        Assert.Equal("#AA2222", Hex(session.Look.Markings["Torso"]["Chest"][0].Colors[0]));
        session.Undo();

        session.ReplaceColor(eyes, to, ReplaceColorScope.Eyes);
        Assert.Equal("#AA2222", Hex(session.Look!.EyeColor));
        Assert.Equal(Eyes, Hex(session.Look.Markings["Head"]["Hair"][0].Colors[0]));
        Assert.Equal(Eyes, Hex(session.Look.Markings["Torso"]["Chest"][0].Colors[0]));
        session.Undo();

        // Skin and facial hair share a colour; skin alone leaves the facial hair.
        session.ReplaceColor(Rgba.Parse(Skin), to, ReplaceColorScope.Skin);
        Assert.Equal("#AA2222", Hex(session.Look!.SkinColor));
        Assert.Equal(Skin, Hex(session.Look.Markings["Head"]["FacialHair"][0].Colors[0]));
    }

    [Fact]
    public async Task A_replaced_colour_keeps_the_alpha_of_the_field()
    {
        await using var session = await DressedAsync();
        session.SetMarkingColor("Torso", "Chest", 1, 0, Rgba.Parse("#11883380"));

        session.ReplaceColor(Rgba.Parse(Other), Rgba.Parse("#AA2222"), ReplaceColorScope.Markings);

        Assert.Equal("#AA222280", session.Look!.Markings["Torso"]["Chest"][1].Colors[0].ToHex());
    }

    [Fact]
    public async Task Nothing_to_replace_makes_no_undo_step()
    {
        await using var session = await DressedAsync();
        var copy = session.File!.ToYaml();

        // No such colour, the same colour, and no scope.
        Assert.Empty(session.ReplaceColor(Rgba.Parse("#010203"), Rgba.Parse("#FFFFFF"), ReplaceColorScope.All));
        Assert.Empty(session.ReplaceColor(Rgba.Parse(Eyes), Rgba.Parse(Eyes), ReplaceColorScope.All));
        Assert.Empty(session.ReplaceColor(Rgba.Parse(Eyes), Rgba.Parse("#FFFFFF"), ReplaceColorScope.None));

        Assert.Equal(copy, session.File!.ToYaml());
        Assert.NotEqual("Replace colour", session.UndoLabel);
    }

    [Fact]
    public async Task The_rules_run_after_a_replacement_and_the_fixes_come_back()
    {
        await using var session = await OpenAsync(H);
        session.NewCharacter("Dim");
        session.SetSkin(Rgba.Parse("#FF8040"));
        Assert.Equal("#FF8040", Hex(session.Look!.SkinColor));

        // Too dark for the species: the rule moves it to the nearest colour allowed.
        var fixes = session.ReplaceColor(Rgba.Parse("#FF8040"), Rgba.Parse("#101010"), ReplaceColorScope.Skin);

        Assert.Contains(fixes, f => f.Field == "skinColor");
        Assert.NotEqual("#101010", Hex(session.Look!.SkinColor));
        Assert.True(session.Look.SkinColor.ToHsv().V >= 0.499f);
        Assert.Equal("Replace colour", session.UndoLabel);
        Assert.True(session.Undo());
        Assert.Equal("#FF8040", Hex(session.Look!.SkinColor));
    }

    [Fact]
    public async Task On_the_old_model_hair_and_facial_hair_colours_are_replaced_in_the_files_fields()
    {
        await using var session = TestForks.Session();
        await session.LoadForkAsync(TestForks.D, update: false, ct: TestContext.Current.CancellationToken);
        session.NewCharacter("Human");
        session.SetSkin(Rgba.Parse(Skin));
        session.SetEyes(Rgba.Parse(Eyes));
        session.AddMarking("Hair", "Hair", "HairShort");
        session.SetMarkingColor("Hair", "Hair", 0, 0, Rgba.Parse(Eyes));
        session.AddMarking("FacialHair", "FacialHair", "Beard");
        session.SetMarkingColor("FacialHair", "FacialHair", 0, 0, Rgba.Parse(Eyes));
        var before = session.File!.ToYaml();

        var colors = session.ColorsInUse();
        Assert.Equal((Eyes, 3, ReplaceColorScope.Eyes | ReplaceColorScope.Hair), (Hex(colors[0].Color), colors[0].Uses, colors[0].Scopes));
        Assert.Equal(2, session.CountColorUses(Rgba.Parse(Eyes), ReplaceColorScope.Hair));
        Assert.Equal(0, session.CountColorUses(Rgba.Parse(Eyes), ReplaceColorScope.Markings));

        session.ReplaceColor(Rgba.Parse(Eyes), Rgba.Parse("#AA2222"), ReplaceColorScope.Hair);

        Assert.Equal("#AA2222", Hex(session.File!.OldHairColor(facial: false)!.Value));
        Assert.Equal("#AA2222", Hex(session.File.OldHairColor(facial: true)!.Value));
        Assert.Equal(Eyes, Hex(session.Look!.EyeColor));

        session.ReplaceColor(Rgba.Parse(Eyes), Rgba.Parse("#2222AA"), ReplaceColorScope.All);
        Assert.Equal("#2222AA", Hex(session.Look!.EyeColor));
        Assert.Equal("#AA2222", Hex(session.File.OldHairColor(facial: false)!.Value));

        Assert.True(session.Undo());
        Assert.True(session.Undo());
        Assert.Equal(before, session.File.ToYaml());
        Assert.Equal(Eyes, Hex(session.File.OldHairColor(facial: false)!.Value));
    }
}
