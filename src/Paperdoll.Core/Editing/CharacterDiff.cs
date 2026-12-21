using System.Globalization;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;
using YamlDotNet.RepresentationModel;

namespace Paperdoll.Core.Editing;

/// <summary>What one row of a comparison reports.</summary>
public enum CharacterDiffKind
{
    Changed,
    Added,
    Removed,

    /// <summary>A change the target fork's rules make when the character is fitted to it.</summary>
    RuleFix,
}

/// <summary>One difference between two versions of a character, as the Compare window lists it.</summary>
/// <param name="Area">The part of the character, such as Identity or Markings.</param>
/// <param name="Field">What in that part, such as Name or Head / Hair.</param>
/// <param name="Note">More about the row: a rule's reason, or the full length of a cut text.</param>
public sealed record CharacterDiffRow(string Area, string Field, string Before, string After, CharacterDiffKind Kind, string? Note = null);

/// <summary>
/// The differences between two versions of a character: the open one and its saved file, another
/// file, or the same character fitted to another fork. Reads both files only; neither is changed.
/// Rows come in a fixed order: by area, then by field in ordinal order, so the same two files
/// always give the same list.
/// </summary>
public static class CharacterDiff
{
    /// <summary>Texts longer than this are cut in the list, with their lengths in the note.</summary>
    public const int ShownText = 80;

    /// <param name="beforeLook">The before file's look; null reads only the colours the file writes plainly.</param>
    /// <param name="afterLook">The after file's look; null reads only the colours the file writes plainly.</param>
    /// <param name="fixes">What fitting the after file to a fork changed, listed last.</param>
    public static IReadOnlyList<CharacterDiffRow> Compare(CharacterFile before, CharacterLook? beforeLook, CharacterFile after, CharacterLook? afterLook,
        IReadOnlyList<RuleFix>? fixes = null)
    {
        var rows = new List<CharacterDiffRow>();
        Identity(rows, before, after);
        Colours(rows, before, beforeLook, after, afterLook);
        Markings(rows, beforeLook, afterLook);
        Jobs(rows, before, after);
        Sets(rows, "Antags", before.AntagPreferences, after.AntagPreferences);
        Sets(rows, "Traits", before.TraitPreferences, after.TraitPreferences);
        Loadouts(rows, before, after);
        AllergyRows(rows, before, after);
        Records(rows, before, after);
        Text(rows, "Description", "Description", before.PhysicalDescription, after.PhysicalDescription);
        Text(rows, "IC Info", "Personality", before.GetValue(CharacterInfo.PersonalityDescription), after.GetValue(CharacterInfo.PersonalityDescription));
        Text(rows, "IC Info", "Exploitable info", before.GetValue(CharacterInfo.ExploitableInfo), after.GetValue(CharacterInfo.ExploitableInfo));
        Text(rows, "IC Info", "Secrets", before.GetValue(CharacterInfo.Secrets), after.GetValue(CharacterInfo.Secrets));
        Text(rows, "OOC Info", "Personal notes", before.GetValue(CharacterInfo.PersonalNotes), after.GetValue(CharacterInfo.PersonalNotes));
        Text(rows, "OOC Info", "OOC notes", before.GetValue(CharacterInfo.OocNotes), after.GetValue(CharacterInfo.OocNotes));
        Sets(rows, "Cybernetics", before.Cybernetics, after.Cybernetics);
        foreach (var fix in fixes ?? [])
            rows.Add(new CharacterDiffRow("Rule fix", fix.Field, "", "", CharacterDiffKind.RuleFix, fix.Message));
        return rows;
    }

    /// <summary>"7 changes, 2 rule fixes", or "No differences".</summary>
    public static string Summary(IReadOnlyCollection<CharacterDiffRow> rows)
    {
        var fixes = rows.Count(r => r.Kind == CharacterDiffKind.RuleFix);
        var changes = rows.Count - fixes;
        if (changes == 0 && fixes == 0)
            return "No differences";
        var text = $"{changes} change{(changes == 1 ? "" : "s")}";
        return fixes == 0 ? text : $"{text}, {fixes} rule fix{(fixes == 1 ? "" : "es")}";
    }

