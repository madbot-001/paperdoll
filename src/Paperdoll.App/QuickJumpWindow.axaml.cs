using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Paperdoll.App;

/// <summary>The kind of target offered in the quick-jump palette, in tie-break priority order.</summary>
public enum QuickJumpKind
{
    Tab,
    Action,
    WardrobeSet,
    ColorPalette,
    Species,
    Job,
    Trait,
    Marking,
    WardrobeItem,
}

/// <summary>One target offered in the quick-jump palette.</summary>
public sealed record QuickJumpItem(
    string Title,
    string Subtitle,
    QuickJumpKind Kind,
    Action Execute,
    string? SearchId = null,
    int MinQueryLength = 0)
{
    /// <summary>Short badge shown on the right of the row.</summary>
    public string KindLabel => Kind switch
    {
        QuickJumpKind.Tab => "Tab",
        QuickJumpKind.Action => "Action",
        QuickJumpKind.WardrobeSet => "Set",
        QuickJumpKind.ColorPalette => "Palette",
        QuickJumpKind.Species => "Species",
        QuickJumpKind.Job => "Job",
        QuickJumpKind.Trait => "Trait",
        QuickJumpKind.Marking => "Marking",
        QuickJumpKind.WardrobeItem => "Wardrobe",
        _ => Kind.ToString(),
    };

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);
}

/// <summary>Filters and ranks quick-jump targets for a typed query.</summary>
public static class QuickJumpMatcher
{
    public const int DefaultMaxResults = 60;

    /// <summary>
    /// Returns the best matching targets for <paramref name="query"/>, capped at <paramref name="maxResults"/>.
    /// An empty query keeps only targets with <see cref="QuickJumpItem.MinQueryLength"/> equal to 0, in source order.
    /// </summary>
    public static IReadOnlyList<QuickJumpItem> Match(
        IEnumerable<QuickJumpItem> items,
        string? query,
        int maxResults = DefaultMaxResults)
    {
        var trimmed = query?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            return items
                .Where(i => i.MinQueryLength == 0)
                .Take(maxResults)
                .ToList();
        }

        string[]? tokens = null;
        if (trimmed.Contains(' '))
            tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var ranked = new List<(QuickJumpItem Item, int Tier, int Index)>();
        var index = 0;
        foreach (var item in items)
        {
            if (trimmed.Length < item.MinQueryLength)
            {
                index++;
                continue;
            }

            var tier = Score(item, trimmed, tokens);
            if (tier >= 0)
                ranked.Add((item, tier, index));
            index++;
        }

