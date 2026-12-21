using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

/// <summary>
/// Changes one colour of the character to another wherever it is used: pick the colour from those
/// the character has, the colour to put in its place, and where to look. It changes nothing itself:
/// Replace hands the choice to the window that opened it and closes.
/// </summary>
public partial class ReplaceColorWindow : Window
{
    private readonly EditorSession? _session;
    private readonly Action<Rgba, Rgba, ReplaceColorScope>? _replace;
    private readonly ColorSliders? _target;
    private IReadOnlyList<(Rgba Color, int Uses, ReplaceColorScope Scopes)> _inUse = [];
    private Rgba? _from;
    private Rgba _to = Rgba.White;
    // The target is the colour the user chose, so another colour to replace no longer moves it.
    private bool _targetChosen;
    private bool _reading;

    public ReplaceColorWindow() => InitializeComponent();

    /// <param name="describe">Names a colour in the fork's words, or gives null.</param>
    /// <param name="replace">Told the choice when Replace is pressed; the window closes after it.</param>
    /// <param name="palettes">The saved palettes' part for the sliders, or null for none.</param>
    public ReplaceColorWindow(EditorSession session, Func<Rgba, string?> describe, Action<Rgba, Rgba, ReplaceColorScope> replace,
        Func<ColorSliders, Control>? palettes = null) : this()
    {
        _session = session;
        _replace = replace;
        _inUse = session.ColorsInUse();

        _reading = true;
        InUseList.ItemsSource = _inUse.Select(Row).ToList();
        _from = _inUse.Count > 0 ? _inUse[0].Color : null;
        _to = _from ?? Rgba.White;
        _target = new ColorSliders(_to, (color, _) =>
        {
            _to = color;
            _targetChosen = true;
            Update();
        }, describe, palettes: palettes) { Margin = new Thickness(0) };
        TargetHost.Content = _target;
        // The most used colour is the first guess.
        InUseList.SelectedIndex = _inUse.Count > 0 ? 0 : -1;
        _reading = false;

        Update();
        Closed += (_, _) =>
        {
            // The list and the sliders let go of the window's parts.
            InUseList.ItemsSource = null;
            TargetHost.Content = null;
        };
    }

    /// <summary>The colour to replace, as chosen, or null when the character has none.</summary>
    public Rgba? From => _from;

    /// <summary>The colour to put in its place.</summary>
    public Rgba To => _to;

    /// <summary>The sliders of the colour to replace with.</summary>
    public ColorSliders? Target => _target;

    public ReplaceColorScope Scope =>
        (SkinBox.IsChecked == true ? ReplaceColorScope.Skin : 0)
        | (EyesBox.IsChecked == true ? ReplaceColorScope.Eyes : 0)
        | (HairBox.IsChecked == true ? ReplaceColorScope.Hair : 0)
        | (MarkingsBox.IsChecked == true ? ReplaceColorScope.Markings : 0);

    private static string Hex(Rgba color) => color.ToHex()[..7];

    private static string Words(ReplaceColorScope scopes) =>
        scopes == ReplaceColorScope.All ? "Everything" : string.Join(", ", Enum.GetValues<ReplaceColorScope>()
            .Where(s => s is not (ReplaceColorScope.None or ReplaceColorScope.All) && scopes.HasFlag(s)).Select(s => s.ToString()));

    // One colour of the list: its swatch, hex, how many fields have it and what they are.
    private static Control Row((Rgba Color, int Uses, ReplaceColorScope Scopes) item)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("18,64,34,*"), Height = 18 };
        var swatch = new Border
        {
            Width = 12,
            Height = 12,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Background = ColorPicker.Brush(item.Color),
            BorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#8D97A3")),
            BorderThickness = new Thickness(1),
        };
        var hex = new TextBlock { Text = Hex(item.Color), Classes = { "mono" }, VerticalAlignment = VerticalAlignment.Center };
        var uses = new TextBlock { Text = "×" + item.Uses, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
        var scopes = new TextBlock { Text = Words(item.Scopes), Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        Grid.SetColumn(hex, 1);
        Grid.SetColumn(uses, 2);
        Grid.SetColumn(scopes, 3);
        foreach (var part in new Control[] { swatch, hex, uses, scopes })
            grid.Children.Add(part);
        ToolTip.SetTip(grid, $"{Hex(item.Color)}: {item.Uses} {(item.Uses == 1 ? "field" : "fields")} ({Words(item.Scopes)})");
        return grid;
    }

    private void OnFromPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_reading || InUseList.SelectedIndex < 0 || InUseList.SelectedIndex >= _inUse.Count)
            return;
        _from = _inUse[InUseList.SelectedIndex].Color;
        // Until a colour is chosen to replace with, the target follows, so it shows as the same colour.
        if (!_targetChosen)
        {
            _to = _from.Value;
            _target?.SetColor(_to);
        }
        Update();
    }

    private void OnScopeChanged(object? sender, RoutedEventArgs e)
    {
        if (!_reading)
            Update();
    }

    // The summary line and Replace, from what is chosen.
    private void Update()
    {
        if (_session == null)
            return;
        var count = _from is { } from ? _session.CountColorUses(from, Scope) : 0;
        var same = _from is { } f && Hex(f) == Hex(_to);
        SummaryText.Text = _from == null ? "This character has no colours to replace."
            : same ? "Choose a different colour to replace it with."
            : count == 0 ? "No matching colours in the selected scope."
            : $"Will update {count} colour {(count == 1 ? "entry" : "entries")}.";
        ReplaceButton.IsEnabled = count > 0 && !same;
    }

    private void OnReplace(object? sender, RoutedEventArgs e)
    {
        // A hex or number being typed counts, as leaving its box would.
        _target?.CommitTyping();
        Update();
        if (!ReplaceButton.IsEnabled || _from is not { } from)
            return;
        _replace?.Invoke(from, _to, Scope);
        Close(true);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
