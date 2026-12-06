using Paperdoll.Core.Characters;
using Paperdoll.Core.Prototypes;
using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Outfits;

/// <summary>
/// The picture a wardrobe tile shows for an item, and the files it takes. The layers are the
/// item's own <c>Sprite</c> (what the item looks like lying on the floor); an item whose sprite
/// has no state to show gets the <c>icon</c> state of its clothing sprite (or its own), else the
/// first <c>equipped-*</c> state, drawn facing south. Only these states are needed, not the
/// other pictures of the item's folders.
/// </summary>
/// <param name="prototypes">The fork's prototypes.</param>
/// <param name="states">
/// The state names a sprite folder has (relative to <c>Textures</c>), or null when nothing is
/// known of it: from its <c>meta.json</c> when read in, else from the files the fork lists there.
/// </param>
public sealed class WardrobeIcons(PrototypeIndex prototypes, Func<string, IReadOnlySet<string>?> states)
{
    /// <summary>The layers to draw, bottom first; empty when the item has no picture the fork holds.</summary>
    public IReadOnlyList<DrawnLayer> Layers(string entityId)
    {
        var layers = EntitySprite.Layers(prototypes, entityId)
            .Where(l => states(l.Sprite.Rsi)?.Contains(l.Sprite.State!) == true)
            .ToList();
        if (layers.Count > 0)
            return layers;

        if (BaseRsi(entityId) is not { } rsi || states(rsi) is not { } have)
            return [];
        var state = have.Contains("icon") ? "icon" : have.Where(s => s.StartsWith("equipped-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).FirstOrDefault();
        return state == null ? [] : [new DrawnLayer("", new SpriteRef(rsi, state), Rgba.White)];
    }

    /// <summary>The files the picture takes, as paths under <c>Textures</c>: each folder's <c>meta.json</c> and the state's PNG.</summary>
    public IReadOnlyList<string> Files(string entityId)
    {
        var files = new List<string>();
        foreach (var layer in Layers(entityId))
        {
            files.Add($"{layer.Sprite.Rsi}/meta.json");
            files.Add($"{layer.Sprite.Rsi}/{layer.Sprite.State}.png");
        }
        return files.Distinct(StringComparer.Ordinal).ToList();
    }

    // The sprite folder the item's clothing uses, else its own (ClothingResolver's base sprite).
    private string? BaseRsi(string entityId)
    {
        if (prototypes.Resolve("entity", entityId) is not { } entity)
            return null;
        var path = PrototypeYaml.Scalar(PrototypeYaml.Component(entity, "Clothing"), "sprite")
            ?? PrototypeYaml.Scalar(PrototypeYaml.Component(entity, "Sprite"), "sprite");
        return path == null ? null : CharacterCatalog.TexturePath(path);
    }
}
