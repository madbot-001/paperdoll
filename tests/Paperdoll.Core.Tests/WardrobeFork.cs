using System.Security.Cryptography;
using System.Text;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using SkiaSharp;

namespace Paperdoll.Core.Tests;

/// <summary>
/// A made-up fork "v" for the wardrobe's items, outfits and pictures: clothing in the game's
/// folders and a fork's copy of them, props outside them, hidden items, the same name on several
/// items, job and other starting gear, and sprite folders listed but not fetched.
/// </summary>
public static class WardrobeFork
{
    public static readonly ForkInfo V = new("v", "Fork V", "o/v", "main", AppearanceModel.New, false, ["v"]);

    private const string Body = """
        - type: species
          id: Human
          name: species-name-human
          roundStart: true
          dollPrototype: VDoll
        - type: entity
          id: VDoll
          components:
          - type: Sprite
            layers:
            - map: [ "enum.HumanoidVisualLayers.Chest" ]
            - map: [ "jumpsuit" ]
            - map: [ "neck" ]
            - map: [ "back" ]
            - map: [ "head" ]
            - map: [ "pocket1" ]
          - type: InitialBody
            organs:
              Torso: OrganTorso
        - type: entity
          id: OrganTorso
          components:
          - type: Organ
            category: Torso
        - type: job
          id: Clerk
          name: job-name-clerk
          startingGear: ClerkGear
        - type: job
          id: Warder
          name: job-name-warder
          startingGear: WarderGear
        - type: job
          id: Usher
          name: job-name-usher
          startingGear: UsherGear
        - type: job
          id: Porter
          name: job-name-porter
        - type: startingGear
          id: ClerkGear
          equipment:
            jumpsuit: ClothingUniformClerk
            head: ClothingHeadHatJob
            pocket1: ClothingPocketPen
        - type: startingGear
          id: WarderGear
          equipment:
            jumpsuit: ClothingUniformClerk
            head: ClothingHeadHatJob
            back: ClothingBackpackTall
        - type: startingGear
          id: UsherGear
          equipment:
            jumpsuit: ClothingUniformClerk
            pocket1: ClothingPocketBadge
        - type: startingGear
          id: SyndicateOperativeGearFull
          equipment:
            jumpsuit: ClothingUniformClerk
            back: ClothingBackpackTall
            head: ClothingHeadHatJob
        - type: startingGear
          id: LoneHatGear
          equipment:
            head: ClothingHeadHatJob
        - type: startingGear
          id: PocketedGear
          equipment:
            head: ClothingHeadHatJob
            pocket1: ClothingPocketPen
        - type: startingGear
          id: GhostGear
          equipment:
            head: ClothingHeadHatJob
            jumpsuit: ClothingUniformClerk
            neck: ClothingGone
        - type: entityCategory
          id: DoNotMap
        """;

    private const string Hats = """
        - type: entity
          id: ClothingHeadBase
          abstract: true
          components:
          - type: Clothing
            slots: [ HEAD ]
        - type: entity
          id: ClothingHeadHatJob
          name: job hat
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/job.rsi
            state: icon
        - type: entity
          id: ClothingHeadCapBlue
          name: blue cap placeholder
          suffix: not shown
          description: Not shown.
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadCapRed
          name: cap
          suffix: Red
          description: A red cap.
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadCapGreen
          name: cap
          suffix: Green
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadCapSecurity
          name: security cap
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadCapSecurityAlt
          name: security cap
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadHatOne
          name: plain hat
          suffix: Plain
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadHatTwo
          name: plain hat
          suffix: Plain
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        """;

    private const string Misc = """
        - type: entity
          id: ClothingHeadMarker
          name: marker hat
          categories: [ DoNotMap ]
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadMarkerChild
          name: marker child hat
          parent: ClothingHeadMarker
        """;

    private const string Hardsuits = """
        - type: entity
          id: ClothingHeadHardHelmet
          name: hard helmet
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/hardhelmet.rsi
          - type: Clothing
            sprite: Clothing/Head/hardhelmet.rsi
        """;

    private const string Coats = """
        - type: entity
          id: ClothingHeadHood
          name: coat hood
          categories: [ HideSpawnMenu ]
          parent: ClothingHeadBase
          components:
          - type: Sprite
            sprite: Clothing/Head/cap.rsi
            state: icon
        - type: entity
          id: ClothingHeadHoodChild
          name: child hood
          parent: ClothingHeadHood
        """;

    private const string Plushies = """
        - type: entity
          id: PlushieHat
          name: plush hat
          components:
          - type: Sprite
            sprite: Objects/Fun/plush.rsi
            layers:
            - state: base
            - state: ribbon
          - type: Clothing
            slots: [ HEAD ]
        - type: entity
          id: ClothingPocketPen
          name: pen
          components:
          - type: Sprite
            sprite: Clothing/Pocket/pen.rsi
            state: icon
          - type: Clothing
            slots: [ POCKET ]
        - type: entity
          id: ClothingPocketBadge
          name: badge
          components:
          - type: Sprite
            sprite: Clothing/Pocket/badge.rsi
            state: icon
          - type: Clothing
            slots: [ POCKET ]
        """;

