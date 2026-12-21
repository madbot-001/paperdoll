using Paperdoll.Core.Characters;
using SkiaSharp;

namespace Paperdoll.Core.Rendering;

public sealed partial class PaperdollRenderer
{
    /// <summary>The given layers drawn over each other, bottom first, as a picture of their own; the caller disposes it.</summary>
    public SKBitmap RenderLayers(IReadOnlyList<DrawnLayer> layers, Direction direction = Direction.South, double seconds = 0) =>
        Compose(layers, direction, seconds);
}
