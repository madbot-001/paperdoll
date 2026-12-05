using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

/// <summary>What a marking's page has beyond its details: its colours, and Up, Down and Remove in the caption.</summary>
public partial class MainWindow
{
    private void ClearPageActions()
    {
        PageActions.Children.Clear();
        PageActions.IsVisible = false;
        ArrangeCaption();
    }

    // The path below the title in a narrow caption, so that what is done to the part keeps its room.
    private void OnPageCaptionResized(object? sender, SizeChangedEventArgs e) => ArrangeCaption();

    private void ArrangeCaption()
    {
        var below = PageActions.IsVisible && PageCaption.Bounds.Width < 560;
        Grid.SetRow(Breadcrumbs, below ? 1 : 0);
        Grid.SetColumn(Breadcrumbs, below ? 0 : 1);
        Grid.SetColumnSpan(Breadcrumbs, below ? 3 : 1);
        PageCaptionGrid.RowDefinitions = below ? [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)] : [];
    }

    // Up, Down and Remove sit in the page's caption, which never scrolls away.
    private void ShowMarkingActions(OrganInfo organ, string layer, int index)
    {
        var count = Applied(_session!.Look!, organ.Category, layer).Count;
        var up = ActionButton("Up", index > 0, () => { _selected = _selected with { Index = index - 1 }; Apply(s => s.MoveMarking(organ.Category, layer, index, -1)); },
            "Draw it over the marking above it in this layer");
        var down = ActionButton("Down", index < count - 1, () => { _selected = _selected with { Index = index + 1 }; Apply(s => s.MoveMarking(organ.Category, layer, index, 1)); },
            "Draw it under the marking below it in this layer");
        var remove = ActionButton("Remove", true, () => { _selected = _selected.Parent!; Apply(s => s.RemoveMarking(organ.Category, layer, index)); },
            "Take this marking off the character");
        PageActions.Children.Clear();
        PageActions.Children.Add(up);
        PageActions.Children.Add(down);
        PageActions.Children.Add(remove);
        PageActions.IsVisible = true;
        ArrangeCaption();
    }

    // Sliders for each colour the marking has that is its own; a sprite linked to another's
    // colour has none, as in the lobby.
    private void AddMarkingColours(OrganInfo organ, string layer, int index, MarkingEntry entry, MarkingInfo marking)
    {
        for (var c = 0; c < entry.Colors.Count; c++)
        {
            if (marking.IsColorLinked(c))
                continue;
            var colorIndex = c;
            var label = c < marking.Sprites.Count ? marking.Sprites[c].State ?? $"Sprite {c + 1}" : $"Sprite {c + 1}";
            var sliders = ColorBlock($"marking/{organ.Category}/{layer}/{index}/{colorIndex}", entry.Colors[c],
                color => s => s.SetMarkingColor(organ.Category, layer, index, colorIndex, color),
                look => Applied(look, organ.Category, layer)[index].Colors[colorIndex]);
            if (c == 0 && HairGlowingKey(organ.Category) is { } glowKey && GlowingBox(glowKey) is { } glow)
            {
                var stack = new StackPanel();
                stack.Children.Add(sliders);
                stack.Children.Add(glow);
                AddRow(label, stack);
            }
            else
                AddRow(label, sliders);
        }
    }
}
