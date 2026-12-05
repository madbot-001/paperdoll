using Paperdoll.App.Controls;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

/// <summary>The colours the character has now, offered under every set of colour sliders.</summary>
public partial class MainWindow
{
    // Skin and eyes first, then the colours of the markings, each colour once however many markings use it.
    private IReadOnlyList<CharacterColor> CharacterColors()
    {
        if (_session?.Look is not { } look)
            return [];
        var colors = new List<CharacterColor>();
        void Add(string label, Rgba color)
        {
            if (!colors.Any(c => c.Color.ToHex()[..7] == color.ToHex()[..7]))
                colors.Add(new CharacterColor(label, color));
        }
        Add("Skin", look.SkinColor);
        Add("Eyes", look.EyeColor);
        foreach (var (organ, layers) in look.Markings.OrderBy(o => o.Key, StringComparer.Ordinal))
        {
            foreach (var (layer, entries) in layers.OrderBy(l => l.Key, StringComparer.Ordinal))
            {
                foreach (var entry in entries)
                {
                    // Sprites that follow another's colour have none of their own.
                    foreach (var color in OwnColors(_session, entry))
                        Add(_session.MarkingName(entry.Id), color);
                }
            }
        }
        return colors;
    }
}