        ranked.Sort((a, b) =>
        {
            var cmp = a.Tier.CompareTo(b.Tier);
            if (cmp != 0)
                return cmp;
            cmp = ((int)a.Item.Kind).CompareTo((int)b.Item.Kind);
            if (cmp != 0)
                return cmp;
            cmp = a.Item.Title.Length.CompareTo(b.Item.Title.Length);
            if (cmp != 0)
                return cmp;
            cmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.Item.Title, b.Item.Title);
            if (cmp != 0)
                return cmp;
            return a.Index.CompareTo(b.Index);
        });

        var count = Math.Min(ranked.Count, maxResults);
        var result = new List<QuickJumpItem>(count);
        for (var i = 0; i < count; i++)
            result.Add(ranked[i].Item);
        return result;
    }

    /// <summary>
    /// Scores how well <paramref name="item"/> matches <paramref name="query"/>. Lower is better; -1 means no match.
    /// Tiers: exact title (0) &lt; title prefix (1) &lt; title word-start (2) &lt; title substring (3)
    /// &lt; id prefix (4) &lt; id word-start (5) &lt; id substring (6) &lt; subtitle or multi-word match (7).
    /// </summary>
    public static int Score(QuickJumpItem item, string query, string[]? tokens = null)
    {
        var title = item.Title;
        if (title.Equals(query, StringComparison.OrdinalIgnoreCase))
            return 0;
        if (title.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            return 1;
        if (IsWordStartMatch(title, query))
            return 2;
        if (title.Contains(query, StringComparison.OrdinalIgnoreCase))
            return 3;

        if (!string.IsNullOrEmpty(item.SearchId))
        {
            if (item.SearchId.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                return 4;
            if (IsWordStartMatch(item.SearchId, query))
                return 5;
            if (item.SearchId.Contains(query, StringComparison.OrdinalIgnoreCase))
                return 6;
        }

        if (query.Length >= 2)
        {
            if (tokens is { Length: > 1 })
            {
                var allMatch = true;
                foreach (var token in tokens)
                {
                    if (!MatchesAnyField(item, token))
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (allMatch)
                    return 7;
            }
            else if (item.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return 7;
            }
        }

        return -1;
    }

    private static bool MatchesAnyField(QuickJumpItem item, string token) =>
        item.Title.Contains(token, StringComparison.OrdinalIgnoreCase)
        || item.Subtitle.Contains(token, StringComparison.OrdinalIgnoreCase)
        || item.KindLabel.Contains(token, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrEmpty(item.SearchId) && item.SearchId.Contains(token, StringComparison.OrdinalIgnoreCase));

    internal static bool IsWordStartMatch(string text, string query)
    {
        if (query.Length == 0 || text.Length < query.Length)
            return false;
        var pos = 0;
        while ((pos = text.IndexOf(query, pos, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if (pos == 0 || IsWordBoundary(text, pos))
                return true;
            pos++;
        }
        return false;
    }

    private static bool IsWordBoundary(string text, int index)
    {
        var prev = text[index - 1];
        if (!char.IsLetterOrDigit(prev))
            return true;
        return char.IsLower(prev) && char.IsUpper(text[index]);
    }
}

/// <summary>
/// Compact keyboard-driven palette (Ctrl+K) to jump directly to tabs, actions, species, jobs,
/// traits, markings, saved sets, colour palettes, or wardrobe items.
/// </summary>
public partial class QuickJumpWindow : Window
{
    private readonly IReadOnlyList<QuickJumpItem> _baseItems = [];
    private readonly Func<IReadOnlyList<QuickJumpItem>>? _lazyItems;
    private readonly Action<QuickJumpItem>? _onChosen;
    private IReadOnlyList<QuickJumpItem>? _extraItems;
    private IReadOnlyList<QuickJumpItem> _shown = [];

    public QuickJumpWindow()
    {
        InitializeComponent();
        QueryBox.TextChanged += (_, _) => RefreshResults();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            QueryBox.Focus();
            QueryBox.SelectAll();
        };
        Closed += (_, _) => ResultsList.ItemsSource = null;
    }

    /// <param name="items">Targets available immediately on open or with a 1-character query.</param>
    /// <param name="lazyItems">Optional larger catalog (such as wardrobe items) loaded once when the query reaches 2 characters.</param>
    /// <param name="onChosen">Optional callback invoked after the window closes with a chosen item.</param>
    public QuickJumpWindow(
        IReadOnlyList<QuickJumpItem> items,
        Func<IReadOnlyList<QuickJumpItem>>? lazyItems = null,
        Action<QuickJumpItem>? onChosen = null) : this()
    {
        _baseItems = items;
        _lazyItems = lazyItems;
        _onChosen = onChosen;
        RefreshResults();
    }

    /// <summary>The matches currently shown in the list.</summary>
    public IReadOnlyList<QuickJumpItem> ShownItems => _shown;

    /// <summary>The item chosen when the dialog confirmed, or null if cancelled.</summary>
    public QuickJumpItem? ChosenItem { get; private set; }

    private void RefreshResults()
    {
        var query = QueryBox.Text?.Trim() ?? "";
        IEnumerable<QuickJumpItem> source = _baseItems;
        if (query.Length >= 2 && _lazyItems != null)
        {
            _extraItems ??= _lazyItems();
            if (_extraItems.Count > 0)
                source = _baseItems.Concat(_extraItems);
        }

        _shown = QuickJumpMatcher.Match(source, query, QuickJumpMatcher.DefaultMaxResults);
        ResultsList.ItemsSource = _shown;
        ResultsList.SelectedIndex = _shown.Count > 0 ? 0 : -1;
        EmptyText.IsVisible = _shown.Count == 0;
        CountText.Text = _shown.Count switch
        {
            0 => "No matches",
            1 => "1 match",
            QuickJumpMatcher.DefaultMaxResults when query.Length > 0 => $"Top {QuickJumpMatcher.DefaultMaxResults} matches",
            var n => $"{n} matches",
        };
    }

    private void MoveSelection(int delta)
    {
        if (_shown.Count == 0)
            return;
        var current = ResultsList.SelectedIndex;
        var next = current < 0
            ? (delta > 0 ? 0 : _shown.Count - 1)
            : Math.Clamp(current + delta, 0, _shown.Count - 1);
        ResultsList.SelectedIndex = next;
        if (next >= 0 && next < _shown.Count)
            ResultsList.ScrollIntoView(_shown[next]);
    }

    private void Confirm()
    {
        if (ResultsList.SelectedItem is not QuickJumpItem item)
            return;
        ChosenItem = item;
        Close(item);
        _onChosen?.Invoke(item);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close(null);
                break;
            case Key.Enter:
                e.Handled = true;
                Confirm();
                break;
            case Key.Down:
                e.Handled = true;
                MoveSelection(1);
                break;
            case Key.Up:
                e.Handled = true;
                MoveSelection(-1);
                break;
            case Key.PageDown:
                e.Handled = true;
                MoveSelection(8);
                break;
            case Key.PageUp:
                e.Handled = true;
                MoveSelection(-8);
                break;
        }
    }

    private void OnResultsDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<ScrollBar>() != null)
            return;
        Confirm();
    }
}
