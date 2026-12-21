namespace Paperdoll.Core.Forks;

/// <summary>How a fork stores a character's appearance.</summary>
public enum AppearanceModel
{
    /// <summary>Hair and facial hair in their own fields, markings in one flat list.</summary>
    Old,

    /// <summary>Markings grouped by body organ, then by layer (upstream since 2026-01-20).</summary>
    New,
}

/// <summary>A fork Paperdoll knows how to find.</summary>
/// <param name="Id">Paperdoll's own name for the fork.</param>
/// <param name="Name">Display name.</param>
/// <param name="Repository">GitHub <c>owner/name</c>.</param>
/// <param name="Branch">Branch the fork's servers are built from.</param>
/// <param name="Model">Appearance model at the time of the survey.</param>
/// <param name="Supported">
/// For forks on the old appearance model, whether Paperdoll has been checked against the fork and
/// can edit its characters. Forks on the new model can always be edited.
/// </param>
/// <param name="ServerForkIds">
/// Values of <c>build.fork_id</c> that this fork's servers report on their <c>/info</c> page.
/// </param>
public sealed record ForkInfo(
    string Id,
    string Name,
    string Repository,
    string Branch,
    AppearanceModel Model,
    bool Supported,
    IReadOnlyList<string> ServerForkIds)
{
    /// <summary>
    /// Round-start species the fork hides by default through a server setting (Delta-V's
    /// <c>species.hidden</c>), so <c>roundStart: true</c> alone would list them wrongly.
    /// </summary>
    public IReadOnlyList<string> HiddenSpecies { get; init; } = [];

    /// <summary>Which characters names may contain.</summary>
    public Profiles.NameRule NameRule { get; init; } = Profiles.NameRule.Upstream;

    public SizeRule SizeRule { get; init; } = SizeRule.None;

    /// <summary>Which trait system the fork has, and its overall limits.</summary>
    public Traits.TraitRules TraitRules { get; init; } = Traits.TraitRules.Upstream;

    /// <summary>
    /// The height range of species that name none (<c>SpeciesPrototype.MinHeight</c> and
    /// <c>MaxHeight</c>): 0.8 to 1.2 in Delta-V, 0.7 to 1.25 in Euphoria.
    /// </summary>
    public (float Min, float Max) DefaultHeights { get; init; } = (0.8f, 1.2f);

    public ProfileExtras Extras { get; init; } = ProfileExtras.None;

    /// <summary>Whether the fork's servers list themselves as 18+ on the server hub (its <c>18+</c> tag, as of 2026-11-12).</summary>
    public bool Adult { get; init; }

    /// <summary>How the fork keeps character records, where it has them (<see cref="ProfileExtras.Records"/>).</summary>
    public Profiles.RecordFormat RecordFormat { get; init; } = Profiles.RecordFormat.CosmaticDrift;

    /// <summary>The job players fall back to when they pick none (<c>SharedGameTicker.FallbackOverflowJob</c>).</summary>
    public string FallbackJob { get; init; } = "Passenger";

    /// <summary>
    /// The longest description the game keeps (<c>ic.flavor_text_length</c>, or older forks'
    /// <c>MaxDescLength</c>): 512 upstream, 1024 in Euphoria, 2048 in Wayfarer and Triad.
    /// </summary>
    public int MaxFlavorTextLength { get; init; } = 512;

    /// <summary>How a marking's colours are fitted when it has gained or lost sprites (<c>MarkingManager.EnsureValidColors</c>).</summary>
    public MarkingColorRepair MarkingColorRepair { get; init; } = MarkingColorRepair.RepeatLast;

    /// <summary>
    /// Whether saved loadouts drop entries whose <c>role</c> disagrees with the map key and remove
    /// repeated prototype entries within a group before enforcing <c>maxLimit</c> (Monolith).
    /// </summary>
    public bool StrictLoadouts { get; init; }
}

/// <summary>What a fork does with a marking's colours when their number no longer matches its sprites.</summary>
public enum MarkingColorRepair
{
    /// <summary>Extra colours are dropped and missing ones repeat the last (upstream, and most forks).</summary>
    RepeatLast,

    /// <summary>Every colour becomes white (Delta-V).</summary>
    AllWhite,

    /// <summary>Extra colours are dropped and missing ones repeat the first (Euphoria, for tails that gained a back half).</summary>
    RepeatFirst,
}

/// <summary>Character fields some forks add to the saved profile.</summary>
[Flags]
public enum ProfileExtras
{
    None = 0,

    /// <summary>Euphoria's <c>customspeciename</c>, shown instead of the species' name.</summary>
    CustomSpeciesName = 1,

    /// <summary>Character records from Cosmatic Drift (<c>cosmaticDriftCharacterRecords</c>), in Delta-V, Euphoria and Starlight.</summary>
    Records = 2,

    /// <summary>Allergies to reagents (<c>cosmaticDriftAllergies</c>), in Euphoria.</summary>
    Allergies = 4,

    /// <summary>A name, description and colour for each chosen loadout item (Floof Station's, in Euphoria).</summary>
    ItemCustomization = 8,

    /// <summary>
    /// Starlight's IC Info tab: a physical description (saved as both <c>physicalDescription</c>
    /// and <c>flavorText</c>), <c>personalityDescription</c>, <c>exploitableInfo</c> and
    /// <c>secrets</c>. The physical description takes the place of the Description tab.
    /// </summary>
    IcInfo = 16,

    /// <summary>Starlight's OOC Info tab: <c>personalNotes</c> and <c>oOCNotes</c>.</summary>
    OocInfo = 32,

    /// <summary>Starlight's voice for silicon roles (<c>siliconVoice</c>), one of its <c>voice</c> prototypes marked <c>silicon</c>.</summary>
    SiliconVoice = 64,

    /// <summary>Starlight's glowing hair, facial hair and eyes (<c>hairGlowing</c>, <c>facialHairGlowing</c>, <c>eyeGlowing</c> in the appearance).</summary>
    Glowing = 128,

    /// <summary>
    /// Starlight's roundstart cybernetics (<c>cybernetics</c>): limb parts the character starts
    /// with, paid for from the species' points.
    /// </summary>
    Cybernetics = 256,
}

/// <summary>How a fork sizes characters on screen.</summary>
public enum SizeRule
{
    /// <summary>Everyone is drawn at the sprite's own size (upstream).</summary>
    None,

    /// <summary>
    /// Delta-V and forks built on it: drawn at the species' <c>baseScale</c> times the character's
    /// height (<c>cosmaticDriftCharacterHeight</c>), which is clamped to the species'
    /// <c>minHeight</c> to <c>maxHeight</c> and rounded to two decimals.
    /// </summary>
    SpeciesScaleTimesHeight,

    /// <summary>
    /// Einstein Engines' height and width, as Goob and its forks have them: drawn at the
    /// character's <c>width</c> across and <c>height</c> up, each clamped to the species' range.
    /// The lobby also keeps the two within the species' <c>sizeRatio</c> of each other and shows
    /// centimetres and weight.
    /// </summary>
    HeightAndWidth,
}
