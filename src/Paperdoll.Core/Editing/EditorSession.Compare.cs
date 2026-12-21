using Paperdoll.Core.Forks;
using Paperdoll.Core.Outfits;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.Core.Editing;

/// <summary>
/// A character fitted to another downloaded fork, to look at: the session's own fork and
/// character are not changed by making one. Holds nothing that needs disposing.
/// </summary>
public sealed record ForkPreview(ForkInfo Fork, ForkContent Content, PaperdollRenderer Renderer, MemoryTextures Textures, CharacterFile File,
    CharacterLook Look, IReadOnlyList<RuleFix> Fixes);

/// <summary>Reading other versions of the open character for the Compare window, without changing it.</summary>
public sealed partial class EditorSession
{
    /// <summary>
    /// A character's text as written, with its look read by the loaded fork's catalogue: what the
    /// comparison lists. The game's rules are not applied.
    /// </summary>
    public (CharacterFile File, CharacterLook Look) ReadAsWritten(string yaml)
    {
        var file = CharacterFile.Parse(yaml);
        return (file, file.ReadLook(RequireContent().Characters));
    }

    /// <summary>A copy of a character's text fitted to the loaded fork, for its picture. The session is not changed.</summary>
    public (CharacterFile File, CharacterLook Look) CheckedCopy(string yaml)
    {
        var file = CharacterFile.Parse(yaml);
        var (_, look) = Checked(file, RequireContent(), Fork!);
        return (file, look);
    }

    /// <summary>
    /// Fits a character's text to another fork that is already downloaded, as switching to it
    /// would, and reads that fork for its picture. Nothing is downloaded: a fork that is not in
    /// the store is refused. The session keeps its fork, character, undo history and working copy.
    /// It may run away from the window's thread, as <see cref="PrepareForkAsync"/> does.
    /// </summary>
    public async Task<ForkPreview> PreviewOnForkAsync(ForkInfo target, string yaml, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (target.Id == Fork?.Id)
            throw new InvalidOperationException($"{target.Name} is the fork already loaded.");
        if (await Store.CommitOfAsync(target.Id, ct) == null)
            throw new InvalidOperationException($"{target.Name} is not downloaded. Download it from Fork > Forks... first.");
        var load = await PrepareForkAsync(target, update: false, yaml, progress, ct);
        return new ForkPreview(load.Fork, load.Content, load.Renderer, load.Textures, load.File, load.Look, load.Fixes);
    }

    /// <summary>The open character facing south, dressed for its job, as the comparison shows it. The caller disposes it.</summary>
    public SKBitmap RenderForCompare(CharacterFile file, CharacterLook look) =>
        RenderDressed(RequireContent(), Renderer!, Fork!, file, look);

    /// <summary>A character on another fork facing south, dressed for its job. The caller disposes it.</summary>
    public static SKBitmap RenderForCompare(ForkPreview preview) =>
        RenderDressed(preview.Content, preview.Renderer, preview.Fork, preview.File, preview.Look);

    // Dressed as the lobby would first show it: its High job, else the fork's fallback, else the
    // first job; a job drawn as another body (a borg) is passed over.
    private static SKBitmap RenderDressed(ForkContent content, PaperdollRenderer renderer, ForkInfo fork, CharacterFile file, CharacterLook look)
    {
        var outfits = content.Outfits;
        var job = new[] { file.HighPriorityJob, fork.FallbackJob }
            .FirstOrDefault(j => j != null && outfits.Jobs.TryGetValue(j, out var info) && info.PreviewEntity == null)
            ?? outfits.SelectableJobs().FirstOrDefault(j => j.PreviewEntity == null)?.Id;
        var outfit = job == null ? null
            : outfits.OutfitFor(job, outfits.LoadoutFor(job, look.Species, file.Loadouts.GetValueOrDefault(OutfitCatalog.RoleFor(job))));
        return renderer.Render(look, Direction.South, outfit);
    }
}
