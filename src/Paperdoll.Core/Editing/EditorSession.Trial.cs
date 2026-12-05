using Paperdoll.Core.Characters;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.Core.Editing;

/// <summary>Trying a species on in the preview, without changing the character.</summary>
public sealed partial class EditorSession
{
    // The character as it would be after switching species, kept as a copy that is never saved.
    private (CharacterFile File, CharacterLook Look)? _trial;

    /// <summary>The species the preview shows the character as, or null while it shows the character itself.</summary>
    public string? TrialSpecies => _trial?.Look.Species;

    /// <summary>The look the preview shows while a species is tried on; null otherwise.</summary>
    public CharacterLook? TrialLook => _trial?.Look;

    /// <summary>
    /// Shows the character as this species in the preview, as <see cref="ChangeSpecies"/> would
    /// leave it, but only there: the character, its file, the undo history and the working copy are
    /// not touched. Null, the character's own species, or any edit ends it.
    /// </summary>
    public void TrySpecies(string? speciesId)
    {
        _trial = null;
        var catalog = RequireContent().Characters;
        if (speciesId == null || Look == null || speciesId == Look.Species || !catalog.Species.TryGetValue(speciesId, out var species))
            return;
        var copy = CharacterFile.Parse(RequireFile().ToYaml());
        var look = copy.ReadLook(catalog);
        var sex = species.Sexes.Contains(look.Sex) ? look.Sex : species.Sexes[0];
        copy.WriteLook(new CharacterLook { Species = speciesId, Sex = sex, SkinColor = look.SkinColor, EyeColor = look.EyeColor, Markings = look.Markings }, catalog);
        _trial = (copy, Checked(copy).Look);
    }

    // The trial dressed as the preview is now: its job, clothes and dress-up.
    private CastMember? TrialMember() => _trial is { } trial
        ? new CastMember
        {
            File = trial.File,
            Look = trial.Look,
            Name = "",
            Job = DressedJob(),
            Clothes = ShowClothes,
            DressUp = DressUpShown ? new Dictionary<string, string?>(_dressUp, StringComparer.Ordinal) : new Dictionary<string, string?>(),
        }
        : null;

    private SKBitmap RenderTrial(CastMember member, Direction direction, double seconds)
    {
        var outfit = CastOutfit(member);
        var tints = Fork!.Extras.HasFlag(Forks.ProfileExtras.ItemCustomization) && outfit != null && member.Job is { } job
            ? OutfitTints(member.File, job, CastLoadout(member, job), outfit)
            : null;
        return Renderer!.Render(member.Look, direction, outfit, seconds, tints);
    }
}
