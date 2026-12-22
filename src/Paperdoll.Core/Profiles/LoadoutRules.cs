// Ported from Space Station 14's HumanoidCharacterProfile.EnsureValid (the loadout part) and
// RoleLoadout.EnsureValid, Copyright (c) 2017-2026 Space Wizards Federation, MIT licence.
// See THIRD-PARTY-NOTICES.md.

using Paperdoll.Core.Outfits;
using YamlDotNet.RepresentationModel;

namespace Paperdoll.Core.Profiles;

/// <summary>
/// The game's check of saved loadouts, applied to the file as read so that loadouts it leaves
/// alone are written back unchanged. Playtime needs are left to the server, which knows them.
/// </summary>
internal static class LoadoutRules
{
    public static void Check(CharacterFile file, OutfitCatalog outfits, string species, List<RuleFix> fixes, bool customizable = false, bool strictLoadouts = false)
    {
        if (!file.Profile.Children.TryGetValue(new YamlScalarNode("_loadouts"), out var node) || node is not YamlMappingNode roles)
            return;
        var notes = new List<string>();

        foreach (var (key, value) in roles.Children.ToList())
        {
            var roleId = ((YamlScalarNode)key).Value!;
            if (!outfits.RoleLoadouts.TryGetValue(roleId, out var groupIds))
            {
                roles.Children.Remove(key);
                notes.Add($"{roleId} is not a job here, so its loadout was removed");
                continue;
            }
            if (value is not YamlMappingNode role)
            {
                roles.Children.Remove(key);
                file.RoleLoadout(roleId, create: true);
                continue;
            }

            // Monolith drops saved role entries whose explicit role disagrees with the key; upstream fills it in.
            var savedRole = CharacterFile.NullableScalar(role, "role");
            if (strictLoadouts && savedRole != null && savedRole != roleId)
            {
                roles.Children.Remove(key);
                notes.Add($"{roleId} names role {savedRole}, so its loadout was removed");
                continue;
            }
            if (CharacterFile.Scalar(role, "role") != roleId)
                role.Children[new YamlScalarNode("role")] = new YamlScalarNode(roleId);

            CheckName(role, roleId, outfits, notes);
            CheckGroups(role, roleId, groupIds, outfits, species, notes, strictLoadouts);
            if (customizable)
                WriteCustomizationFields(role);
        }

        // The same change in several jobs is listed once, with how many.
        var listed = notes.GroupBy(n => n, StringComparer.Ordinal).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ({g.Count()} jobs)");
        if (notes.Count > 0)
            fixes.Add(new("loadouts", "Loadouts were fitted to the game's rules: " + string.Join("; ", listed) + "."));
    }

    // Only roles that allow it keep a name. As in the game, only a name over the length is trimmed
    // and cut (so it may end in a space); a shorter one is kept as written; a blank one is none.
    private static void CheckName(YamlMappingNode role, string roleId, OutfitCatalog outfits, List<string> notes)
    {
        var name = CharacterFile.NullableScalar(role, "entityName");
        if (!role.Children.ContainsKey(new YamlScalarNode("entityName")))
        {
            role.Children[new YamlScalarNode("entityName")] = CharacterFile.Null();
            return;
        }
        if (name == null)
            return;
        string? kept = null;
        if (outfits.NamedRoles.ContainsKey(roleId))
        {
            var trimmed = name.Trim();
            kept = trimmed.Length == 0 ? null
                : trimmed.Length > CharacterRules.MaxNameLength ? trimmed[..CharacterRules.MaxNameLength]
                : name;
        }
        if (kept == name)
            return;
        role.Children[new YamlScalarNode("entityName")] = kept == null ? CharacterFile.Null() : CharacterFile.Text(kept);
        notes.Add(outfits.NamedRoles.ContainsKey(roleId) ? $"the {roleId} name was trimmed to fit" : $"{roleId} takes no custom name, so it was cleared");
    }

