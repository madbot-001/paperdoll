using Paperdoll.Core.Locale;
using Paperdoll.Core.Prototypes;
using YamlDotNet.RepresentationModel;

namespace Paperdoll.Core.Outfits;

// The wardrobe's items with what a picker lists them by, beside the plain ids of BySlot.
public sealed partial class Wardrobe
{
    /// <summary>The items by slot with their category, suffix, description and flags, in prototype id order (the same ones as <see cref="BySlot"/>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<WardrobeItem>> ItemsBySlot { get; init; } = new Dictionary<string, IReadOnlyList<WardrobeItem>>();

    /// <summary>The items that fit a slot, with their details.</summary>
    public IReadOnlyList<WardrobeItem> Entries(string slot) => ItemsBySlot.GetValueOrDefault(slot) ?? [];

    /// <summary>An item's details (the same whichever slot), or null when the id is not a wardrobe item.</summary>
    public WardrobeItem? Find(string entityId) => ItemsBySlot.Values.SelectMany(items => items).FirstOrDefault(i => i.Id == entityId);

    /// <summary>
    /// The items of a slot a picker shows: real clothing, with props and novelty items when asked for
    /// and hidden items (internal ones such as a coat's hood) when asked for.
    /// </summary>
    public IEnumerable<WardrobeItem> Visible(string slot, bool novelty = false, bool hidden = false) =>
        Entries(slot).Where(i => (novelty || !i.IsNovelty) && (hidden || !i.Hidden));

    /// <summary>
    /// The categories among a slot's visible items, in alphabetical order with
    /// <see cref="WardrobeItem.PropsCategory"/> last.
    /// </summary>
    public IReadOnlyList<string> Categories(string slot, bool novelty = false, bool hidden = false) =>
        Visible(slot, novelty, hidden).Select(i => i.Category).Distinct(StringComparer.Ordinal)
            .OrderBy(c => c == WardrobeItem.PropsCategory).ThenBy(c => c, StringComparer.CurrentCulture).ToList();

    // A prototype file counts as clothing when it is in a folder called Clothing at the top of
    // its tree: Entities/Clothing in the game, and a fork's own copy of it (_DV/Entities/Clothing).
    private const int ClothingFolderDepth = 3;

    /// <summary>
    /// What a prototype's file (its path under <c>Resources/Prototypes</c>) says of its entities: whether
    /// it is in a clothing folder, and the category (for a file outside them, <see cref="WardrobeItem.PropsCategory"/>).
    /// </summary>
    public static (bool Clothing, string Category) CategoryOf(string path)
    {
        var parts = path.Split('/');
        var folders = parts[..^1];
        var at = Array.IndexOf(folders, "Clothing", 0, Math.Min(folders.Length, ClothingFolderDepth));
        if (at < 0)
            return (false, WardrobeItem.PropsCategory);
        // Clothing/<slot folder>/<category folder>/...; a file directly in the slot folder (nearly
        // all of them: Head/hats.yml, OuterClothing/coats.yml) is named after the file.
        var below = folders[(at + 1)..];
        var name = below.Length >= 2 ? below[1] : Path.GetFileNameWithoutExtension(parts[^1]);
        return (true, name.Length == 0 ? "Other" : WardrobeNames.Humanise(name));
    }

    private static WardrobeItem ReadItem(PrototypeIndex index, FluentStrings? strings, Prototype prototype, Dictionary<string, HashSet<string>> categories)
    {
        var resolved = index.Resolve("entity", prototype.Id);
        var (clothing, category) = CategoryOf(prototype.Path);
        var applied = CategoriesOf(index, prototype.Id, categories, 0);
        return new WardrobeItem(prototype.Id, "", category,
            Blank(strings?.Attribute($"ent-{prototype.Id}", "suffix") ?? Scalar(resolved, "suffix")),
            Blank(strings?.Attribute($"ent-{prototype.Id}", "desc") ?? Scalar(resolved, "description")),
            !clothing, applied.Contains("HideSpawnMenu") || applied.Contains("DoNotMap"))
        {
            Name = strings?[$"ent-{prototype.Id}"] ?? Scalar(resolved, "name") ?? prototype.Id,
        };
    }

    // The entity categories that apply: the prototype's own (not passed on by inheritance in the
    // file, so read from the prototype as written), and a parent's that can be inherited.
    private static HashSet<string> CategoriesOf(PrototypeIndex index, string id, Dictionary<string, HashSet<string>> known, int depth)
    {
        if (known.TryGetValue(id, out var done))
            return done;
        var set = new HashSet<string>(StringComparer.Ordinal);
        known[id] = set;
        if (depth > 16 || !index.TryGet("entity", id, out var prototype))
            return set;
        foreach (var parent in prototype.Parents)
        {
            foreach (var category in CategoriesOf(index, parent, known, depth + 1))
            {
                if (Inheritable(index, category))
                    set.Add(category);
            }
        }
        if (prototype.Node.Children.TryGetValue(new YamlScalarNode("categories"), out var own) && own is YamlSequenceNode list)
            set.UnionWith(list.Children.OfType<YamlScalarNode>().Select(s => s.Value!));
        return set;
    }

    // The engine's HideSpawnMenu is not inheritable; others are unless their prototype says so.
    private static bool Inheritable(PrototypeIndex index, string category) =>
        category != "HideSpawnMenu"
        && !(index.Resolve("entityCategory", category) is { } node && Scalar(node, "inheritable") is "false" or "False");

    private static string? Scalar(YamlMappingNode? node, string key) =>
        node != null && node.Children.TryGetValue(new YamlScalarNode(key), out var value) && value is YamlScalarNode scalar ? scalar.Value : null;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
