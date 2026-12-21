using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

/// <summary>
/// The colours the character has now, offered under every set of colour sliders, and the palettes
/// the user saved (kept in Paperdoll's own settings, never in a character file).
/// </summary>
public partial class MainWindow
{
    /// <summary>The most colours a saved palette holds.</summary>
    internal const int MaxPaletteColors = 32;

    // Told when the saved palettes change, so every Palettes part on screen shows them as they are.
    private event Action? ColorPalettesChanged;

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

    // The saved palettes with a name and at least one colour, as the settings file may hold them.
    private List<SavedColorPalette> SavedPalettes() =>
        (_settings.ColorPalettes ?? []).Where(p => p is { Name.Length: > 0 }).Select(p => p with { Colors = p.Colors ?? [] }).ToList();

    private static List<Rgba> PaletteColors(SavedColorPalette palette) =>
        palette.Colors.Select(c => Rgba.TryParse(c, out var color) ? (Rgba?)color : null).OfType<Rgba>().ToList();

    private SavedColorPalette? PaletteNamed(string name) =>
        SavedPalettes().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// Keeps the colours the character has under the name, in the settings: a palette of that name
    /// is replaced. False when there is no character or it has no colours.
    /// </summary>
    internal bool SaveColorPalette(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || _session?.Look == null)
            return false;
        var colors = _session.ColorsInUse().Take(MaxPaletteColors).Select(c => c.Color.ToHex()[..7]).ToList();
        if (colors.Count == 0)
            return false;
        var palettes = SavedPalettes();
        var at = palettes.FindIndex(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
        var palette = new SavedColorPalette(name, colors);
        if (at >= 0)
            palettes[at] = palette;
        else
            palettes.Add(palette);
        _settings = _settings with { ColorPalettes = palettes };
        SaveSettings();
        ColorPalettesChanged?.Invoke();
        SetStatus($"Saved the colours as the palette '{name}'.");
        return true;
    }

    internal void RemoveColorPalette(string name)
    {
        var palettes = SavedPalettes();
        if (palettes.RemoveAll(p => p.Name == name) == 0)
            return;
        _settings = _settings with { ColorPalettes = palettes };
        SaveSettings();
        ColorPalettesChanged?.Invoke();
        SetStatus($"Removed the palette '{name}'.");
    }

    /// <summary>
    /// The Palettes part under a set of colour sliders: a button that opens the saved palettes and
    /// the way to save the character's colours as another. A swatch of a palette is the sliders' colour once clicked.
    /// </summary>
    private Control PalettesControl(ColorSliders sliders)
    {
        var button = new Button { Classes = { "small" }, Content = "Palettes...", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
        ToolTip.SetTip(button, "Saved palettes: click a colour to use it, or keep this character's colours under a name");
        var content = new StackPanel { Spacing = 3, IsVisible = false, Margin = new Thickness(0, 2, 0, 0) };
        var save = new StackPanel { Spacing = 3 };
        var list = new StackPanel { Spacing = 3 };
        content.Children.Add(list);
        content.Children.Add(save);
        var root = new StackPanel { Spacing = 0 };
        root.Children.Add(button);
        root.Children.Add(content);

        void Show()
        {
            ShowSavedPalettes(list, sliders);
            ShowPaletteSave(save, null, false);
        }
        void Changed()
        {
            if (content.IsVisible)
                Show();
        }
        button.Click += (_, _) =>
        {
            content.IsVisible = !content.IsVisible;
            if (content.IsVisible)
                Show();
        };
        // Each part on screen follows the palettes while it is shown, and lets go once it is not.
        root.AttachedToVisualTree += (_, _) => ColorPalettesChanged += Changed;
        root.DetachedFromVisualTree += (_, _) => ColorPalettesChanged -= Changed;
        return root;
    }

    private void ShowSavedPalettes(StackPanel host, ColorSliders sliders)
    {
        host.Children.Clear();
        var palettes = SavedPalettes();
        if (palettes.Count == 0)
        {
            host.Children.Add(new TextBlock { Text = "No saved palettes yet.", Classes = { "hint" }, FontSize = 11 });
            return;
        }
        foreach (var palette in palettes)
        {
            var head = new DockPanel { LastChildFill = true };
            var remove = new Button { Classes = { "small" }, Content = "Delete", Margin = new Thickness(4, 0, 0, 0) };
            ToolTip.SetTip(remove, $"Delete the saved palette '{palette.Name}'");
            var name = palette.Name;
            remove.Click += (_, _) => RemoveColorPalette(name);
            DockPanel.SetDock(remove, Dock.Right);
            head.Children.Add(remove);
            head.Children.Add(new TextBlock
            {
                Text = $"{palette.Name} ({palette.Colors.Count})",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var chips = new WrapPanel();
            foreach (var color in PaletteColors(palette))
            {
                var chip = new Button
                {
                    Width = 16,
                    Height = 16,
                    MinHeight = 0,
                    Padding = new Thickness(0),
                    Margin = new Thickness(1),
                    Background = Controls.ColorPicker.Brush(color.WithAlpha(1)),
                    CornerRadius = new CornerRadius(0),
                };
                ToolTip.SetTip(chip, $"{palette.Name} {color.ToHex()[..7]}");
                var taken = color;
                chip.Click += (_, _) => sliders.Take(taken);
                chips.Children.Add(chip);
            }
            host.Children.Add(head);
            host.Children.Add(chips);
        }
    }

    // Save character colours..., or the name asked for, or the question when the name is in use.
    private void ShowPaletteSave(StackPanel host, string? naming, bool overwrite)
    {
        host.Children.Clear();
        if (naming == null)
        {
            var ask = new Button
            {
                Classes = { "small" },
                Content = "Save character colours...",
                HorizontalAlignment = HorizontalAlignment.Left,
                IsEnabled = _session?.Look != null && _session.ColorsInUse().Count > 0,
            };
            ToolTip.SetTip(ask, "Keep the colours this character has under a name, to take from again on any character");
            ask.Click += (_, _) => ShowPaletteSave(host, "", false);
            host.Children.Add(ask);
            return;
        }
        var name = new TextBox { Text = naming, PlaceholderText = "Name for this palette", MinHeight = 20, MaxLength = 60 };
        var ok = new Button { Classes = { "small", "primary" }, Content = overwrite ? "Replace" : "Save" };
        var cancel = new Button { Classes = { "small" }, Content = "Cancel" };
        void Confirm()
        {
            var text = name.Text?.Trim() ?? "";
            if (text.Length == 0)
                return;
            // A name in use is asked about before it is replaced.
            if (!overwrite && PaletteNamed(text) != null)
                ShowPaletteSave(host, text, overwrite: true);
            else if (!SaveColorPalette(text))
                ShowPaletteSave(host, null, false);
        }
        ok.Click += (_, _) => Confirm();
        cancel.Click += (_, _) => ShowPaletteSave(host, null, false);
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Confirm();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                ShowPaletteSave(host, null, false);
                e.Handled = true;
            }
        };
        if (overwrite)
        {
            host.Children.Add(new TextBlock { Text = $"A palette named '{naming}' exists. Replace it with this character's colours?", TextWrapping = TextWrapping.Wrap, Classes = { "warning" }, FontSize = 11 });
            name.IsReadOnly = true;
        }
        var line = new DockPanel { LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(4, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Right);
        line.Children.Add(buttons);
        line.Children.Add(name);
        host.Children.Add(line);
        if (!overwrite)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => name.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
    }
}