    // Euphoria saves every chosen loadout with its name, description and colour, null when unset;
    // entries that lack them get them filled in.
    private static void WriteCustomizationFields(YamlMappingNode role)
    {
        if (!role.Children.TryGetValue(new YamlScalarNode("selectedLoadouts"), out var selected) || selected is not YamlMappingNode groups)
            return;
        foreach (var list in groups.Children.Values.OfType<YamlSequenceNode>())
        {
            for (var i = 0; i < list.Children.Count; i++)
            {
                if (list.Children[i] is YamlMappingNode entry && CharacterFile.Scalar(entry, "prototype") is { } id
                    && !new[] { "colorOverride", "descriptionOverride", "nameOverride" }.All(k => entry.Children.ContainsKey(new YamlScalarNode(k))))
                {
                    list.Children[i] = CharacterFile.CustomizedEntry(new LoadoutEntry(id,
                        CharacterFile.NullableScalar(entry, "nameOverride"), CharacterFile.NullableScalar(entry, "descriptionOverride"), CharacterFile.NullableScalar(entry, "colorOverride")));
                }
            }
        }
    }

    private static void CheckGroups(YamlMappingNode role, string roleId, IReadOnlyList<string> groupIds, OutfitCatalog outfits, string species, List<string> notes, bool strictLoadouts)
    {
        if (!role.Children.TryGetValue(new YamlScalarNode("selectedLoadouts"), out var selectedNode) || selectedNode is not YamlMappingNode selected)
            role.Children[new YamlScalarNode("selectedLoadouts")] = selected = new YamlMappingNode();

        // The game adds any of the role's groups that are missing.
        var added = groupIds.Where(g => !selected.Children.ContainsKey(new YamlScalarNode(g))).ToHashSet(StringComparer.Ordinal);
        foreach (var groupId in added)
            selected.Children[new YamlScalarNode(groupId)] = new YamlSequenceNode();

        foreach (var (key, value) in selected.Children.ToList())
        {
            var groupId = ((YamlScalarNode)key).Value!;
            // What the fork's patches add to a role or a group is not known, so what was saved there stays; the game checks it.
            var patched = groupIds.Contains(groupId) ? outfits.IsPatched("loadoutGroup", groupId) : outfits.IsPatched("roleLoadout", roleId);
            if (patched && !added.Contains(groupId))
                continue;
            if (!groupIds.Contains(groupId) || !outfits.Groups.TryGetValue(groupId, out var group))
            {
                // A role may list a group the game cannot use (Euphoria's Mime lists an abstract
                // one); it is added and dropped again, which only matters if the file had it.
                selected.Children.Remove(key);
                if (!added.Contains(groupId))
                    notes.Add($"{roleId} has no group {groupId}");
                continue;
            }

            var entries = (value as YamlSequenceNode)?.Children.OfType<YamlMappingNode>().ToList() ?? [];
            var candidates = entries;
            if (strictLoadouts)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                candidates = entries.Where(e => CharacterFile.Scalar(e, "prototype") is not { } id || seen.Add(id)).ToList();
                if (candidates.Count < entries.Count)
                    notes.Add($"{groupId} had repeated entries removed");
            }
            var kept = group.MaxLimit > 0 ? candidates.Take(group.MaxLimit).ToList() : candidates.ToList();
            if (kept.Count < candidates.Count)
                notes.Add($"{groupId} takes at most {group.MaxLimit}");
            for (var i = kept.Count - 1; i >= 0; i--)
            {
                var id = CharacterFile.Scalar(kept[i], "prototype");
                var reason = id == null || !outfits.Loadouts.TryGetValue(id, out var loadout) ? $"{id ?? "an entry"} is not a loadout here"
                    : !group.Loadouts.Contains(id) ? $"{id} is not in {groupId}"
                    : outfits.Check(loadout, species) == LoadoutCheck.WrongSpecies && !outfits.IsPatched("loadout", id) ? $"{id} is not for {species}"
                    : null;
                if (reason != null)
                {
                    kept.RemoveAt(i);
                    notes.Add(reason);
                }
            }

            // Too few: fill from the fallbacks, then the top of the list, skipping ones that need playtime.
            foreach (var id in group.Fallbacks.Concat(group.Own))
            {
                if (kept.Count >= group.MinLimit)
                    break;
                if (kept.Any(e => CharacterFile.Scalar(e, "prototype") == id) || !outfits.Loadouts.TryGetValue(id, out var loadout)
                    || outfits.Check(loadout, species) != LoadoutCheck.Allowed)
                    continue;
                kept.Add(new YamlMappingNode { { "prototype", id } });
                notes.Add($"{groupId} needs {group.MinLimit}, so {id} was added");
            }

            if (value is not YamlSequenceNode || !kept.SequenceEqual(entries))
                selected.Children[key] = new YamlSequenceNode(kept);
        }
    }
}