    private static void Identity(List<CharacterDiffRow> rows, CharacterFile before, CharacterFile after)
    {
        var fields = new (string Field, Func<CharacterFile, string?> Read)[]
        {
            ("Name", f => f.Name),
            ("Age", f => f.Age?.ToString(CultureInfo.InvariantCulture)),
            ("Sex", f => f.Sex),
            ("Species", f => f.Species),
            ("Custom species name", f => f.GetValue(CustomSpeciesName.Key)),
            ("Pronouns (gender)", f => f.Gender),
            ("Voice", f => f.Voice),
            ("Silicon voice", f => f.GetValue(CharacterInfo.SiliconVoice)),
            ("Spawn priority", f => f.SpawnPriority),
            ("If no job is free", f => f.PreferenceUnavailable),
            ("Height", f => f.GetValue(CharacterSize.DeltaVHeightKey) ?? f.GetValue(CharacterSize.HeightKey)),
            ("Width", f => f.GetValue(CharacterSize.WidthKey)),
        };
        foreach (var (field, read) in fields)
            Scalar(rows, "Identity", field, read(before), read(after));
    }

    private static void Colours(List<CharacterDiffRow> rows, CharacterFile before, CharacterLook? beforeLook, CharacterFile after, CharacterLook? afterLook)
    {
        Scalar(rows, "Colours", "Skin", beforeLook != null ? Hex(beforeLook.SkinColor) : PlainColour(before, "skinColor"),
            afterLook != null ? Hex(afterLook.SkinColor) : PlainColour(after, "skinColor"));
        Scalar(rows, "Colours", "Eyes", beforeLook != null ? Hex(beforeLook.EyeColor) : PlainColour(before, "eyeColor"),
            afterLook != null ? Hex(afterLook.EyeColor) : PlainColour(after, "eyeColor"));
        Scalar(rows, "Colours", "Hair", HairColour(before, beforeLook, "Hair"), HairColour(after, afterLook, "Hair"));
        Scalar(rows, "Colours", "Facial hair", HairColour(before, beforeLook, "FacialHair"), HairColour(after, afterLook, "FacialHair"));
        Scalar(rows, "Colours", "Glowing", Glowing(beforeLook), Glowing(afterLook));
    }

    private static string? PlainColour(CharacterFile file, string key) =>
        CharacterFile.Scalar(file.Appearance, key) is { } text && Rgba.TryParse(text, out var color) ? Hex(color) : null;

    // The colour of the first marking on a hair layer, else what an old-model file writes for it.
    private static string? HairColour(CharacterFile file, CharacterLook? look, string layer)
    {
        var hair = look?.Markings.Values.SelectMany(o => o).Where(l => l.Key == layer).SelectMany(l => l.Value).FirstOrDefault();
        if (hair is { Colors.Count: > 0 })
            return Hex(hair.Colors[0]);
        return look == null ? PlainColour(file, layer == "Hair" ? "hairColor" : "facialHairColor") : null;
    }

    private static string? Glowing(CharacterLook? look) =>
        look == null || look.Glowing.Count == 0 ? null : string.Join(", ", look.Glowing.Order(StringComparer.Ordinal));

