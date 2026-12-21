using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Paperdoll.Core.Tests;

/// <summary>
/// Reads a PNG or animated PNG back chunk by chunk, checking what a strict reader checks: the
/// signature, every chunk's CRC, the chunk order and the sequence numbers. Written apart from the
/// encoder, so the two do not share a mistake.
/// </summary>
public static class ApngReader
{
    public sealed record Chunk(string Type, byte[] Data);

    public sealed record Frame(int Width, int Height, int DelayNum, int DelayDen, byte Dispose, byte Blend, byte[] Rgba);

    public sealed record Picture(int Width, int Height, int? NumFrames, int? NumPlays, IReadOnlyList<Chunk> Chunks, IReadOnlyList<Frame> Frames, IReadOnlyList<int> Sequence);

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static IReadOnlyList<Chunk> Chunks(byte[] file)
    {
        Assert.Equal(Signature, file[..8]);
        var chunks = new List<Chunk>();
        var at = 8;
        while (at < file.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            Assert.InRange(length, 0, file.Length - at - 12);
            var type = Encoding.ASCII.GetString(file, at + 4, 4);
            var data = file.AsSpan(at + 8, length).ToArray();
            var crc = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 8 + length));
            Assert.Equal(Crc(file.AsSpan(at + 4, 4 + length)), crc);
            chunks.Add(new Chunk(type, data));
            at += 12 + length;
        }
        Assert.Equal(file.Length, at);
        return chunks;
    }

    public static Picture Read(byte[] file)
    {
        var chunks = Chunks(file);
        Assert.Equal("IHDR", chunks[0].Type);
        Assert.Equal("IEND", chunks[^1].Type);
        Assert.Empty(chunks[^1].Data);
        var header = chunks[0].Data;
        Assert.Equal(13, header.Length);
        var width = BinaryPrimitives.ReadInt32BigEndian(header);
        var height = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
        Assert.Equal([8, 6, 0, 0, 0], header[8..]);

        int? numFrames = null, numPlays = null;
        var sequence = new List<int>();
        var frames = new List<Frame>();
        (int W, int H, int Num, int Den, byte Dispose, byte Blend)? control = null;
        var data = new MemoryStream();
        var sawIdat = false;

        void Finish()
        {
            if (data.Length == 0)
                return;
            var (w, h, num, den, dispose, blend) = control ?? (width, height, 0, 0, (byte)0, (byte)0);
            frames.Add(new Frame(w, h, num, den, dispose, blend, Unfilter(data.ToArray(), w, h)));
            data = new MemoryStream();
        }

        foreach (var chunk in chunks.Skip(1).SkipLast(1))
        {
            switch (chunk.Type)
            {
                case "acTL":
                    Assert.False(sawIdat, "acTL comes before the image data");
                    numFrames = BinaryPrimitives.ReadInt32BigEndian(chunk.Data);
                    numPlays = BinaryPrimitives.ReadInt32BigEndian(chunk.Data.AsSpan(4));
                    break;
                case "fcTL":
                    Finish();
                    Assert.Equal(26, chunk.Data.Length);
                    sequence.Add(BinaryPrimitives.ReadInt32BigEndian(chunk.Data));
                    var d = chunk.Data.AsSpan();
                    Assert.Equal(0, BinaryPrimitives.ReadInt32BigEndian(d[12..]));
                    Assert.Equal(0, BinaryPrimitives.ReadInt32BigEndian(d[16..]));
                    control = (BinaryPrimitives.ReadInt32BigEndian(d[4..]), BinaryPrimitives.ReadInt32BigEndian(d[8..]),
                        BinaryPrimitives.ReadUInt16BigEndian(d[20..]), BinaryPrimitives.ReadUInt16BigEndian(d[22..]), d[24], d[25]);
                    break;
                case "IDAT":
                    sawIdat = true;
                    data.Write(chunk.Data);
                    break;
                case "fdAT":
                    Assert.True(sawIdat, "fdAT comes after IDAT");
                    if (frames.Count == 0)
                        Finish();
                    sequence.Add(BinaryPrimitives.ReadInt32BigEndian(chunk.Data));
                    data.Write(chunk.Data.AsSpan(4));
                    break;
                default:
                    Assert.Fail($"Unexpected chunk {chunk.Type}");
                    break;
            }
        }
        Finish();
        Assert.True(sawIdat);
        return new Picture(width, height, numFrames, numPlays, chunks, frames, sequence);
    }

    // Decompresses a frame and undoes each row's filter (all five PNG filters), giving RGBA bytes.
    private static byte[] Unfilter(byte[] compressed, int width, int height)
    {
        using var zlib = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        var bytes = raw.ToArray();
        var row = width * 4;
        Assert.Equal((row + 1) * height, bytes.Length);
        var output = new byte[row * height];
        for (var y = 0; y < height; y++)
        {
            var filter = bytes[y * (row + 1)];
            for (var x = 0; x < row; x++)
            {
                var value = bytes[y * (row + 1) + 1 + x];
                int a = x >= 4 ? output[y * row + x - 4] : 0;
                int b = y > 0 ? output[(y - 1) * row + x] : 0;
                int c = x >= 4 && y > 0 ? output[(y - 1) * row + x - 4] : 0;
                output[y * row + x] = (byte)(value + filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException($"filter {filter}"),
                });
            }
        }
        return output;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var (pa, pb, pc) = (Math.Abs(p - a), Math.Abs(p - b), Math.Abs(p - c));
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    // Bit by bit, as the PNG specification's sample code does.
    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc ^ 0xFFFFFFFFu;
    }
}
