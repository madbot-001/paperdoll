using Avalonia.Controls;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

/// <summary>
/// The Markings side list: hair and facial hair first, an organ whose one layer is its own name
/// (Arm left, Left arm) as that layer's row, and the other organs grouped.
/// </summary>
public partial class MainWindow
{
    // An organ the side list shows as one row, the row's layer and name; clicking the organ
    // anywhere (a breadcrumb, a part named by path) goes to that row.
    private readonly Dictionary<string, (string Layer, string Label)> _flatLayers = [];

    private static readonly string[] HairLayerNames = ["Hair", "FacialHair"];

    // Whether the layer has something to show: markings on it, or markings it takes and offers.
    private bool LayerShown(EditorSession session, CharacterLook look, OrganInfo organ, string layer) =>
        Applied(look, organ.Category, layer).Count > 0
            || (session.LayerLimit(organ, layer) != 0 && session.AvailableMarkings(organ, layer).Count > 0);

    /// <summary>The organ and layer the species' hair, then facial hair, are on, when it takes them.</summary>
    private IEnumerable<(OrganInfo Organ, string Layer)> HairLayers(SpeciesInfo species)
    {
        var session = _session!;
        foreach (var name in HairLayerNames)
        {
            foreach (var organ in species.Organs.Where(o => o.MarkingGroup != null && o.MarkingLayers.Contains(name)))
            {
                if (LayerShown(session, session.Look!, organ, name))
                    yield return (organ, name);
            }
        }
    }

    // "Arm left" and "Left arm" name the same thing.
    private static bool SameName(string a, string b) =>
        Words(a).ToLowerInvariant().Split(' ').Order().SequenceEqual(Words(b).ToLowerInvariant().Split(' ').Order());

    private void BuildMarkingsList(EditorSession session, CharacterLook look, SpeciesInfo species, Dictionary<string, TreeViewItem> items)
    {
        _flatLayers.Clear();
        var hair = HairLayers(species).ToList();

        TreeViewItem LayerRow(OrganInfo organ, string layer, string label, string? shownCount)
        {
            var applied = Applied(look, organ.Category, layer);
            var limit = session.LayerLimit(organ, layer);
            var count = shownCount ?? (limit is { } l ? $"{applied.Count}/{l}" : applied.Count.ToString());
            var row = Item(new Node(NodeKind.Layer, organ.Category, layer), HeaderFor(label, count), applied.Count > 0, items);
            for (var i = 0; i < applied.Count; i++)
                row.Items.Add(Item(new Node(NodeKind.Marking, organ.Category, layer, i),
                    MarkingHeader(session.MarkingName(applied[i].Id), OwnColors(session, applied[i])), false, items));
            return row;
        }

        foreach (var (organ, layer) in hair)
            Explorer.Items.Add(LayerRow(organ, layer, Words(layer), null));

        foreach (var organ in species.Organs.Where(o => o.MarkingGroup != null))
        {
            var layers = organ.MarkingLayers
                .Where(layer => !hair.Contains((organ, layer)) && LayerShown(session, look, organ, layer))
                .ToList();
            if (layers.Count == 0)
            {
                // Its hair is up at the top; the organ itself leads there.
                if (hair.FirstOrDefault(h => h.Organ == organ) is { Layer: { } only })
                    _flatLayers[organ.Category] = (only, Words(only));
                continue;
            }

            // Old-model categories spanning several layers share one limit, shown on the category.
            var shared = session.SharesLimit(organ);
            var sharedCount = shared && session.LayerLimit(organ, organ.MarkingLayers[0]) is { } total
                ? $"{session.LimitCount(organ, organ.MarkingLayers[0])}/{total}" : null;

            // One layer that is the organ by another name (Arm left, Left arm) is one row.
            if (layers.Count == 1 && SameName(organ.Category, layers[0]))
            {
                _flatLayers[organ.Category] = (layers[0], Words(layers[0]));
                Explorer.Items.Add(LayerRow(organ, layers[0], Words(layers[0]), sharedCount));
                continue;
            }

            var organItem = Item(new Node(NodeKind.Organ, organ.Category), HeaderFor(Words(organ.Category), sharedCount), true, items);
            foreach (var layer in layers)
                organItem.Items.Add(LayerRow(organ, layer, Words(layer), shared ? Applied(look, organ.Category, layer).Count.ToString() : null));
            Explorer.Items.Add(organItem);
        }
    }

    // A layer as the side list names it: by itself where its organ is one row, else under its organ.
    private string LayerPath(string organ, string layer) =>
        _flatLayers.TryGetValue(organ, out var flat) && flat.Layer == layer ? flat.Label : $"{Words(organ)} › {Words(layer)}";

    // A part named by its organ, where the side list shows the organ as one layer, is that layer.
    private Node Resolve(Node node) =>
        _tab == EditorTab.Markings && node is { Kind: NodeKind.Organ, Organ: { } organ } && _flatLayers.TryGetValue(organ, out var flat)
            ? new Node(NodeKind.Layer, organ, flat.Layer)
            : node;
}