    private static void Markings(List<CharacterDiffRow> rows, CharacterLook? beforeLook, CharacterLook? afterLook)
    {
        if (beforeLook == null || afterLook == null)
            return;
        var keys = Layers(beforeLook).Keys.Union(Layers(afterLook).Keys).Order(StringComparer.Ordinal);
        var beforeLayers = Layers(beforeLook);
        var afterLayers = Layers(afterLook);
        foreach (var key in keys)
        {
            var was = beforeLayers.GetValueOrDefault(key) ?? [];
            var now = afterLayers.GetValueOrDefault(key) ?? [];
            // Hair colour is listed under Colours; its marking is still listed when added, removed or moved.
            var hairLayer = key.EndsWith("/ Hair", StringComparison.Ordinal) || key.EndsWith("/ FacialHair", StringComparison.Ordinal);
            // Each marking is matched to one on the other side: the same one in the same colours
            // first, so swapping two of a kind reads as a move, then any of the same kind.
            var match = new int?[was.Count];
            var taken = new bool[now.Count];
            for (var pass = 0; pass < 2; pass++)
            {
                for (var i = 0; i < was.Count; i++)
                {
                    if (match[i] != null)
                        continue;
                    var j = Enumerable.Range(0, now.Count).Cast<int?>().FirstOrDefault(j => !taken[j!.Value] && now[j.Value].Id == was[i].Id
                        && (pass == 1 || SameColours(now[j.Value], was[i])));
                    if (j is { } found)
                        (match[i], taken[found]) = (found, true);
                }
            }
            for (var i = 0; i < was.Count; i++)
            {
                if (match[i] == null)
                    rows.Add(new CharacterDiffRow("Markings", key, Marking(was[i]), "", CharacterDiffKind.Removed));
            }
            for (var j = 0; j < now.Count; j++)
            {
                if (!taken[j])
                    rows.Add(new CharacterDiffRow("Markings", key, "", Marking(now[j]), CharacterDiffKind.Added));
            }
            var kept = Enumerable.Range(0, was.Count).Where(i => match[i] != null).Select(i => (Was: was[i], Now: now[match[i]!.Value], At: match[i]!.Value)).ToList();
            foreach (var (old, current, _) in kept)
            {
                if (!hairLayer && !SameColours(old, current))
                    rows.Add(new CharacterDiffRow("Markings", key, Marking(old), Marking(current), CharacterDiffKind.Changed, "Recoloured"));
            }
            // The markings on both sides, in each side's order.
            if (kept.Select(k => k.At).Zip(kept.Skip(1).Select(k => k.At)).Any(p => p.First > p.Second))
            {
                rows.Add(new CharacterDiffRow("Markings", key, string.Join(", ", kept.Select(k => Marking(k.Was))),
                    string.Join(", ", kept.OrderBy(k => k.At).Select(k => Marking(k.Now))), CharacterDiffKind.Changed, "Reordered"));
            }
        }
    }

    private static bool SameColours(MarkingEntry a, MarkingEntry b) => a.Colors.Select(Hex).SequenceEqual(b.Colors.Select(Hex));

    // Every layer with markings, as "Organ / Layer".
    private static Dictionary<string, List<MarkingEntry>> Layers(CharacterLook look) =>
        look.Markings.SelectMany(o => o.Value.Where(l => l.Value.Count > 0).Select(l => ($"{o.Key} / {l.Key}", l.Value)))
            .ToDictionary(p => p.Item1, p => p.Value, StringComparer.Ordinal);

    private static string Marking(MarkingEntry marking) =>
        marking.Colors.Count == 0 ? marking.Id : $"{marking.Id} ({string.Join(", ", marking.Colors.Select(Hex))})";

    private static void Jobs(List<CharacterDiffRow> rows, CharacterFile before, CharacterFile after)
    {
        var was = before.JobPriorities;
        var now = after.JobPriorities;
        foreach (var job in was.Keys.Union(now.Keys).Order(StringComparer.Ordinal))
        {
            var a = was.GetValueOrDefault(job) ?? "Never";
            var b = now.GetValueOrDefault(job) ?? "Never";
            if (a == b)
                continue;
            var kind = a == "Never" ? CharacterDiffKind.Added : b == "Never" ? CharacterDiffKind.Removed : CharacterDiffKind.Changed;
            rows.Add(new CharacterDiffRow("Jobs", job, a, b, kind));
        }
    }

