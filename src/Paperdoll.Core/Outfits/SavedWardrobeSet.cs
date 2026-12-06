namespace Paperdoll.Core.Outfits;

/// <summary>
/// An outfit the user saved from the wardrobe: <paramref name="Slots"/> maps each slot to the
/// worn item (null for nothing worn there). Kept in Paperdoll's own settings, never in a
/// character file. <paramref name="ForkId"/> is the fork it was saved in (null when not known).
/// </summary>
public sealed record SavedWardrobeSet(string Name, string? ForkId, Dictionary<string, string?> Slots);
