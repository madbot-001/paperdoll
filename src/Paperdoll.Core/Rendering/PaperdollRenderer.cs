// The layer order and colouring follow Space Station 14's Content.Client/Body/VisualBodySystem.cs
// and Content.Shared/Body/SharedVisualBodySystem.cs, Copyright (c) 2017-2026 Space Wizards
// Federation, MIT licence. See THIRD-PARTY-NOTICES.md.

using Paperdoll.Core.Characters;
using Paperdoll.Core.Outfits;
using Paperdoll.Core.Prototypes;
using SkiaSharp;
using YamlDotNet.RepresentationModel;

namespace Paperdoll.Core.Rendering;

/// <summary>
/// How a character looks: what the preview draws. On the old appearance model, markings are
/// grouped by marking category instead of organ, with hair and facial hair in categories of their own.
/// </summary>
public sealed class CharacterLook
{
    public required string Species { get; init; }
    public string Sex { get; init; } = "Male";
    public Rgba SkinColor { get; init; } = Rgba.White;
    public Rgba EyeColor { get; init; } = Rgba.White;

    /// <summary>Markings by organ category (such as <c>Head</c>) or old-model marking category, then by layer (such as <c>Hair</c>).</summary>
    public Dictionary<string, Dictionary<string, List<MarkingEntry>>> Markings { get; init; } = [];

    /// <summary>Starlight's appearance flags that are on: <c>hairGlowing</c>, <c>facialHairGlowing</c>, <c>eyeGlowing</c>.</summary>
    public IReadOnlySet<string> Glowing { get; init; } = new HashSet<string>();
}

/// <summary>Reads files under <c>Resources/Textures</c> by path.</summary>
public interface ITextureSource
{
    byte[]? Read(string path);
}

/// <summary>One drawn layer, bottom to top: what the preview shows and the credits list.</summary>
/// <param name="Greyscale">Drawn in grey before the colour, as Euphoria's colour tint for loadout items does.</param>
/// <param name="Unshaded">Drawn with <c>shader: unshaded</c>: in the game, as bright whatever the light.</param>
public sealed record DrawnLayer(string Key, SpriteRef Sprite, Rgba Color, DisplacementRef? Displacement = null, bool Greyscale = false, bool Unshaded = false);

/// <summary>
/// A character as drawn, and what of each pixel its unshaded layers drew, so that a light can dim
/// the rest and leave those as they are.
/// </summary>
public sealed class CharacterBitmap(SKImageInfo info) : SKBitmap(info)
{
    /// <summary>
    /// The colour the unshaded layers leave in each pixel after the layers over them, premultiplied
    /// RGBA with the picture's alpha; null when no layer is unshaded.
    /// </summary>
    public SKBitmap? Unshaded { get; init; }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Unshaded?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Draws a character the way the lobby preview does, facing one way:
/// <list type="bullet">
/// <item>Layers start as the species doll's sprite layers, in order.</item>
/// <item>Each organ fills the layer named by its <c>VisualOrgan</c>, tinted with the skin colour
/// (the eye colour on the eyes layer), with its per-sex state if it has one.</item>
/// <item>Each marking is inserted just above its body part's layer, so a marking applied later
/// on the same layer ends up below earlier ones. Markings with forced colours, or on layers that
/// match the skin, are coloured by their rules and applied after the others.</item>
/// <item>Displacement maps reshape an organ's layer (Dwarf bodies) or markings on a layer (hair on
/// Vox), unless the marking opts out.</item>
/// <item>Colours multiply the sprite's pixels. Frames are centred on each other.</item>
/// </list>
/// Layers with the <c>unshaded</c> shader (items, markings) are kept apart in <see cref="CharacterBitmap.Unshaded"/>
/// for lighting; other marking shaders and the nudity-censoring defaults are not drawn yet. Species
/// on the old appearance model are drawn by the old rules (see <c>PaperdollRenderer.Old.cs</c>).
/// </summary>
public sealed partial class PaperdollRenderer
{
    private const string LayerPrefix = "enum.HumanoidVisualLayers.";
    private readonly Dictionary<string, RsiMeta?> _metas = new(StringComparer.Ordinal);

