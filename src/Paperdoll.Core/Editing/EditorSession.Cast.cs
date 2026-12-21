using System.Numerics;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Outfits;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.Core.Editing;

/// <summary>
/// One character in a group picture: a copy of a character fitted to the loaded fork, and how
/// it is shown. Never changed once made; a change makes a new one. Its file is a copy held only
/// here: never written anywhere, and never the open character's.
/// </summary>
public sealed record CastMember
{
    /// <summary>The copy, with the game's rules applied for the loaded fork.</summary>
    public required CharacterFile File { get; init; }

    public required CharacterLook Look { get; init; }

    /// <summary>The name under the character in the picture; the file's name is not changed.</summary>
    public required string Name { get; init; }

    /// <summary>What fitting the file to the loaded fork changed that shows in the picture.</summary>
    public IReadOnlyList<RuleFix> Fixes { get; init; } = [];

    public Direction Facing { get; init; } = Direction.South;

    public bool Clothes { get; init; } = true;

    /// <summary>The job the character is dressed for; null for none.</summary>
    public string? Job { get; init; }

    /// <summary>Items tried on in place of the job's, by slot (null for nothing), as the main preview had them.</summary>
    public IReadOnlyDictionary<string, string?> DressUp { get; init; } = new Dictionary<string, string?>();

    /// <summary>Where the character stands in a demo room, in tiles (the middle of its square); null until placed.</summary>
    public Vector2? Place { get; init; }
}

/// <summary>Characters for a group picture, read without opening them.</summary>
public sealed partial class EditorSession
{
    // The fixes whose changes show in a picture; job, record and other notes do not.
    private static readonly HashSet<string> PictureFields = new(StringComparer.Ordinal)
    {
        "species", "sex", "skinColor", "markings", "height", "width", "loadouts",
    };

    /// <summary>
    /// A character's text fitted to the loaded fork, as a group picture shows it. Only a copy is
    /// changed: the open character and the file the text came from stay as they are.
    /// </summary>
    /// <param name="fileName">The file's name, which stands in for a blank character name.</param>
    public CastMember CastFromText(string yaml, string fileName)
    {
        var content = RequireContent();
        var file = CharacterFile.Parse(yaml);
        var written = file.Name?.Trim();
        var ignored = IgnoredSize(file, Fork!);
        var (fixes, look) = Checked(file, content, Fork!);
        var name = !string.IsNullOrEmpty(written) ? written
            : Path.GetFileNameWithoutExtension(fileName) is { Length: > 0 } stem ? stem : "Unnamed";
        var shown = fixes.Where(f => PictureFields.Contains(f.Field)).ToList();
        if (ignored != null)
            shown.Add(new RuleFix("height", ignored));
        return new CastMember { File = file, Look = look, Name = name, Fixes = shown, Job = StartJob(file) };
    }

    /// <summary>
    /// The open character as the preview shows it now (its job, clothes and dress-up), copied so
    /// that nothing done to the copy reaches it.
    /// </summary>
    public CastMember CastFromOpen()
    {
        var file = CharacterFile.Parse(RequireFile().ToYaml());
        var name = file.Name?.Trim() is { Length: > 0 } written ? written : "Unnamed";
        return new CastMember
        {
            File = file,
            Look = file.ReadLook(RequireContent().Characters),
            Name = name,
            Job = DressedJob(),
            Clothes = ShowClothes,
            DressUp = DressUpShown ? new Dictionary<string, string?>(_dressUp, StringComparer.Ordinal) : new Dictionary<string, string?>(),
        };
    }

    // A size written for another fork's rule, which this fork does not read.
    private static string? IgnoredSize(CharacterFile file, ForkInfo fork)
    {
        var deltaV = file.GetValue(CharacterSize.DeltaVHeightKey) != null;
        var goob = file.GetValue(CharacterSize.HeightKey) != null || file.GetValue(CharacterSize.WidthKey) != null;
        if ((deltaV && fork.SizeRule != SizeRule.SpeciesScaleTimesHeight) || (goob && fork.SizeRule != SizeRule.HeightAndWidth))
            return $"The file's height is for another fork; {fork.Name} draws {(fork.SizeRule == SizeRule.None ? "every character at one size" : "its own size setting")}.";
        return null;
    }

