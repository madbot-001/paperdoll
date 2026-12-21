using Paperdoll.Core.Characters;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Editing;

/// <summary>
/// Replace colour: finding the colours a character wears and changing one of them everywhere at
/// once. A colour is matched by its red, green and blue as the file stores them (one byte each),
/// so #336699 and #336699 with another alpha are the same colour, and #336698 is not. Alpha is
/// not compared and is kept where a colour is replaced. Slots that are fully transparent (alpha
/// 0) are not in use and are left alone.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>The label the undo step of <see cref="ReplaceColor"/> carries.</summary>
    public const string ReplaceColorLabel = "Replace colour";

    // The marking categories and layers the game and the old model call hair.
    private static readonly string[] HairNames = ["Hair", "FacialHair"];

    private static (byte R, byte G, byte B) Bytes(Rgba c) => (Channel(c.R), Channel(c.G), Channel(c.B));

    private static byte Channel(float value) => (byte)Math.Round(Math.Clamp(value, 0f, 1f) * 255f);

    private static bool Same(Rgba a, Rgba b) => Bytes(a) == Bytes(b);

    private static bool IsHair(string organ, string layer) => HairNames.Contains(organ) || HairNames.Contains(layer);

    /// <summary>
    /// Every colour the character shows, once each, with how many fields use it and what they are,
    /// the most used first (ties keep the order skin, eyes, hair, markings). A field is the skin,
    /// the eyes, or one sprite colour of one marking. Colours that are drawn from another (a linked
    /// sprite, or on the old model a marking that follows the skin) are not counted. The colours
    /// returned are opaque. Empty when no character is open.
    /// </summary>
    public IReadOnlyList<(Rgba Color, int Uses, ReplaceColorScope Scopes)> ColorsInUse()
    {
        if (Look is not { } look || Content is null)
            return [];
        var found = new Dictionary<(byte R, byte G, byte B), (Rgba Color, int Uses, ReplaceColorScope Scopes)>();
        VisitColors(look, (scope, color) =>
        {
            var key = Bytes(color);
            var (shown, uses, scopes) = found.TryGetValue(key, out var entry) ? entry : (new Rgba(key.R / 255f, key.G / 255f, key.B / 255f), 0, ReplaceColorScope.None);
            found[key] = (shown, uses + 1, scopes | scope);
            return color;
        });
        return found.Values.OrderByDescending(c => c.Uses).ToList();
    }

    /// <summary>
    /// How many fields <see cref="ReplaceColor"/> would change: those in the scope whose colour
    /// has the same red, green and blue as <paramref name="target"/> (see the class remarks).
    /// </summary>
    public int CountColorUses(Rgba target, ReplaceColorScope scope)
    {
        if (Look is not { } look || Content is null || scope == ReplaceColorScope.None)
            return 0;
        var count = 0;
        VisitColors(look, (kind, color) =>
        {
            if (scope.HasFlag(kind) && Same(color, target))
                count++;
            return color;
        });
        return count;
    }

    /// <summary>
    /// Changes every field in the scope that has the colour <paramref name="from"/> to
    /// <paramref name="to"/>, as one undo step named <see cref="ReplaceColorLabel"/>, then applies
    /// the game's rules (a species' skin range, a marking's colours), which may adjust the result;
    /// the fixes they made are returned. Nothing happens, and no step is made, when no field
    /// matches or the two colours are the same.
    /// </summary>
    public IReadOnlyList<RuleFix> ReplaceColor(Rgba from, Rgba to, ReplaceColorScope scope)
    {
        if (Same(from, to) || CountColorUses(from, scope) == 0)
            return [];
        return EditLook(look => VisitColors(look, (kind, color) =>
            scope.HasFlag(kind) && Same(color, from) ? new Rgba(to.R, to.G, to.B, color.A) : color), ReplaceColorLabel);
    }

    // Passes each colour the character shows through the function, which gives the colour to put
    // there, and returns the look so changed. Marking colours the game draws from another are not
    // visited, and neither are fully transparent ones.
    private CharacterLook VisitColors(CharacterLook look, Func<ReplaceColorScope, Rgba, Rgba> visit)
    {
        var catalog = RequireContent().Characters;
        var old = catalog.Species.GetValueOrDefault(look.Species)?.Old;

        Rgba Pass(ReplaceColorScope scope, Rgba color) => color.A <= 0f ? color : visit(scope, color);

        var skin = Pass(ReplaceColorScope.Skin, look.SkinColor);
        var eyes = Pass(ReplaceColorScope.Eyes, look.EyeColor);
        var markings = new Dictionary<string, Dictionary<string, List<MarkingEntry>>>();
        foreach (var (organ, byLayer) in look.Markings)
        {
            var layers = new Dictionary<string, List<MarkingEntry>>();
            foreach (var (layer, entries) in byLayer)
            {
                var hair = IsHair(organ, layer);
                var scope = hair ? ReplaceColorScope.Hair : ReplaceColorScope.Markings;
                var list = new List<MarkingEntry>();
                foreach (var entry in entries)
                {
                    if (!catalog.Markings.TryGetValue(entry.Id, out var marking))
                    {
                        // The rules drop a marking they do not know.
                        list.Add(entry);
                        continue;
                    }
                    var followsSkin = !hair && old?.Layer(marking.Layer) is { MarkingsMatchSkin: true };
                    var colors = entry.Colors.Select((c, i) => followsSkin || marking.IsColorLinked(i) ? c : Pass(scope, c)).ToList();
                    list.Add(entry with { Colors = colors });
                }
                layers[layer] = list;
            }
            markings[organ] = layers;
        }
        return new CharacterLook
        {
            Species = look.Species,
            Sex = look.Sex,
            SkinColor = skin,
            EyeColor = eyes,
            Markings = markings,
            Glowing = look.Glowing,
        };
    }
}