    // Decoded frames, and frames reshaped by a displacement map, kept so each is only made once.
    private readonly Dictionary<(string Rsi, string State, Direction Direction, int Frame), Pixels?> _frames = new();
    private readonly Dictionary<(SpriteRef Sprite, SpriteRef Map, Direction Direction, int Frame), Pixels?> _displaced = new();

    /// <summary>A frame's pixels, row by row, with straight (not premultiplied) alpha.</summary>
    private sealed record Pixels(int Width, int Height, SKColor[] Data)
    {
        public static Pixels From(SKBitmap bitmap)
        {
            var data = new SKColor[bitmap.Width * bitmap.Height];
            for (var y = 0; y < bitmap.Height; y++)
            {
                for (var x = 0; x < bitmap.Width; x++)
                    data[y * bitmap.Width + x] = bitmap.GetPixel(x, y);
            }
            return new Pixels(bitmap.Width, bitmap.Height, data);
        }

        public SKBitmap ToBitmap() => CopyTo(new SKBitmap(Info));

        public SKImageInfo Info => new(Width, Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);

        public T CopyTo<T>(T bitmap) where T : SKBitmap
        {
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                    bitmap.SetPixel(x, y, Data[y * Width + x]);
            }
            return bitmap;
        }
    }
    private readonly CharacterCatalog catalog;
    private readonly PrototypeIndex prototypes;
    private readonly ITextureSource textures;
    private readonly ClothingResolver _clothing;

    public PaperdollRenderer(CharacterCatalog catalog, PrototypeIndex prototypes, ITextureSource textures)
    {
        this.catalog = catalog;
        this.prototypes = prototypes;
        this.textures = textures;
        _clothing = new ClothingResolver(prototypes, Meta);
    }

    private sealed class Slot(IReadOnlyList<string> keys)
    {
        public IReadOnlyList<string> Keys { get; } = keys;
        public SpriteRef? Sprite { get; set; }
        public Rgba Color { get; set; } = Rgba.White;
        public DisplacementRef? Displacement { get; set; }
        public bool Greyscale { get; set; }
        public bool Unshaded { get; set; }

        /// <summary>The body layer this slot draws for, so clothing can hide it.</summary>
        public string? BodyLayer { get; set; }
    }

    /// <summary>The layers the character is drawn with, bottom to top.</summary>
    /// <param name="outfit">Worn items, slot name to entity id, or null for none.</param>
    /// <param name="tints">Colours for worn items by slot (Euphoria's loadout colour), drawn over a grey version of the item.</param>
    public IReadOnlyList<DrawnLayer> Layers(CharacterLook look, IReadOnlyDictionary<string, string>? outfit = null, IReadOnlyDictionary<string, Rgba>? tints = null)
    {
        if (!catalog.Species.TryGetValue(look.Species, out var species))
            throw new ArgumentException($"No species {look.Species}.", nameof(look));

        var slots = species.Old != null ? OldSlots(species, look) : NewSlots(species, look);

        if (outfit != null)
            Dress(slots, species, look.Sex, outfit, tints);

        return slots
            .Where(s => s.Sprite is { State: not null })
            .Select(s => new DrawnLayer(s.Keys.FirstOrDefault() ?? "", s.Sprite!.Value, s.Color, s.Displacement, s.Greyscale, s.Unshaded))
            .ToList();
    }

    private List<Slot> NewSlots(SpeciesInfo species, CharacterLook look)
    {
        var slots = BaseSlots(species);

        foreach (var organ in species.Organs)
        {
            if (organ.Layer == null || organ.Sprite is not { } sprite)
                continue;
            var index = FindSlot(slots, organ.Layer);
            if (index < 0)
                continue;
            var state = organ.SexStates.TryGetValue(look.Sex, out var sexState) ? sexState : sprite.State;
            slots[index].Sprite = sprite with { State = state };
            slots[index].Color = organ.Layer == "Eyes" ? look.EyeColor : look.SkinColor;
            slots[index].Displacement = organ.Displacement;
            slots[index].BodyLayer = organ.Layer;
        }

        foreach (var organ in species.Organs)
            InsertMarkings(slots, organ, look);
        return slots;
    }

