using Paperdoll.Core.Forks;
using Paperdoll.Core.Outfits;
using Paperdoll.Core.Store;

namespace Paperdoll.Core.Editing;

/// <summary>What became of putting a whole outfit on: how it ended, and how many of its items the fork does not have.</summary>
public sealed record OutfitResult(WearResult Result, int Skipped);

// Whole outfits in the wardrobe: a fork's own starting gear, and sets the user saved.
public sealed partial class EditorSession
{
    private (ForkContent Content, string Species, WardrobePresetList Presets)? _presets;

    /// <summary>
    /// The outfits the fork's starting gear offers on the character's body: a job's own, named by the
    /// job, and the others (an operative's, a wizard's) named from their ids, each with at least two
    /// slots the body draws. Worked out once for the fork and species.
    /// </summary>
    public WardrobePresetList OutfitPresets()
    {
        var content = RequireContent();
        var species = Look!.Species;
        if (_presets is not { } cached || cached.Content != content || cached.Species != species)
        {
            var drawn = DrawnSlots().Where(slot => !IsPocket(slot)).ToHashSet(StringComparer.Ordinal);
            _presets = cached = (content, species, WardrobePresets.Build(content.Outfits, content.Wardrobe, content.Strings, drawn.Contains));
        }
        return cached.Presets;
    }

    /// <summary>
    /// What the character wears in the wardrobe by slot, drawn slots only: the job's outfit with what
    /// was tried on put over it, whether or not the preview shows it at the moment. This is what a
    /// saved set keeps.
    /// </summary>
    public IReadOnlyDictionary<string, string> WornOutfit()
    {
        var worn = new Dictionary<string, string>(JobOutfit(), StringComparer.Ordinal);
        foreach (var (slot, item) in _dressUp)
        {
            if (item == null)
                worn.Remove(slot);
            else
                worn[slot] = item;
        }
        var slots = WardrobeSlots().ToHashSet(StringComparer.Ordinal);
        return worn.Where(w => slots.Contains(w.Key)).ToDictionary(w => w.Key, w => w.Value, StringComparer.Ordinal);
    }

    /// <summary>The outfit as it is worn now (<see cref="WornOutfit"/>) as a set to keep under <paramref name="name"/>; changes nothing.</summary>
    public SavedWardrobeSet CaptureWardrobeSet(string name) =>
        new(name, Fork?.Id, WornOutfit().ToDictionary(w => w.Key, w => (string?)w.Value, StringComparer.Ordinal));

    /// <summary>Takes everything off: every slot the wardrobe offers shows nothing.</summary>
    public void TakeAllOff()
    {
        foreach (var slot in WardrobeSlots())
            WearNothing(slot);
    }

    /// <summary>
    /// Puts an outfit from the fork's starting gear on: see <see cref="WearOutfitAsync"/>, which
    /// reports how many of its items the fork lacks (none, as it comes from the fork).
    /// </summary>
    public Task<OutfitResult> WearPresetAsync(WardrobePreset preset, int round, CancellationToken ct = default) =>
        WearOutfitAsync(preset.Slots.ToDictionary(s => s.Key, s => (string?)s.Value, StringComparer.Ordinal), round, ct);

    /// <summary>
    /// Puts a saved set on: see <see cref="WearOutfitAsync"/>; the result's <c>Skipped</c> counts its items
    /// this fork does not have, and their slots keep the job's item rather than showing nothing.
    /// </summary>
    public Task<OutfitResult> WearSavedSetAsync(SavedWardrobeSet set, int round, CancellationToken ct = default) =>
        WearOutfitAsync(set.Slots, round, ct, lackingFromJob: true);

    /// <summary>
    /// Puts a whole outfit on, for a pick made when <see cref="DressUpCleared"/> was <paramref name="round"/>:
    /// every slot the wardrobe offers shows the outfit's item for it or nothing. An item the fork has
    /// no prototype for is not put on (its slot shows nothing) and is counted in the result; a slot of
    /// the outfit the body does not draw is left out without counting. With <paramref name="lackingFromJob"/>
    /// the slot of an item the fork lacks goes back to the job's item instead. The pictures all the items
    /// still lack are downloaded first in one request under the store's turn, and then every piece
    /// goes on together; if that fails, nothing changes and the error is thrown. A later pick in
    /// a slot while the pictures come wins over the outfit's item for it.
    /// </summary>
    public async Task<OutfitResult> WearOutfitAsync(IReadOnlyDictionary<string, string?> outfit, int round, CancellationToken ct = default, bool lackingFromJob = false)
    {
        if (round != DressUpCleared)
            return new OutfitResult(WearResult.Dropped, 0);
        var content = RequireContent();
        var picks = new Dictionary<string, string?>(StringComparer.Ordinal);
        var lacking = new HashSet<string>(StringComparer.Ordinal);
        var jobSlots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in WardrobeSlots())
        {
            var item = outfit.GetValueOrDefault(slot);
            if (item != null && !(content.Prototypes.TryGet("entity", item, out var prototype) && !prototype.Abstract))
            {
                lacking.Add(item);
                item = null;
                if (lackingFromJob)
                    jobSlots.Add(slot);
            }
            picks[slot] = item;
        }

        var stamps = picks.Keys.ToDictionary(slot => slot, slot => _lastPick[slot] = ++_picks, StringComparer.Ordinal);
        IReadOnlyList<StoreEntry> Missing() => picks.Values.OfType<string>().Distinct(StringComparer.Ordinal)
            .SelectMany(MissingSprites).DistinctBy(e => e.Path, StringComparer.Ordinal).ToList();
        if (Missing().Count > 0)
        {
            if ((await FetchWardrobeFilesAsync(content, Missing, ct)).Stopped)
                return new OutfitResult(WearResult.Stopped, lacking.Count);
        }
        ct.ThrowIfCancellationRequested();

        if (round != DressUpCleared || Content != content)
            return new OutfitResult(WearResult.Dropped, lacking.Count);
        var worn = 0;
        foreach (var (slot, item) in picks)
        {
            if (_lastPick.GetValueOrDefault(slot) != stamps[slot])
                continue;
            if (jobSlots.Contains(slot))
                _dressUp.Remove(slot);
            else
                _dressUp[slot] = item;
            worn++;
        }
        return new OutfitResult(worn > 0 || picks.Count == 0 ? WearResult.Worn : WearResult.Dropped, lacking.Count);
    }

    /// <summary>The slots the character's body has a layer for, in the order the game lists them.</summary>
    private IReadOnlyList<string> DrawnSlots()
    {
        var species = RequireContent().Characters.Species[Look!.Species];
        return ClothingResolver.SlotStates.Keys.Where(slot => Renderer!.HasSlot(species, slot)).ToList();
    }

    private static bool IsPocket(string slot) => slot is "pocket1" or "pocket2";
}
