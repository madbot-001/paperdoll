using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Paperdoll.Core.Outfits;

namespace Paperdoll.App;

/// <summary>What the character spawns with: the Outfit page and the loadout groups of the Loadout tab.</summary>
public partial class MainWindow
{
    // Slots in the order the inventory shows them, with plain names.
    private static readonly (string Slot, string Name)[] Slots =
    [
        ("head", "Head"), ("eyes", "Eyes"), ("ears", "Ears"), ("mask", "Mask"), ("neck", "Neck"),
        ("outerClothing", "Suit"), ("jumpsuit", "Jumpsuit"), ("gloves", "Gloves"), ("belt", "Belt"),
        ("back", "Back"), ("shoes", "Shoes"), ("id", "ID"), ("pocket1", "Pocket"), ("pocket2", "Pocket"),
        ("suitstorage", "Suit storage"),
    ];

    private static string SlotName(string slot) => Slots.FirstOrDefault(s => s.Slot == slot).Name ?? Words(slot);

    private static int SlotOrder(string slot)
    {
        var index = Array.FindIndex(Slots, s => s.Slot == slot);
        return index < 0 ? Slots.Length : index;
    }

    /// <summary>Rows for everything the character spawns with, worn first, then held, then carried.</summary>
    private List<GearRow> GearRows()
    {
        var session = _session!;
        if (session.GearAtSpawn() is not { } gear)
            return [];
        var outfits = session.Content!.Outfits;
        var job = session.DressedJob()!;
        var groupOf = session.LoadoutFor(job).Groups
            .SelectMany(g => g.Loadouts.Select(l => (Loadout: l, g.Group)))
            .GroupBy(x => x.Loadout).ToDictionary(g => g.Key, g => g.First().Group);
        // The loadout group an item came from reads better than the loadout, which is often named after the item.
        string From(GearItem item) => item.Loadout == null ? "Job gear"
            : groupOf.TryGetValue(item.Loadout, out var group) && outfits.Groups.TryGetValue(group, out var info) ? session.Content.Strings.Get(info.NameKey)
            : session.LoadoutName(item.Loadout);
        // Euphoria's custom name for a loadout's item goes first, with the item's own after it.
        string ItemName(GearItem item) =>
            item.Loadout != null && groupOf.TryGetValue(item.Loadout, out var group) && session.CustomizationOf(job, group, item.Loadout)?.Name is { } custom
                ? $"{custom} ({session.EntityName(item.Entity)})"
                : session.EntityName(item.Entity);
        GearRow Row(string where, GearItem item) =>
            new(where, ItemName(item), From(item), item.Entity, item.Loadout != null ? groupOf.GetValueOrDefault(item.Loadout) : null);

        var rows = new List<GearRow>();
        foreach (var (slot, item) in gear.Worn.OrderBy(kv => SlotOrder(kv.Key)))
            rows.Add(Row(SlotName(slot), item));
        foreach (var item in gear.InHand)
            rows.Add(Row("In hand", item));
        foreach (var (slot, items) in gear.Stored.OrderBy(kv => SlotOrder(kv.Key)))
        {
            var holder = gear.Worn[slot];
            foreach (var item in items)
            {
                rows.Add(Row($"In {session.EntityName(holder.Entity)}", item));
                // What comes inside a box, one level down.
                foreach (var fill in outfits.FillOf(item.Entity))
                    rows.Add(new GearRow($"In {session.EntityName(item.Entity)}", FillText(fill), "Comes inside it", fill.Entity, null));
            }
        }
        // What a worn item holds from the start (a filled belt or bag).
        foreach (var (slot, item) in gear.Worn.OrderBy(kv => SlotOrder(kv.Key)))
        {
            foreach (var fill in outfits.FillOf(item.Entity))
                rows.Add(new GearRow($"In {session.EntityName(item.Entity)}", FillText(fill), "Comes inside it", fill.Entity, null));
        }
        return rows;

        string FillText(FillItem fill) =>
            (fill.AmountRange != null ? $"{fill.AmountRange} × " : fill.Amount > 1 ? $"{fill.Amount} × " : "")
            + session.EntityName(fill.Entity)
            + (fill.OneOf ? " (one of these)" : "")
            + (fill.Chance < 1f ? $" ({fill.Chance:0%} chance)" : "");
    }

    private void BuildGearTable()
    {
        var session = _session!;
        var rows = GearRows();
        GearGrid.ItemsSource = rows;
        var job = session.DressedJob();
        var jobName = job != null && session.Content!.Outfits.Jobs.TryGetValue(job, out var info) ? session.Content.Strings.Get(info.NameKey) : job;
        OutfitSummary.Text = job == null
            ? "No job to dress for."
            : $"What {session.File?.Name ?? "the character"} spawns with as {jobName}: loadouts go on first, then the job's own gear fills the empty slots. Double-click an item to change its loadout.";
    }

    private void OnGearDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (GearGrid.SelectedItem is GearRow { Group: { } group })
            Select(new Node(NodeKind.LoadoutGroup, Group: group));
    }

    // A job tried on in the preview that the character would never be given: say so, and offer the
    // one click that fixes it, through the same edit as the Jobs tab so it can be undone.
    private void AddNeverNote(string job)
    {
        var session = _session!;
        var name = session.Content!.Outfits.Jobs.TryGetValue(job, out var info) ? session.Content.Strings.Get(info.NameKey) : job;
        var note = new DockPanel { Margin = new Thickness(4, 3) };
        var set = new Button { Classes = { "small" }, Content = "Set High", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        ToolTip.SetTip(set, "Make this the job the lobby shows for the character. Another High job moves to Medium.");
        set.Click += (_, _) => Apply(s => s.SetJobPriority(job, "High"));
        DockPanel.SetDock(set, Dock.Right);
        note.Children.Add(set);
        note.Children.Add(new TextBlock { Text = $"{name} is set to Never on the Jobs tab", Classes = { "hint" }, TextWrapping = TextWrapping.Wrap });
        AddWide(note);
    }
}
