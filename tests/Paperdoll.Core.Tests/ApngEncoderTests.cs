using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.Core.Tests;

public class ApngEncoderTests
{
    // A 3 by 2 frame of straight RGBA: a colour per pixel, from the seed, with see-through pixels.
    private static byte[] Pixels(int seed)
    {
        var rgba = new byte[3 * 2 * 4];
        for (var i = 0; i < 6; i++)
        {
            rgba[i * 4] = (byte)(seed * 40 + i * 7);
            rgba[i * 4 + 1] = (byte)(255 - seed * 30 - i);
            rgba[i * 4 + 2] = (byte)(i * 41);
            rgba[i * 4 + 3] = (byte)(i switch { 0 => 0, 1 => 128, _ => 255 });
        }
        return rgba;
    }

    [Fact]
    public void An_animation_reads_back_chunk_by_chunk_with_its_pixels()
    {
        var frames = new[] { new ApngFrame(Pixels(0), 100), new ApngFrame(Pixels(1), 50), new ApngFrame(Pixels(2), 250) };

        var file = ApngEncoder.Encode(3, 2, frames);
        var picture = ApngReader.Read(file);

        Assert.Equal((3, 2), (picture.Width, picture.Height));
        Assert.Equal(3, picture.NumFrames);
        Assert.Equal(0, picture.NumPlays);
        Assert.Equal(["IHDR", "acTL", "fcTL", "IDAT", "fcTL", "fdAT", "fcTL", "fdAT", "IEND"], picture.Chunks.Select(c => c.Type));
        Assert.Equal([0, 1, 2, 3, 4], picture.Sequence);
        Assert.Equal(3, picture.Frames.Count);
        for (var i = 0; i < 3; i++)
        {
            var frame = picture.Frames[i];
            Assert.Equal((3, 2), (frame.Width, frame.Height));
            Assert.Equal((frames[i].DelayMs, 1000), (frame.DelayNum, frame.DelayDen));
            // APNG_DISPOSE_OP_BACKGROUND, APNG_BLEND_OP_SOURCE.
            Assert.Equal((1, 0), (frame.Dispose, frame.Blend));
            Assert.Equal(frames[i].Rgba, frame.Rgba);
        }
    }

    [Fact]
    public void One_frame_is_a_plain_png()
    {
        var file = ApngEncoder.Encode(3, 2, [new ApngFrame(Pixels(0), 100)]);
        var picture = ApngReader.Read(file);

        Assert.Equal(["IHDR", "IDAT", "IEND"], picture.Chunks.Select(c => c.Type));
        Assert.Null(picture.NumFrames);
        Assert.Equal(Pixels(0), picture.Frames.Single().Rgba);
        // Any PNG reader takes it, see-through pixels and all.
        using var decoded = SKBitmap.Decode(file, new SKImageInfo(3, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        Assert.Equal(Pixels(0), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    public void A_bitmap_is_read_as_straight_rgba()
    {
        using var bitmap = new SKBitmap(2, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.SetPixel(0, 0, new SKColor(200, 100, 50, 255));
        bitmap.SetPixel(1, 0, new SKColor(0, 0, 0, 0));

        var frame = ApngFrame.FromBitmap(bitmap, 40);

        Assert.Equal([200, 100, 50, 255, 0, 0, 0, 0], frame.Rgba);
        Assert.Equal(40, frame.DelayMs);
    }

    [Fact]
    public void Delays_out_of_range_are_clamped()
    {
        var file = ApngEncoder.Encode(3, 2, [new ApngFrame(Pixels(0), 0), new ApngFrame(Pixels(1), -5), new ApngFrame(Pixels(2), 1_000_000)]);

        Assert.Equal([ApngEncoder.MinDelayMs, ApngEncoder.MinDelayMs, ApngEncoder.MaxDelayMs], ApngReader.Read(file).Frames.Select(f => f.DelayNum));
    }

    [Fact]
    public void A_big_frame_is_split_over_several_chunks_numbered_in_order()
    {
        // Noise does not compress, so each frame needs more than one 1 MiB chunk.
        var random = new Random(1);
        var frames = Enumerable.Range(0, 2).Select(_ =>
        {
            var rgba = new byte[700 * 700 * 4];
            random.NextBytes(rgba);
            return new ApngFrame(rgba, 100);
        }).ToList();

        var picture = ApngReader.Read(ApngEncoder.Encode(700, 700, frames));

        Assert.True(picture.Chunks.Count(c => c.Type == "IDAT") > 1);
        Assert.True(picture.Chunks.Count(c => c.Type == "fdAT") > 1);
        Assert.Equal(Enumerable.Range(0, picture.Sequence.Count), picture.Sequence);
        Assert.Equal(frames[1].Rgba, picture.Frames[1].Rgba);
    }

    [Fact]
    public void Bad_input_is_refused()
    {
        Assert.Throws<ArgumentException>(() => ApngEncoder.Encode(3, 2, [new ApngFrame(Pixels(0), 100), new ApngFrame(new byte[4 * 4 * 4], 100)]));
        Assert.Throws<ArgumentException>(() => ApngEncoder.Encode(3, 2, []));
        Assert.Throws<ArgumentException>(() => ApngEncoder.Encode(0, 2, [new ApngFrame([], 100)]));
        Assert.Throws<ArgumentException>(() => ApngEncoder.Encode(ApngEncoder.MaxSide + 1, 1, [new ApngFrame([], 100)]));
        Assert.Throws<ArgumentException>(() => ApngEncoder.Encode(3, 2, [new ApngFrame(null!, 100)]));
    }
}