    private const string Uniforms = """
        - type: entity
          id: ClothingUniformClerk
          name: clerk uniform
          components:
          - type: Sprite
            sprite: Clothing/Uniforms/clerk.rsi
            state: icon
          - type: Clothing
            slots: [ innerclothing ]
        """;

    private const string Others = """
        - type: entity
          id: ClothingNeckScarf
          name: long scarf
          components:
          - type: Sprite
            sprite: Clothing/Neck/scarf.rsi
            state: icon
          - type: Clothing
            slots: [ neck, HEAD ]
        - type: entity
          id: ClothingBackpackTall
          name: tall backpack
          components:
          - type: Sprite
            sprite: Clothing/Back/tall.rsi
            state: icon
          - type: Clothing
            slots: BACK
        """;

    private const string Strings = """
        job-name-clerk = Clerk of works
        ent-ClothingHeadCapBlue = blue cap
            .desc = A blue cap,
                dyed by hand.
            .suffix = Dyed
        ent-ClothingHeadCapGreen =
            .desc = { ent-ClothingHeadCapBlue.desc }
        ent-ClothingHeadHardHelmet = hard helmet
            .desc = { ent-Nowhere.desc }
        """;

    private static string Meta(params string[] states) =>
        $$"""{"version":1,"license":"CC-BY-SA-3.0","copyright":"made up","size":{"x":32,"y":32},"states":[{{string.Join(",", states.Select(s => $"{{\"name\":\"{s}\"}}"))}}]}""";

    // A different picture for each path, so no two files share an object.
    private static byte[] Png(string seed)
    {
        using var bitmap = new SKBitmap(32, 32);
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(seed));
        bitmap.Erase(new SKColor(hash[0], hash[1], hash[2]));
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // The jobs' and other starting gear's items (hat, uniform, pen, badge, backpack) come with the
    // fork; the other items' folders (caps, the scarf, a hardsuit helmet, a plush) are only listed.
    // The folder's meta.json and one PNG per state, fetched with the fork or only listed.
    private static MemoryForkStore Rsi(this MemoryForkStore store, string folder, bool fetched, params string[] states)
    {
        var root = $"Resources/Textures/{folder}";
        void Put(string path, byte[] data)
        {
            if (fetched)
                store.Add("v", path, data);
            else
                store.AddUnfetched("v", path, data);
        }
        Put($"{root}/meta.json", Encoding.UTF8.GetBytes(Meta(states)));
        foreach (var state in states)
            Put($"{root}/{state}.png", Png($"{folder}/{state}"));
        return store;
    }

    public static MemoryForkStore Store() => new MemoryForkStore()
        .Add("v", "Resources/Prototypes/Entities/body.yml", Body)
        .Add("v", "Resources/Prototypes/Entities/Clothing/Head/hats.yml", Hats)
        .Add("v", "Resources/Prototypes/Entities/Clothing/Head/misc.yml", Misc)
        .Add("v", "Resources/Prototypes/_Fork/Entities/Clothing/Head/Hardsuits/helmet.yml", Hardsuits)
        .Add("v", "Resources/Prototypes/Entities/Clothing/OuterClothing/coats.yml", Coats)
        .Add("v", "Resources/Prototypes/Entities/Objects/Fun/plushies.yml", Plushies)
        .Add("v", "Resources/Prototypes/Entities/Clothing/Uniforms/Jumpsuit/clerk.yml", Uniforms)
        .Add("v", "Resources/Prototypes/Entities/Clothing/Neck/scarfs.yml", Others)
        .Add("v", "Resources/Locale/en-US/wardrobe.ftl", Strings)
        // What the job's gear and the body use comes with the fork.
        .Rsi("Clothing/Head/job.rsi", true, "icon", "equipped-HELMET")
        .Rsi("Clothing/Uniforms/clerk.rsi", true, "icon", "equipped-INNERCLOTHING")
        .Rsi("Clothing/Pocket/pen.rsi", true, "icon")
        .Rsi("Clothing/Pocket/badge.rsi", true, "icon", "equipped-POCKET1")
        .Rsi("Clothing/Back/tall.rsi", true, "icon", "equipped-BACKPACK")
        // The rest is only listed.
        .Rsi("Clothing/Head/cap.rsi", false, "icon", "equipped-HELMET", "inhand-left")
        .Rsi("Clothing/Head/hardhelmet.rsi", false, "equipped-HELMET", "inhand-left")
        .Rsi("Clothing/Neck/scarf.rsi", false, "icon", "equipped-NECK", "equipped-HELMET")
        .Rsi("Objects/Fun/plush.rsi", false, "base", "ribbon", "unused");

    public static async Task<(EditorSession Session, MemoryForkStore Store)> Opened(string job = "Clerk")
    {
        var store = Store();
        var session = new EditorSession(store);
        await session.LoadForkAsync(V, update: false, ct: TestContext.Current.CancellationToken);
        session.NewCharacter("Human");
        session.PreviewJob = job;
        return (session, store);
    }
}
