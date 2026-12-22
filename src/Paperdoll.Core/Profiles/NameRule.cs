using System.Text.RegularExpressions;

namespace Paperdoll.Core.Profiles;

/// <summary>
/// Which characters a fork allows in names (with the game's default <c>ic.restricted_names</c>
/// on); others are removed.
/// </summary>
public sealed class NameRule(string description, Regex disallowed)
{
    public string Description { get; } = description;
    private Regex Disallowed { get; } = disallowed;

    public static readonly NameRule Upstream = new(
        "A-Z, a-z, 0-9, space, ' and -",
        new Regex(@"[^A-Za-z0-9 '\-]"));

    /// <summary>
    /// Delta-V and forks like it: also accented Latin letters (Latin-1 and Latin Extended-A),
    /// full stops and commas.
    /// </summary>
    public static readonly NameRule AccentedLatin = new(
        "A-Z, a-z, 0-9, accented Latin letters, space, ', ., , and -",
        new Regex(@"[^0-9A-Za-zÀ-ÖØ-öø-ÿĀ-ſ '.,\-]"));

    /// <summary>Forks that filter nothing: Monolith, whose filter is commented out, and RatBite, whose <c>ic.restricted_names</c> is off.</summary>
    public static readonly NameRule Any = new("any characters", new Regex(@"(?!)"));

    /// <summary>Frontier: Latin letters, accented ones too, but no digits, apostrophes or full stops.</summary>
    public static readonly NameRule Frontier = new(
        "A-Z, a-z, accented Latin letters, space, , and -",
        new Regex(@"[^A-Za-zÀ-ÖØ-öø-ÿĀ-ſ, \-]"));

    public static readonly NameRule Starlight = new(
        "A-Z, a-z, 0-9, space, ', -, , and #",
        new Regex(@"[^A-Za-z0-9 '\-,#]"));

    /// <summary>Sol's Descendants.</summary>
    public static readonly NameRule Sol = new(
        "A-Z, a-z, 0-9, space, ', - and ,",
        new Regex(@"[^A-Za-z0-9 '\-,]"));

    public static readonly NameRule Omu = new(
        "A-Z, a-z, 0-9, space, ', \", - and ,",
        new Regex(@"[^A-Za-z0-9 '\-,""]"));

    /// <summary>Floof: also accented Latin letters, up to Latin Extended-B.</summary>
    public static readonly NameRule Floof = new(
        "A-Z, a-z, 0-9, accented Latin letters, space, ' and -",
        new Regex(@"[^A-Za-z0-9 '\-À-ÖØ-öø-ɏ]"));

    /// <summary>Triad: Delta-V's, and double quotes.</summary>
    public static readonly NameRule Triad = new(
        "A-Z, a-z, 0-9, accented Latin letters, space, ', \", ., , and -",
        new Regex(@"[^0-9A-Za-zÀ-ÖØ-öø-ÿĀ-ſ ""'.,\-]"));

    /// <summary>Lone Star: whatever an English keyboard types.</summary>
    public static readonly NameRule LoneStar = new(
        "A-Z, a-z, 0-9, space and the symbols on an English keyboard",
        new Regex(@"[^ -~]"));

    public string RemoveDisallowed(string name) => Disallowed.Replace(name, string.Empty);
}
