using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Paperdoll.Core.Characters;

namespace Paperdoll.App;

/// <summary>Hair and facial hair on the Appearance page, for the species that take them.</summary>
public partial class MainWindow
{
    private void AddHairSection(Core.Editing.EditorSession session, SpeciesInfo species)
    {
        var layers = HairLayers(species).ToList();
        if (layers.Count == 0)
            return;
        AddCategory("Hair");
        foreach (var (organ, layer) in layers)
        {
            var entry = Applied(session.Look!, organ.Category, layer).FirstOrDefault();
            var marking = entry != null ? session.Content!.Characters.Markings.GetValueOrDefault(entry.Id) : null;

            var picture = new Border { Width = 32, Height = 32, Margin = new Thickness(2, 1, 6, 1), BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(entry == null ? 1 : 0) };
            if (entry != null && InspectorMarkingPicture(organ.Category, layer, entry.Id, 32) is { } image)
                picture.Child = Crisp(new Image { Source = image });

            var name = new TextBlock
            {
                Text = entry != null ? session.MarkingName(entry.Id) : "None",
                Opacity = entry != null ? 1 : 0.65,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var pick = new Button { Classes = { "small" }, Content = layer == "Hair" ? "Pick hairstyle..." : "Choose...", Margin = new Thickness(0, 0, 2, 0) };
            ToolTip.SetTip(pick, $"Open Markings on {Words(layer).ToLowerInvariant()}");
            var target = new Node(NodeKind.Layer, organ.Category, layer);
            pick.Click += (_, _) => Select(target);

            var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 2 };
            if (entry != null && marking != null)
            {
                var colorIndex = Enumerable.Range(0, entry.Colors.Count).FirstOrDefault(i => !marking.IsColorLinked(i));
                if (colorIndex < entry.Colors.Count && !marking.IsColorLinked(colorIndex))
                    actions.Children.Add(ColorField(entry.Colors[colorIndex], color => Apply(s => s.SetMarkingColor(organ.Category, layer, 0, colorIndex, color)), compact: true,
                        key: $"marking/{organ.Category}/{layer}/0/{colorIndex}"));
            }
            actions.Children.Add(pick);

            var details = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            details.Children.Add(name);
            details.Children.Add(actions);
            var row = new DockPanel();
            DockPanel.SetDock(picture, Dock.Left);
            row.Children.Add(picture);
            row.Children.Add(details);
            AddRow(Words(layer), row);
        }
    }
}