    /// <summary>
    /// The job a character from a file is first dressed for: its High job, else the fork's
    /// fallback job, else the first job; a job drawn as another body (a borg) is passed over.
    /// </summary>
    public string? StartJob(CharacterFile file)
    {
        var jobs = RequireContent().Outfits.Jobs;
        foreach (var candidate in new[] { file.HighPriorityJob, Fork?.FallbackJob })
        {
            if (candidate != null && jobs.TryGetValue(candidate, out var info) && info.PreviewEntity == null)
                return candidate;
        }
        return RequireContent().Outfits.SelectableJobs().FirstOrDefault(j => j.PreviewEntity == null)?.Id;
    }

    /// <summary>The body a cast member's job draws instead of the character (a borg), whatever its clothes; null for most jobs.</summary>
    public string? CastEntity(CastMember member) =>
        member.Job is { } job && RequireContent().Outfits.Jobs.TryGetValue(job, out var info) ? info.PreviewEntity : null;

    /// <summary>What a cast member wears, slot to item: its job's outfit with its dress-up; null when clothes are off.</summary>
    public IReadOnlyDictionary<string, string>? CastOutfit(CastMember member)
    {
        var outfits = RequireContent().Outfits;
        if (!member.Clothes || member.Job is not { } job || !outfits.Jobs.ContainsKey(job))
            return null;
        var dressed = new Dictionary<string, string>(outfits.OutfitFor(job, CastLoadout(member, job)), StringComparer.Ordinal);
        foreach (var (slot, item) in member.DressUp)
        {
            if (item == null)
                dressed.Remove(slot);
            else
                dressed[slot] = item;
        }
        return dressed;
    }

    private RoleLoadout CastLoadout(CastMember member, string job) =>
        RequireContent().Outfits.LoadoutFor(job, member.Look.Species, member.File.Loadouts.GetValueOrDefault(OutfitCatalog.RoleFor(job)));

    /// <summary>A cast member facing its way, as the preview would draw it. The caller disposes it.</summary>
    /// <param name="seconds">How far into their animations animated sprites are.</param>
    public SKBitmap RenderCast(CastMember member, double seconds = 0)
    {
        if (CastEntity(member) is { } entity)
            return Renderer!.RenderEntity(entity, member.Facing, seconds);
        var outfit = CastOutfit(member);
        var tints = Fork!.Extras.HasFlag(ProfileExtras.ItemCustomization) && outfit != null && member.Job is { } job
            ? OutfitTints(member.File, job, CastLoadout(member, job), outfit)
            : null;
        return Renderer!.Render(member.Look, member.Facing, outfit, seconds, tints);
    }

    /// <summary>
    /// When a group picture of the cast changes as their animated sprites play, each member facing
    /// its way, all playing together; <see cref="AnimationTimeline.Still"/> when nothing moves.
    /// </summary>
    public AnimationTimeline CastTimeline(IEnumerable<CastMember> cast)
    {
        if (Renderer == null)
            return AnimationTimeline.Still;
        return AnimationTimeline.From(cast.SelectMany(member => CastEntity(member) is { } entity
            ? Renderer.EntityFrameDelays(entity, member.Facing)
            : Renderer.FrameDelays(member.Look, member.Facing, CastOutfit(member))).ToList());
    }

    /// <summary>The size a cast member is drawn at, as <see cref="SpriteScale"/>.</summary>
    public (float X, float Y) CastScale(CastMember member)
    {
        if (CastEntity(member) != null)
            return (1, 1);
        var species = RequireContent().Characters.Species[member.Look.Species];
        return CharacterSize.SpriteScale(Fork!, species, member.File);
    }

    /// <summary>Each sprite folder a cast member draws from, with its licence and credit.</summary>
    public IReadOnlyList<CreditLine> CastCredits(CastMember member)
    {
        if (Renderer == null)
            return [];
        var layers = CastEntity(member) is { } entity ? EntitySprite.Layers(Content!.Prototypes, entity) : Renderer.Layers(member.Look, CastOutfit(member));
        return layers
            .Select(l => l.Sprite.Rsi)
            .Distinct(StringComparer.Ordinal)
            .Select(rsi => Renderer.Meta(rsi) is { } meta ? new CreditLine(rsi, meta.License, meta.Copyright) : new CreditLine(rsi, null, null))
            .ToList();
    }

    /// <summary>The credits of every cast member, each sprite folder once, by path.</summary>
    public IReadOnlyList<CreditLine> CastCredits(IEnumerable<CastMember> cast) =>
        cast.SelectMany(CastCredits)
            .GroupBy(c => c.Rsi, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(c => c.Rsi, StringComparer.Ordinal)
            .ToList();
}