    // Ids on one side only: added or removed, each once.
    private static void Sets(List<CharacterDiffRow> rows, string area, IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        foreach (var id in before.Union(after).Order(StringComparer.Ordinal))
        {
            var was = before.Contains(id);
            var now = after.Contains(id);
            if (was && !now)
                rows.Add(new CharacterDiffRow(area, id, "Yes", "", CharacterDiffKind.Removed));
            else if (!was && now)
                rows.Add(new CharacterDiffRow(area, id, "", "Yes", CharacterDiffKind.Added));
        }
    }

    private static void Loadouts(List<CharacterDiffRow> rows, CharacterFile before, CharacterFile after)
    {
        var was = before.Loadouts;
        var now = after.Loadouts;
        foreach (var role in was.Keys.Union(now.Keys).Order(StringComparer.Ordinal))
        {
            var wasGroups = was.GetValueOrDefault(role) ?? new Dictionary<string, IReadOnlyList<string>>();
            var nowGroups = now.GetValueOrDefault(role) ?? new Dictionary<string, IReadOnlyList<string>>();
            foreach (var group in wasGroups.Keys.Union(nowGroups.Keys).Order(StringComparer.Ordinal))
            {
                var a = wasGroups.GetValueOrDefault(group) ?? [];
                var b = nowGroups.GetValueOrDefault(group) ?? [];
                var field = $"{role} / {group}";
                if (!a.SequenceEqual(b))
                {
                    var kind = a.Count == 0 ? CharacterDiffKind.Added : b.Count == 0 ? CharacterDiffKind.Removed : CharacterDiffKind.Changed;
                    rows.Add(new CharacterDiffRow("Loadouts", field, string.Join(", ", a), string.Join(", ", b), kind));
                    continue;
                }
                // The same items: their name, description and colour (Euphoria's) may still differ.
                var wasEntries = before.LoadoutEntries(role, group);
                var nowEntries = after.LoadoutEntries(role, group);
                foreach (var entry in wasEntries)
                {
                    var other = nowEntries.FirstOrDefault(e => e.Prototype == entry.Prototype);
                    if (other != null && other != entry)
                        rows.Add(new CharacterDiffRow("Loadouts", $"{field} / {entry.Prototype}", Customization(entry), Customization(other), CharacterDiffKind.Changed, "Customised"));
                }
            }
        }
    }

    private static string Customization(LoadoutEntry entry) =>
        string.Join("; ", new[] { entry.Name, entry.Description, entry.Color }.Where(t => !string.IsNullOrEmpty(t)).Select(t => Shorten(t!)));

    private static void AllergyRows(List<CharacterDiffRow> rows, CharacterFile before, CharacterFile after)
    {
        var was = Allergies.Read(before).GroupBy(a => a.Reagent).ToDictionary(g => g.Key, g => g.First().Amount, StringComparer.Ordinal);
        var now = Allergies.Read(after).GroupBy(a => a.Reagent).ToDictionary(g => g.Key, g => g.First().Amount, StringComparer.Ordinal);
        foreach (var reagent in was.Keys.Union(now.Keys).Order(StringComparer.Ordinal))
        {
            var a = was.TryGetValue(reagent, out var x) ? Strength(x) : null;
            var b = now.TryGetValue(reagent, out var y) ? Strength(y) : null;
            Scalar(rows, "Allergies", reagent, a, b);
        }
    }

    private static string Strength(float amount) =>
        Allergies.StrengthName(amount) ?? amount.ToString(CultureInfo.InvariantCulture);

    // Read as written, without filling in the game's defaults, so neither file is changed.
    private static void Records(List<CharacterDiffRow> rows, CharacterFile before, CharacterFile after)
    {
        var was = RecordsNode(before);
        var now = RecordsNode(after);
        if (was == null && now == null)
            return;
        var keys = Keys(was).Union(Keys(now)).Order(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            var a = was != null && was.Children.TryGetValue(new YamlScalarNode(key), out var x) ? x : null;
            var b = now != null && now.Children.TryGetValue(new YamlScalarNode(key), out var y) ? y : null;
            if (a is YamlSequenceNode || b is YamlSequenceNode)
                Entries(rows, key, a as YamlSequenceNode, b as YamlSequenceNode);
            else
                Text(rows, "Records", key, (a as YamlScalarNode)?.Value, (b as YamlScalarNode)?.Value);
        }
    }

