using Paperdoll.Core.Forks;
using Paperdoll.Core.Outfits;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Store;
using SkiaSharp;

namespace Paperdoll.Core.Editing;

// The pictures of the wardrobe's tiles: only the files a tile draws are fetched, a screenful at a
// time, rather than every picture of every item.
public sealed partial class EditorSession
{
    // The icon rules and the states known per sprite folder, for the fork in use.
    private (ForkContent Content, WardrobeIcons Icons, Dictionary<string, IReadOnlySet<string>?> States, Dictionary<string, HashSet<string>> Listed)? _iconRules;

    private (WardrobeIcons Icons, Dictionary<string, IReadOnlySet<string>?> States) IconRules()
    {
        var content = RequireContent();
        if (_iconRules is not { } rules || rules.Content != content)
        {
            // The PNGs the fork lists in each folder that is not read in yet: state names by folder.
            var listed = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var path in content.WardrobeFiles.Keys.Where(p => p.EndsWith(".png", StringComparison.Ordinal)))
            {
                var slash = path.LastIndexOf('/');
                if (!listed.TryGetValue(path[..slash], out var names))
                    listed[path[..slash]] = names = new HashSet<string>(StringComparer.Ordinal);
                names.Add(path[(slash + 1)..^".png".Length]);
            }
            var states = new Dictionary<string, IReadOnlySet<string>?>(StringComparer.Ordinal);
            _iconRules = rules = (content, new WardrobeIcons(content.Prototypes, rsi => StatesOf(rsi, states, listed)), states, listed);
        }
        return (rules.Icons, rules.States);
    }

    // From the folder's meta.json when it is read in, else from the PNGs the fork lists there.
    private IReadOnlySet<string>? StatesOf(string rsi, Dictionary<string, IReadOnlySet<string>?> known, Dictionary<string, HashSet<string>> listed)
    {
        if (known.TryGetValue(rsi, out var cached))
            return cached;
        IReadOnlySet<string>? states = _textures?.Has($"{rsi}/meta.json") == true && Renderer!.Meta(rsi) is { } meta
            ? meta.States.Keys.ToHashSet(StringComparer.Ordinal)
            : listed.GetValueOrDefault(rsi);
        // Not kept while the folder's files may still come: they would change the answer.
        if (states != null && _textures?.Has($"{rsi}/meta.json") == true)
            known[rsi] = states;
        return states;
    }

    /// <summary>
    /// The layers a wardrobe tile draws for an item: its sprite's own layers whose pictures the fork
    /// has, else its clothing sprite's <c>icon</c> state, else the first <c>equipped-*</c> state.
    /// Empty when the item has no picture the fork holds.
    /// </summary>
    public IReadOnlyList<DrawnLayer> WardrobeIconLayers(string entityId) => IconRules().Icons.Layers(entityId);

    /// <summary>
    /// The picture of an item for a wardrobe tile, or null when its files are not here yet (see
    /// <see cref="MissingWardrobeIcons"/>) or it has none. The caller disposes it.
    /// </summary>
    public SKBitmap? WardrobeIcon(string entityId)
    {
        var layers = WardrobeIconLayers(entityId);
        return layers.Count > 0 && layers.All(l => _textures?.Has($"{l.Sprite.Rsi}/{l.Sprite.State}.png") == true && _textures.Has($"{l.Sprite.Rsi}/meta.json"))
            ? Renderer!.RenderLayers(layers)
            : null;
    }

    /// <summary>
    /// Which of the items still lack the files of their wardrobe picture (nothing is read from the
    /// store, only the listing): those to give to <see cref="FetchWardrobeIconsAsync"/>. Items whose
    /// picture came with the fork, or that have none to fetch, are not named.
    /// </summary>
    public IReadOnlyList<string> MissingWardrobeIcons(IEnumerable<string> entityIds) =>
        entityIds.Distinct(StringComparer.Ordinal).Where(id => MissingIconFiles([id]).Count > 0).ToList();

    /// <summary>The listed files of the items' pictures that are not here yet.</summary>
    private List<StoreEntry> MissingIconFiles(IReadOnlyCollection<string> entityIds)
    {
        var content = RequireContent();
        var icons = IconRules().Icons;
        return entityIds.SelectMany(icons.Files).Distinct(StringComparer.Ordinal)
            .Where(path => content.WardrobeFiles.ContainsKey(path) && _textures?.Has(path) != true)
            .Select(path => content.WardrobeFiles[path])
            .ToList();
    }

    /// <summary>
    /// Downloads the files of the items' pictures (each folder's <c>meta.json</c> and the one PNG a
    /// tile draws, not the item's other pictures) in one request, taking the store's turn as
    /// <see cref="WearAsync"/> does, and returns how many files came. Once it returns, <see cref="WardrobeIcon"/>
    /// has the pictures. Cancelled through <paramref name="ct"/> (a slot, search or view change),
    /// it throws <see cref="OperationCanceledException"/>; stopped by other store work (a fork load or
    /// update) it returns 0 and the items are still missing. A pick's <see cref="WearAsync"/> waits for a
    /// batch under way, so give only the items in view.
    /// </summary>
    public async Task<int> FetchWardrobeIconsAsync(IEnumerable<string> entityIds, CancellationToken ct = default)
    {
        var ids = entityIds.Distinct(StringComparer.Ordinal).ToList();
        var content = RequireContent();
        if (MissingIconFiles(ids).Count == 0)
            return 0;
        var (stopped, fetched) = await FetchWardrobeFilesAsync(content, () => MissingIconFiles(ids), ct);
        return stopped ? 0 : fetched;
    }

    /// <summary>
    /// Fetches listed wardrobe files and reads them in, in one request under the store's turn, as
    /// <see cref="WearAsync"/> does. <paramref name="missing"/> is asked once the turn is held, as
    /// others may have brought some meanwhile. Stopped is true when other store work, or another
    /// fork, ended it.
    /// </summary>
    private async Task<(bool Stopped, int Fetched)> FetchWardrobeFilesAsync(ForkContent content, Func<IReadOnlyList<StoreEntry>> missing, CancellationToken ct)
    {
        var otherWork = _downloads.Token;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, otherWork);
        try
        {
            await _storeTurn.WaitAsync(stop.Token);
        }
        catch (OperationCanceledException) when (otherWork.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return (true, 0);
        }
        var fetched = 0;
        try
        {
            if (Content != content || _textures is not { } textures || Renderer is not { } renderer)
                return (true, 0);
            var files = missing();
            if (files.Count > 0)
            {
                await Store.FetchAsync(content.Fork.Id, files, stop.Token);
                var data = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                try
                {
                    var reader = _reader ??= Store.OpenReader();
                    foreach (var entry in files)
                    {
                        if (await reader.ReadAsync(entry.ObjectId, stop.Token) is { } bytes)
                            data[entry.Path[(ForkContent.TexturesFolder.Length + 1)..]] = bytes;
                    }
                }
                catch (Exception e) when (e is IOException or GitException && !stop.IsCancellationRequested)
                {
                    // The reader has stopped; the next try starts another.
                    await CloseReaderAsync();
                    throw;
                }
                textures.Add(data);
                var folders = files.Select(e => FolderOf(e.Path)).ToHashSet(StringComparer.Ordinal);
                renderer.Forget(folders);
                foreach (var folder in folders)
                    _iconRules?.States.Remove(folder);
                fetched = data.Count;
            }
        }
        catch (OperationCanceledException) when (otherWork.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return (true, 0);
        }
        finally
        {
            _storeTurn.Release();
        }
        // Files that came before the cancel are kept; the caller is still told.
        ct.ThrowIfCancellationRequested();
        return (otherWork.IsCancellationRequested, fetched);
    }
}
