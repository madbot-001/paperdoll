using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace Paperdoll.Core.Rendering;

/// <summary>One picture of an animated PNG: its pixels, 8-bit RGBA not premultiplied, row by row, and how long it shows.</summary>
public readonly record struct ApngFrame(byte[] Rgba, int DelayMs)
{
    /// <summary>A bitmap's pixels as an APNG frame takes them; the bitmap is not changed or kept.</summary>
    public static ApngFrame FromBitmap(SKBitmap bitmap, int delayMs)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var rgba = new byte[(long)info.Width * info.Height * 4];
        var handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            using var pixmap = bitmap.PeekPixels();
            if (pixmap == null || !pixmap.ReadPixels(info, handle.AddrOfPinnedObject(), info.RowBytes, 0, 0))
                throw new InvalidOperationException("The picture's pixels could not be read.");
        }
        finally
        {
            handle.Free();
        }
        return new ApngFrame(rgba, delayMs);
    }
}

/// <summary>
/// Writes animated PNG files (the APNG extension to PNG): 8-bit RGBA, looping forever, each frame
/// the whole picture, drawn over a cleared canvas. Readers without APNG show the first frame. One
/// frame makes a plain PNG.
/// </summary>
public static class ApngEncoder
{
    /// <summary>The most pixels a side may have.</summary>
    public const int MaxSide = 16384;

    /// <summary>The most frames a file may hold.</summary>
    public const int MaxFrames = 1000;

    /// <summary>The longest and shortest a frame may show, in milliseconds; delays outside are clamped.</summary>
    public const int MinDelayMs = 1, MaxDelayMs = 65535;

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    // Each IDAT or fdAT chunk holds at most this much of a frame's compressed data.
    private const int ChunkData = 1 << 20;
    private const byte DisposeBackground = 1, BlendSource = 0;

    public static void Write(Stream output, int width, int height, IReadOnlyList<ApngFrame> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        Write(output, width, height, frames.Count, i => frames[i]);
    }

    /// <summary>
    /// Writes the frames one at a time, each asked for only when it is written, so a long
    /// animation never needs all its pixels at once.
    /// </summary>
    public static void Write(Stream output, int width, int height, int frameCount, Func<int, ApngFrame> frame)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(frame);
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw new ArgumentException($"A picture must be 1 to {MaxSide} pixels a side, not {width} by {height}.");
        if (frameCount is < 1 or > MaxFrames)
            throw new ArgumentException($"A picture must have 1 to {MaxFrames} frames, not {frameCount}.", nameof(frameCount));
        var size = (long)width * height * 4;

        output.Write(Signature);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits per channel
        header[9] = 6; // RGBA
        // header[10..12]: deflate, the standard filters, no interlacing.
        WriteChunk(output, "IHDR", header);

        var animated = frameCount > 1;
        if (animated)
        {
            var control = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(control, frameCount);
            BinaryPrimitives.WriteInt32BigEndian(control.AsSpan(4), 0); // loop forever
            WriteChunk(output, "acTL", control);
        }

        var sequence = 0;
        for (var i = 0; i < frameCount; i++)
        {
            var (rgba, delay) = frame(i);
            if (rgba == null || rgba.LongLength != size)
                throw new ArgumentException($"Frame {i + 1} holds {rgba?.LongLength ?? 0} bytes; a {width} by {height} RGBA picture holds {size}.");
            if (animated)
                WriteChunk(output, "fcTL", FrameControl(sequence++, width, height, Math.Clamp(delay, MinDelayMs, MaxDelayMs)));
            var data = Compress(rgba, width, height);
            for (var at = 0; at < data.Length || at == 0; at += ChunkData)
            {
                var part = data.AsSpan(at, Math.Min(ChunkData, data.Length - at));
                if (i == 0)
                    WriteChunk(output, "IDAT", part);
                else
                {
                    var numbered = new byte[4 + part.Length];
                    BinaryPrimitives.WriteInt32BigEndian(numbered, sequence++);
                    part.CopyTo(numbered.AsSpan(4));
                    WriteChunk(output, "fdAT", numbered);
                }
            }
        }
        WriteChunk(output, "IEND", []);
    }

    /// <summary>The frames as an animated PNG file's bytes.</summary>
    public static byte[] Encode(int width, int height, IReadOnlyList<ApngFrame> frames)
    {
        using var stream = new MemoryStream();
        Write(stream, width, height, frames);
        return stream.ToArray();
    }

    // A frame covering the whole picture; its delay as a fraction of a second, in thousandths.
    private static byte[] FrameControl(int sequence, int width, int height, int delayMs)
    {
        var control = new byte[26];
        BinaryPrimitives.WriteInt32BigEndian(control, sequence);
        BinaryPrimitives.WriteInt32BigEndian(control.AsSpan(4), width);
        BinaryPrimitives.WriteInt32BigEndian(control.AsSpan(8), height);
        // control[12..20]: drawn at the top left.
        BinaryPrimitives.WriteUInt16BigEndian(control.AsSpan(20), (ushort)delayMs);
        BinaryPrimitives.WriteUInt16BigEndian(control.AsSpan(22), 1000);
        control[24] = DisposeBackground;
        control[25] = BlendSource;
        return control;
    }

    // Each row with no filter before it, through zlib.
    private static byte[] Compress(byte[] rgba, int width, int height)
    {
        var row = width * 4;
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * row, row);
            }
        }
        return compressed.ToArray();
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(head, data.Length);
        Encoding.ASCII.GetBytes(type, head[4..]);
        output.Write(head);
        output.Write(data);
        var crc = Crc32.Update(Crc32.Update(0xFFFFFFFFu, head[4..]), data) ^ 0xFFFFFFFFu;
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
        output.Write(tail);
    }
}

// The CRC-32 a PNG chunk ends with (ISO 3309, as the PNG specification gives it).
internal static class Crc32
{
    private static readonly uint[] Table = MakeTable();

    // Carries a running checksum, started at all ones and inverted at the end, over more bytes.
    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