    /// <summary>What each worn item looks like on this species, by slot.</summary>
    public ClothingVisual? Clothing(string entityId, string slot, SpeciesInfo species) =>
        _clothing.Resolve(entityId, slot, species.ClothingSpeciesId);

    // Worn items' layers go right after their slot's layer, fitted by the species' clothing map for
    // the slot and sex (unless drawn in a species version); body layers they cover are hidden.
    private void Dress(List<Slot> slots, SpeciesInfo species, string sex, IReadOnlyDictionary<string, string> outfit, IReadOnlyDictionary<string, Rgba>? tints)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (slot, entity) in outfit)
        {
            if (Clothing(entity, slot, species) is not { } visual)
                continue;
            hidden.UnionWith(visual.HiddenLayers);
            var index = slots.FindIndex(s => s.Keys.Contains(slot));
            if (index < 0)
                continue;
            var displacement = species.ClothingDisplacement(slot, sex);
            // A tint replaces the layers' own colours and greys them first.
            var tint = tints != null && tints.TryGetValue(slot, out var tinted) ? tinted : (Rgba?)null;
            for (var i = 0; i < visual.Layers.Count; i++)
            {
                var layer = visual.Layers[i];
                slots.Insert(index + 1 + i, new Slot([$"{slot}-{i}"])
                {
                    Sprite = layer.Sprite,
                    Color = tint ?? layer.Color,
                    Greyscale = tint != null,
                    Displacement = layer.SpeciesSpecific ? null : displacement,
                    Unshaded = layer.Unshaded,
                });
            }
        }

        // Only layers an organ (or on the old model, the species) lets clothing hide, and the
        // layers hidden along with them.
        var hideable = (species.Old?.HideOnEquip ?? species.Organs.SelectMany(o => o.HideableLayers)).ToHashSet(StringComparer.Ordinal);
        var effective = hidden.Where(hideable.Contains).ToHashSet(StringComparer.Ordinal);
        foreach (var organ in species.Organs)
        {
            foreach (var layer in effective.ToList())
            {
                if (organ.DependentHidingLayers.TryGetValue(layer, out var dependents))
                    effective.UnionWith(dependents);
            }
        }
        slots.RemoveAll(s => s.BodyLayer != null && effective.Contains(s.BodyLayer));
    }

    /// <summary>The character as an image, one frame, facing the given way.</summary>
    /// <param name="outfit">Worn items, slot name to entity id, or null for none.</param>
    /// <param name="seconds">How far into their animations animated sprites are, as they loop in the game.</param>
    public SKBitmap Render(CharacterLook look, Direction direction = Direction.South, IReadOnlyDictionary<string, string>? outfit = null,
        double seconds = 0, IReadOnlyDictionary<string, Rgba>? tints = null) =>
        Compose(Layers(look, outfit, tints), direction, seconds);

    /// <summary>
    /// Only a marking's own sprites, drawn as they are on the character (their colours, forced
    /// colours and links, their order), without the body; for pictures in lists. It faces the way
    /// that shows the most of it (a tail from the side, a back marking from behind), south first.
    /// </summary>
    public SKBitmap RenderMarking(CharacterLook look, string markingId)
    {
        var keys = catalog.Markings.TryGetValue(markingId, out var marking)
            ? marking.Sprites.Select(s => $"{markingId}-{s.State}").ToHashSet(StringComparer.Ordinal)
            : [];
        var layers = Layers(look).Where(l => keys.Contains(l.Key)).ToList();
        SKBitmap? best = null;
        var bestDrawn = -1;
        foreach (var direction in new[] { Direction.South, Direction.East, Direction.West, Direction.North })
        {
            var image = Compose(layers, direction, 0);
            var drawn = image.Pixels.Count(p => p.Alpha > 0);
            if (drawn > bestDrawn)
            {
                best?.Dispose();
                (best, bestDrawn) = (image, drawn);
            }
            else
                image.Dispose();
        }
        return best!;
    }

    /// <summary>A plain entity, such as a borg, drawn from its sprite's layers.</summary>
    public SKBitmap RenderEntity(string entityId, Direction direction = Direction.South, double seconds = 0) =>
        Compose(EntitySprite.Layers(prototypes, entityId), direction, seconds);

    public bool IsEntityAnimated(string entityId, Direction direction) =>
        EntitySprite.Layers(prototypes, entityId).Any(layer => State(layer.Sprite)?.IsAnimated(direction) == true);

    /// <summary>The frame delays of each sprite drawn for a plain entity facing this way, for <see cref="AnimationTimeline"/>.</summary>
    public IEnumerable<IReadOnlyList<float>> EntityFrameDelays(string entityId, Direction direction) =>
        FrameDelays(EntitySprite.Layers(prototypes, entityId), direction);

    // A marking's shaders (MarkingPrototype.Shaders, by sprite state) as VisualBodySystem.ApplyMarkings
    // sets them on its layers (Content.Client/Body/VisualBodySystem.cs).
    private static bool Unshaded(MarkingInfo marking, SpriteRef sprite) =>
        PrototypeYaml.Scalar(PrototypeYaml.Mapping(marking.Node, "shaders"), sprite.State ?? "") == "unshaded";

    private CharacterBitmap Compose(IReadOnlyList<DrawnLayer> layers, Direction direction, double seconds)
    {
        var frames = new List<(Pixels Frame, Rgba Color, bool Greyscale, bool Unshaded)>();
        foreach (var layer in layers)
        {
            var index = FrameIndex(layer.Sprite, direction, seconds);
            if (LoadFrame(layer.Sprite, direction, index) is not { } frame)
                continue;
            if (layer.Displacement?.For(frame.Width) is { } map)
                frame = Displaced(layer.Sprite, frame, map, direction, index) ?? frame;
            frames.Add((frame, layer.Color, layer.Greyscale, layer.Unshaded));
        }

        var width = frames.Count == 0 ? 32 : frames.Max(f => f.Frame.Width);
        var height = frames.Count == 0 ? 32 : frames.Max(f => f.Frame.Height);
        var result = new Pixels(width, height, new SKColor[width * height]);
        Array.Fill(result.Data, SKColors.Transparent);
        // What the unshaded layers leave of each pixel, premultiplied, kept only when there are any:
        // each layer adds its own when unshaded and covers what is under it by its alpha.
        var unshaded = frames.Any(f => f.Unshaded) ? new float[width * height * 3] : null;

        foreach (var (frame, color, greyscale, isUnshaded) in frames)
        {
            var offsetX = (width - frame.Width) / 2;
            var offsetY = (height - frame.Height) / 2;
            for (var y = 0; y < frame.Height; y++)
            {
                for (var x = 0; x < frame.Width; x++)
                {
                    var i = (y + offsetY) * width + x + offsetX;
                    var pixel = Tint(greyscale ? Grey(frame.Data[y * frame.Width + x]) : frame.Data[y * frame.Width + x], color);
                    result.Data[i] = Over(pixel, result.Data[i]);
                    if (unshaded == null || pixel.Alpha == 0)
                        continue;
                    var alpha = pixel.Alpha / 255f;
                    unshaded[i * 3] = (isUnshaded ? pixel.Red * alpha : 0) + unshaded[i * 3] * (1 - alpha);
                    unshaded[i * 3 + 1] = (isUnshaded ? pixel.Green * alpha : 0) + unshaded[i * 3 + 1] * (1 - alpha);
                    unshaded[i * 3 + 2] = (isUnshaded ? pixel.Blue * alpha : 0) + unshaded[i * 3 + 2] * (1 - alpha);
                }
            }
        }
        return result.CopyTo(new CharacterBitmap(result.Info) { Unshaded = unshaded == null ? null : UnshadedBitmap(result, unshaded) });
    }

    // The unshaded share as premultiplied RGBA, with the picture's alpha.
    private static SKBitmap UnshadedBitmap(Pixels picture, float[] unshaded)
    {
        var bitmap = new SKBitmap(picture.Width, picture.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bytes = new byte[picture.Width * picture.Height * 4];
        for (var i = 0; i < picture.Data.Length; i++)
        {
            var alpha = picture.Data[i].Alpha;
            for (var c = 0; c < 3; c++)
                bytes[i * 4 + c] = (byte)Math.Min(alpha, Math.Round(unshaded[i * 3 + c]));
            bytes[i * 4 + 3] = alpha;
        }
        bytes.CopyTo(bitmap.GetPixelSpan());
        bitmap.NotifyPixelsChanged();
        return bitmap;
    }

    /// <summary>
    /// Forgets what was read of these sprite folders, such as that they were missing, so files
    /// fetched since are drawn.
    /// </summary>
    public void Forget(IReadOnlySet<string> rsis)
    {
        foreach (var rsi in rsis)
            _metas.Remove(rsi);
        foreach (var key in _frames.Keys.Where(k => rsis.Contains(k.Rsi)).ToList())
            _frames.Remove(key);
        foreach (var key in _displaced.Keys.Where(k => rsis.Contains(k.Sprite.Rsi)).ToList())
            _displaced.Remove(key);
    }

    /// <summary>Whether the species' body has a layer for the slot, so clothing worn there is drawn.</summary>
    public bool HasSlot(SpeciesInfo species, string slot) => BaseSlots(species).Any(s => s.Keys.Contains(slot));

    /// <summary>The RSI's meta.json, read once, or null if the fork does not have it.</summary>
    public RsiMeta? Meta(string rsi)
    {
        if (_metas.TryGetValue(rsi, out var cached))
            return cached;
        var data = textures.Read(rsi + "/meta.json");
        // A folder whose meta.json cannot be read draws nothing, and is not read again every frame.
        try
        {
            return _metas[rsi] = data == null ? null : RsiMeta.Parse(data);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or FormatException or InvalidOperationException)
        {
            return _metas[rsi] = null;
        }
    }

    private List<Slot> BaseSlots(SpeciesInfo species)
    {
        var slots = new List<Slot>();
        var doll = species.DollPrototype != null ? prototypes.Resolve("entity", species.DollPrototype) : null;
        var sprite = doll != null && doll.Children.TryGetValue(new YamlScalarNode("components"), out var components) && components is YamlSequenceNode list
            ? list.Children.OfType<YamlMappingNode>().FirstOrDefault(c => Scalar(c, "type") == "Sprite")
            : null;
        if (sprite == null || !sprite.Children.TryGetValue(new YamlScalarNode("layers"), out var layers) || layers is not YamlSequenceNode layerList)
            return slots;

        foreach (var layer in layerList.Children.OfType<YamlMappingNode>())
        {
            var keys = layer.Children.TryGetValue(new YamlScalarNode("map"), out var map) && map is YamlSequenceNode mapList
                ? mapList.Children.OfType<YamlScalarNode>().Select(k => k.Value!).ToList()
                : [];
            slots.Add(new Slot(keys));
        }
        return slots;
    }

    private void InsertMarkings(List<Slot> slots, OrganInfo organ, CharacterLook look)
    {
        if (organ.MarkingLayers.Count == 0 || !look.Markings.TryGetValue(organ.Category, out var byLayer))
            return;

        catalog.MarkingsGroups.TryGetValue(organ.MarkingGroup ?? "", out var group);
        foreach (var layer in organ.MarkingLayers)
        {
            if (!byLayer.TryGetValue(layer, out var entries))
                continue;

            foreach (var (marking, entry) in Resolve(entries, look, group))
            {
                var displacement = marking.CanBeDisplaced && organ.MarkingsDisplacement.TryGetValue(marking.Layer, out var map) ? map : null;
                var colors = marking.DrawnColors(entry.Colors);
                // Each sprite goes just above its layer (Euphoria's layering can move it to
                // another), after the marking's earlier sprites there.
                var placed = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < marking.Sprites.Count; i++)
                {
                    var spriteLayer = marking.LayerOf(marking.Sprites[i]);
                    var index = FindSlot(slots, spriteLayer);
                    if (index < 0)
                        continue;
                    var before = placed.GetValueOrDefault(spriteLayer);
                    placed[spriteLayer] = before + 1;
                    slots.Insert(index + before + 1, new Slot([$"{marking.Id}-{marking.Sprites[i].State}"])
                    {
                        Sprite = marking.Sprites[i],
                        Color = colors[i],
                        Displacement = displacement,
                        // Clothing hides the whole marking by its own layer, wherever a sprite is drawn.
                        BodyLayer = marking.Layer,
                        Unshaded = Unshaded(marking, marking.Sprites[i]),
                    });
                }
            }
        }
    }

    // Unforced markings keep their colours; forced ones, and ones on skin-matching layers, get
    // their rule's colours and go after the others.
    private List<(MarkingInfo, MarkingEntry)> Resolve(List<MarkingEntry> entries, CharacterLook look, MarkingsGroupInfo? group)
    {
        var result = new List<(MarkingInfo, MarkingEntry)>();
        var forced = new List<(MarkingInfo, MarkingEntry)>();
        foreach (var entry in entries)
        {
            if (!catalog.Markings.TryGetValue(entry.Id, out var marking))
                continue;
            if (!marking.ForcedColoring && !MatchesSkin(group, marking.Layer))
                result.Add((marking, entry));
            else
                forced.Add((marking, entry));
        }

        var unforced = result.Select(r => r.Item2).ToList();
        foreach (var (marking, entry) in forced)
        {
            var colors = MarkingColoring.LayerColors(marking, look.SkinColor, look.EyeColor, unforced);
            if (MatchesSkin(group, marking.Layer))
            {
                var alpha = LayerAlpha(group, marking.Layer);
                colors = colors.Select(_ => look.SkinColor.WithAlpha(alpha)).ToList();
            }
            result.Add((marking, entry with { Colors = colors }));
        }
        return result;
    }

    private bool MatchesSkin(MarkingsGroupInfo? group, string layer) =>
        Appearance(group, layer) is { } appearance && Scalar(appearance, "matchSkin") is "true" or "True";

    private float LayerAlpha(MarkingsGroupInfo? group, string layer) =>
        Appearance(group, layer) is { } appearance && float.TryParse(Scalar(appearance, "layerAlpha"), System.Globalization.CultureInfo.InvariantCulture, out var alpha) ? alpha : 1f;

    private YamlMappingNode? Appearance(MarkingsGroupInfo? group, string layer)
    {
        if (group == null || prototypes.Resolve("markingsGroup", group.Id) is not { } node)
            return null;
        if (!node.Children.TryGetValue(new YamlScalarNode("appearances"), out var appearances) || appearances is not YamlMappingNode map)
            return null;
        return map.Children.TryGetValue(new YamlScalarNode(LayerPrefix + layer), out var value) ? value as YamlMappingNode : null;
    }

    private static int FindSlot(List<Slot> slots, string layer) =>
        slots.FindIndex(s => s.Keys.Contains(LayerPrefix + layer));

    /// <summary>Whether anything drawn for the character moves when facing this way.</summary>
    public bool IsAnimated(CharacterLook look, Direction direction, IReadOnlyDictionary<string, string>? outfit = null) =>
        Layers(look, outfit).Any(layer => State(layer.Sprite)?.IsAnimated(direction) == true);

    /// <summary>The frame delays of each sprite drawn for the character facing this way, for <see cref="AnimationTimeline"/>.</summary>
    public IEnumerable<IReadOnlyList<float>> FrameDelays(CharacterLook look, Direction direction, IReadOnlyDictionary<string, string>? outfit = null) =>
        FrameDelays(Layers(look, outfit), direction);

    private IEnumerable<IReadOnlyList<float>> FrameDelays(IEnumerable<DrawnLayer> layers, Direction direction) =>
        layers.Select(layer => State(layer.Sprite)?.FrameDelays(direction)).OfType<IReadOnlyList<float>>().ToList();

    private RsiState? State(SpriteRef sprite) =>
        sprite.State != null && Meta(sprite.Rsi) is { } meta && meta.States.TryGetValue(sprite.State, out var state) ? state : null;

    private int FrameIndex(SpriteRef sprite, Direction direction, double seconds) =>
        seconds > 0 && State(sprite) is { } state ? state.FrameAt(direction, seconds) : 0;

    private Pixels? LoadFrame(SpriteRef sprite, Direction direction, int index = 0)
    {
        if (sprite.State == null)
            return null;
        var key = (sprite.Rsi, sprite.State, direction, index);
        if (_frames.TryGetValue(key, out var cached))
            return cached;
        Pixels? pixels = null;
        if (Meta(sprite.Rsi) is { } meta && meta.States.TryGetValue(sprite.State, out var state)
            && textures.Read($"{sprite.Rsi}/{sprite.State}.png") is { } png)
        {
            using var frame = meta.Frame(state, png, direction, index);
            if (frame != null)
                pixels = Pixels.From(frame);
        }
        return _frames[key] = pixels;
    }

    // Displacement maps do not animate, so the map's first frame reshapes every frame.
    private Pixels? Displaced(SpriteRef sprite, Pixels frame, SpriteRef map, Direction direction, int index)
    {
        var key = (sprite, map, direction, index);
        if (_displaced.TryGetValue(key, out var cached))
            return cached;
        return _displaced[key] = LoadFrame(map, direction) is { } mapPixels ? Displace(frame, mapPixels) : null;
    }

    /// <summary>
    /// Port of the displacement shader: each output pixel takes the source
    /// pixel moved by the map's (red - 128, green - 128), with the map's alpha as a mask.
    /// </summary>
    public static SKBitmap Displace(SKBitmap frame, SKBitmap map) => Displace(Pixels.From(frame), Pixels.From(map)).ToBitmap();

    private static Pixels Displace(Pixels frame, Pixels map)
    {
        var result = new Pixels(frame.Width, frame.Height, new SKColor[frame.Width * frame.Height]);
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                if (x >= map.Width || y >= map.Height)
                {
                    result.Data[y * frame.Width + x] = SKColors.Transparent;
                    continue;
                }
                var d = map.Data[y * map.Width + x];
                var sx = x + d.Red - 128;
                var sy = y + d.Green - 128;
                var source = sx >= 0 && sy >= 0 && sx < frame.Width && sy < frame.Height ? frame.Data[sy * frame.Width + sx] : SKColors.Transparent;
                result.Data[y * frame.Width + x] = source.WithAlpha((byte)Math.Round(source.Alpha * (d.Alpha / 255f)));
            }
        }
        return result;
    }

    // The engine's zGrayscale (Rec. BT.709 weights).
    private static SKColor Grey(SKColor pixel)
    {
        var grey = (byte)Math.Round(Math.Clamp(0.2126 * pixel.Red + 0.7152 * pixel.Green + 0.0722 * pixel.Blue, 0, 255));
        return new SKColor(grey, grey, grey, pixel.Alpha);
    }

    private static SKColor Tint(SKColor pixel, Rgba color) => new(
        (byte)Math.Round(pixel.Red * color.R),
        (byte)Math.Round(pixel.Green * color.G),
        (byte)Math.Round(pixel.Blue * color.B),
        (byte)Math.Round(pixel.Alpha * color.A));

    // Normal alpha blending of a pixel over another.
    private static SKColor Over(SKColor top, SKColor bottom)
    {
        if (top.Alpha == 255 || bottom.Alpha == 0)
            return top;
        if (top.Alpha == 0)
            return bottom;
        var ta = top.Alpha / 255f;
        var ba = bottom.Alpha / 255f * (1 - ta);
        var a = ta + ba;
        byte Mix(byte t, byte b) => (byte)Math.Round((t * ta + b * ba) / a);
        return new SKColor(Mix(top.Red, bottom.Red), Mix(top.Green, bottom.Green), Mix(top.Blue, bottom.Blue), (byte)Math.Round(a * 255));
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) && value is YamlScalarNode scalar ? scalar.Value : null;
}