    private static YamlMappingNode? RecordsNode(CharacterFile file) =>
        file.Profile.Children.TryGetValue(new YamlScalarNode(CharacterRecords.Key), out var node) ? node as YamlMappingNode : null;

    private static IEnumerable<string> Keys(YamlMappingNode? node) =>
        node?.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value).OfType<string>() ?? [];

    private static void Entries(List<CharacterDiffRow> rows, string list, YamlSequenceNode? before, YamlSequenceNode? after)
    {
        var was = EntryTexts(before);
        var now = EntryTexts(after);
        var remaining = now.ToList();
        foreach (var entry in was)
        {
            if (!remaining.Remove(entry))
                rows.Add(new CharacterDiffRow("Records", list, Shorten(entry), "", CharacterDiffKind.Removed, LengthNote(entry, null)));
        }
        foreach (var entry in remaining)
            rows.Add(new CharacterDiffRow("Records", list, "", Shorten(entry), CharacterDiffKind.Added, LengthNote(null, entry)));
    }

    private static List<string> EntryTexts(YamlSequenceNode? list) =>
        list?.Children.OfType<YamlMappingNode>()
            .Select(e => $"{CharacterFile.Scalar(e, "title")} ({CharacterFile.Scalar(e, "involved")}): {CharacterFile.Scalar(e, "description")}")
            .ToList() ?? [];

    // A short value: added, removed or changed; a missing value and an empty one are the same.
    private static void Scalar(List<CharacterDiffRow> rows, string area, string field, string? before, string? after)
    {
        before ??= "";
        after ??= "";
        if (before == after)
            return;
        var kind = before.Length == 0 ? CharacterDiffKind.Added : after.Length == 0 ? CharacterDiffKind.Removed : CharacterDiffKind.Changed;
        rows.Add(new CharacterDiffRow(area, field, before, after, kind));
    }

    // A value that may be long: shown on one line, cut, with both lengths in the note when cut.
    private static void Text(List<CharacterDiffRow> rows, string area, string field, string? before, string? after)
    {
        before ??= "";
        after ??= "";
        if (before == after)
            return;
        var kind = before.Length == 0 ? CharacterDiffKind.Added : after.Length == 0 ? CharacterDiffKind.Removed : CharacterDiffKind.Changed;
        rows.Add(new CharacterDiffRow(area, field, Shorten(before), Shorten(after), kind, LengthNote(before, after)));
    }

    private static string? LengthNote(string? before, string? after)
    {
        if (OneLine(before ?? "").Length <= ShownText && OneLine(after ?? "").Length <= ShownText)
            return null;
        return (before, after) switch
        {
            ({ Length: > 0 }, { Length: > 0 }) => $"{Count(before.Length)} → {Count(after.Length)} characters",
            ({ Length: > 0 }, _) => $"{Count(before.Length)} characters",
            _ => $"{Count(after!.Length)} characters",
        };
    }

    private static string Count(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>A text on one line, cut to <see cref="ShownText"/> characters with an ellipsis.</summary>
    public static string Shorten(string text)
    {
        var line = OneLine(text);
        return line.Length <= ShownText ? line : string.Concat(line.AsSpan(0, ShownText - 1), "…");
    }

    private static string OneLine(string text) =>
        text.ReplaceLineEndings(" ⏎ ").Replace('\t', ' ');

    // #RRGGBB, with the alpha only when it is not full.
    private static string Hex(Rgba color) => color.ToHex() is var hex && hex.EndsWith("FF", StringComparison.Ordinal) ? hex[..7] : hex;
}
