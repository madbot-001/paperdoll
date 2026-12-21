using System.Text.RegularExpressions;

namespace Paperdoll.Core.Outfits;

/// <summary>
/// A wearable item in the wardrobe, with what a picker needs to list it without reading anything
/// more: where its prototype lives decides <see cref="Category"/> and <see cref="IsNovelty"/>.
/// </summary>
/// <param name="Id">The entity prototype's id.</param>
/// <param name="Slot">The inventory slot it is listed under; an item that fits several is listed once in each.</param>
/// <param name="Category">
/// The folder below the slot's folder under <c>Entities/Clothing</c> (<c>Head/Hats/cap.yml</c> gives
/// <c>Hats</c>); the slot's folder itself for a file directly in it; <see cref="WardrobeItem.PropsCategory"/>
/// for an item whose prototype is not in a clothing folder.
/// </param>
/// <param name="Suffix">The fork's <c>ent-&lt;id&gt;.suffix</c>, else the prototype's <c>suffix</c>; null when neither.</param>
/// <param name="Description">The fork's <c>ent-&lt;id&gt;.desc</c>, else the prototype's <c>description</c>; null when neither.</param>
/// <param name="IsNovelty">The prototype's file is not in a clothing folder (plushies, toys, plants that happen to be wearable).</param>
/// <param name="Hidden">The entity is in the <c>HideSpawnMenu</c> or <c>DoNotMap</c> category (internal items such as a coat's hood).</param>
public sealed record WardrobeItem(string Id, string Slot, string Category, string? Suffix, string? Description, bool IsNovelty, bool Hidden)
{
    /// <summary>The category of items outside the clothing folders.</summary>
    public const string PropsCategory = "Props";

    /// <summary>The fork's name for the item (<c>ent-&lt;id&gt;</c>), else the prototype's name, else the id.</summary>
    public string Name { get; init; } = Id;
}

/// <summary>Names for wardrobe items and outfits that a list can show.</summary>
public static partial class WardrobeNames
{
    /// <summary>
    /// The label to show for each of the items, by id: the item's name, with a suffix (when the
    /// names of several are alike and their suffixes differ) or a short tail of its id after the
    /// name. Of items whose names, suffixes and id tails are all alike, only ids are left to tell
    /// them apart, so the whole id is humanised. An item whose name no other item has keeps it.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Labels(IEnumerable<WardrobeItem> items)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var distinct = items.DistinctBy(i => i.Id, StringComparer.Ordinal).ToList();
        foreach (var group in distinct.GroupBy(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var members = group.ToList();
            if (members.Count == 1)
            {
                labels[members[0].Id] = members[0].Name;
                continue;
            }

            var tokens = members.ToDictionary(m => m.Id, m => Words(m.Id), StringComparer.Ordinal);
            var shared = CommonPrefix(tokens.Values.ToList());
            var suffixes = members.Where(m => !string.IsNullOrWhiteSpace(m.Suffix)).GroupBy(m => m.Suffix!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            foreach (var member in members)
            {
                var suffix = member.Suffix?.Trim();
                var tail = tokens[member.Id].Skip(shared).ToList();
                labels[member.Id] = !string.IsNullOrEmpty(suffix) && suffixes[suffix] == 1 ? $"{member.Name} ({suffix})"
                    : tail.Count > 0 ? $"{member.Name} ({Humanise(tail)})"
                    // The item whose id is the others' start keeps the plain name.
                    : member.Name;
            }

            // Still alike: the whole id, which is never alike.
            foreach (var clash in members.GroupBy(m => labels[m.Id], StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            {
                foreach (var member in clash)
                    labels[member.Id] = $"{member.Name} ({Humanise(member.Id)})";
            }
        }
        return labels;
    }

    /// <summary>
    /// An id as words: <c>SyndicateOperativeGearFull</c> gives <c>Syndicate operative gear full</c>;
    /// capitals that stand together (<c>ERT</c>) stay.
    /// </summary>
    public static string Humanise(string id) => Humanise(Words(id));

    private static string Humanise(IReadOnlyList<string> words) =>
        string.Join(' ', words.Select((word, i) => word.Length > 1 && word.All(char.IsUpper)
            ? word
            : i == 0 ? char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant() : word.ToLowerInvariant()));

    // "ClothingHeadHatBeret2" -> Clothing, Head, Hat, Beret2; "ERTLeader" -> ERT, Leader; "k9" stays one word.
    private static List<string> Words(string id) =>
        WordPattern().Matches(id).Select(m => m.Value).ToList();

    private static int CommonPrefix(IReadOnlyList<List<string>> lists)
    {
        var shared = 0;
        while (lists.All(l => l.Count > shared) && lists.Select(l => l[shared]).Distinct(StringComparer.Ordinal).Count() == 1)
            shared++;
        return shared;
    }

    [GeneratedRegex(@"[A-Z]+(?![a-z])[0-9]*|[A-Z]?[a-z]+[0-9]*|[0-9]+")]
    private static partial Regex WordPattern();
}
