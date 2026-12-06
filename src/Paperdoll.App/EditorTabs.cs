using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;

namespace Paperdoll.App;

/// <summary>The tabs of the editor, in the order of the lobby's character screen.</summary>
public enum EditorTab { Appearance, Jobs, Antags, Traits, Markings, Loadout, Wardrobe, Allergies, Cybernetics, IcInfo, OocInfo, Records, Description, Credits, Messages, Source }

/// <summary>Which tabs a loaded fork shows, and how each is laid out.</summary>
public static class EditorTabs
{
    public static string Title(EditorTab tab) => tab switch
    {
        EditorTab.IcInfo => "IC Info",
        EditorTab.OocInfo => "OOC Info",
        _ => tab.ToString(),
    };

    /// <summary>Tabs that are not about the character: the credits, the messages and the source.</summary>
    public static bool IsUtility(EditorTab tab) => tab is EditorTab.Credits or EditorTab.Messages or EditorTab.Source;

    /// <summary>Tabs with many items, which get a list on the left.</summary>
    public static bool HasSideList(EditorTab tab) =>
        tab is EditorTab.Traits or EditorTab.Markings or EditorTab.Loadout or EditorTab.Wardrobe or EditorTab.Records;

    /// <summary>
    /// The tabs the session's fork has, in strip order; Source only with technical details on.
    /// The session must have a fork loaded. With <paramref name="wardrobeOpen"/> (the window's own state,
    /// not the session's dress-up) the Wardrobe takes the place of the character's tabs.
    /// </summary>
    public static IReadOnlyList<EditorTab> Visible(EditorSession session, bool technical, bool wardrobeOpen)
    {
        var fork = session.Fork ?? throw new InvalidOperationException("No fork is loaded.");
        var content = session.Content ?? throw new InvalidOperationException("No fork is loaded.");
        // Wardrobe open: it takes the place of the character's tabs. The credits stay in reach,
        // as they list the sprites of what is tried on. Whether the preview wears what was tried
        // on (session.DressUpShown) is a separate choice, kept when the Wardrobe is closed.
        if (wardrobeOpen && session.DressedJob() != null)
            return [EditorTab.Wardrobe, .. Enum.GetValues<EditorTab>().Where(tab => IsUtility(tab) && (technical || tab != EditorTab.Source))];
        return Enum.GetValues<EditorTab>().Where(tab => (technical || tab != EditorTab.Source) && Shows(session, fork, content, tab)).ToList();
    }

    private static bool Shows(EditorSession session, ForkInfo fork, ForkContent content, EditorTab tab) => tab switch
    {
        EditorTab.Antags => content.Outfits.Antags.Values.Any(a => a.SetPreference),
        EditorTab.Traits => content.Traits.Traits.Count > 0,
        EditorTab.Loadout => session.DressedJob() != null,
        // Dress-up tries clothing on over the job's outfit, so it goes with the Loadout tab.
        EditorTab.Wardrobe => false,
        EditorTab.Allergies => fork.Extras.HasFlag(ProfileExtras.Allergies),
        EditorTab.Cybernetics => fork.Extras.HasFlag(ProfileExtras.Cybernetics),
        EditorTab.IcInfo => fork.Extras.HasFlag(ProfileExtras.IcInfo),
        EditorTab.OocInfo => fork.Extras.HasFlag(ProfileExtras.OocInfo),
        EditorTab.Records => fork.Extras.HasFlag(ProfileExtras.Records),
        // Starlight's IC Info holds the description.
        EditorTab.Description => !fork.Extras.HasFlag(ProfileExtras.IcInfo),
        _ => true,
    };
}
