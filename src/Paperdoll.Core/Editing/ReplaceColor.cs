namespace Paperdoll.Core.Editing;

/// <summary>Which parts of a character Replace colour looks at.</summary>
[Flags]
public enum ReplaceColorScope
{
    None = 0,
    Skin = 1,
    Eyes = 2,

    /// <summary>Hair and facial hair, on either appearance model.</summary>
    Hair = 4,

    /// <summary>Every other marking.</summary>
    Markings = 8,
    All = Skin | Eyes | Hair | Markings,
}

/// <summary>
/// Colours kept under a name, as <c>#RRGGBB</c> text. They live in Paperdoll's settings and are
/// never written to a character file.
/// </summary>
public sealed record SavedColorPalette(string Name, List<string> Colors);
