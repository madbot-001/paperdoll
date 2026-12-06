using Paperdoll.Core.Locale;

namespace Paperdoll.Core.Outfits;

/// <summary>
/// A fork's starting gear that shows as a whole outfit: <paramref name="Slots"/> are the slots the
/// body draws, to the item put there (what the gear's other slots hold, and its pocket and hand
/// items, do not draw). <paramref name="IsJob"/> when a job spawns with it, which then names it.
/// </summary>
public sealed record WardrobePreset(string Id, string Name, bool IsJob, IReadOnlyDictionary<string, string> Slots);

/// <summary>The outfits to offer, a job's own in <see cref="Jobs"/> and the rest (an operative's, a wizard's, a pirate's) in <see cref="Other"/>, each by name.</summary>
public sealed record WardrobePresetList(IReadOnlyList<WardrobePreset> Jobs, IReadOnlyList<WardrobePreset> Other)
{
    public static readonly WardrobePresetList None = new([], []);

    public int Count => Jobs.Count + Other.Count;

    /// <summary>The outfit with the id, from either section.</summary>
    public WardrobePreset? Find(string id) => Jobs.Concat(Other).FirstOrDefault(p => p.Id == id);
}

/// <summary>Finds the outfits among a fork's <c>startingGear</c> prototypes.</summary>
public static class WardrobePresets
{
    /// <summary>The fewest drawn slots that make starting gear an outfit; one-item gear is a loadout's single piece.</summary>
    public const int MinSlots = 2;

    /// <summary>
    /// Every starting gear (not only a round-start job's) with at least <see cref="MinSlots"/> slots
    /// that <paramref name="drawn"/> accepts and an item the wardrobe knows. A job's is named by the
    /// job (when several share the gear, one the lobby lists, first by id), the rest
    /// by their humanised id: <c>SyndicateOperativeGearFull</c> is "Syndicate operative gear full".
    /// </summary>
    public static WardrobePresetList Build(OutfitCatalog outfits, Wardrobe wardrobe, FluentStrings strings, Func<string, bool> drawn)
    {
        var jobs = new List<WardrobePreset>();
        var other = new List<WardrobePreset>();
        var known = new HashSet<string>(wardrobe.Entities(), StringComparer.Ordinal);
        foreach (var (gearId, equipment) in outfits.StartingGear.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var slots = equipment.Where(e => drawn(e.Key) && known.Contains(e.Value))
                .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
            if (slots.Count < MinSlots)
                continue;
            var job = outfits.Jobs.Values.Where(j => j.StartingGear == gearId)
                .OrderBy(j => j.Hidden).ThenByDescending(j => j.SetPreference).ThenBy(j => j.Id, StringComparer.Ordinal).FirstOrDefault();
            if (job != null)
                jobs.Add(new WardrobePreset(gearId, strings[job.NameKey] ?? WardrobeNames.Humanise(job.Id), true, slots));
            else
                other.Add(new WardrobePreset(gearId, WardrobeNames.Humanise(gearId), false, slots));
        }
        return new WardrobePresetList(Sorted(jobs), Sorted(other));
    }

    private static List<WardrobePreset> Sorted(List<WardrobePreset> presets) =>
        presets.OrderBy(p => p.Name, StringComparer.CurrentCulture).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
}
