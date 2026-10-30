using System.Buffers.Binary;
using Gue.ZVision.Graphics;
using Gue.ZVision.Video;

namespace Gue.ZVision.Tests;

/// <summary>The TrueMotion 1 frames of the games' AVIs, on hand-built frames and on the real data, which the real-data tests skip without.</summary>
public class TrueMotion1Tests
{
    // pc_tbl2's rows: 207 has the one delta pair 0x00 (nothing), 223 the one pair 0x22 (Y +1 for
    // both pixels, or blue and red +1 as a C delta); each is a whole group, so every predictor
    // reads the next index
    private const byte Nothing = 207;
    private const byte Plus = 223;

    // a pair's Y +1 in 565 is blue +1, green +2, red +1; in 555 each is one more step
    private const ushort Y1 = 0x0421;
    private const ushort Y2 = 0x0842;
    private const ushort Y3 = 0x0C63;
    private const ushort Y4 = 0x1084;

    [Fact]
    public void TheHeaderIsUnscrambledAndAKeyFrameAddsUpItsDeltas()
    {
        // 4x4 blocks (type 1): C-Y-Y on the block's first row, Y-Y on the others; each row adds to
        // the one above, each pair to the running sum along the row
        var decoder = new TrueMotion1Decoder();
        var frame = decoder.DecodeFrame(Frame(1, 4, 4, [Nothing, Plus, Plus, Nothing, Nothing, Plus, Nothing, Nothing, Nothing, Nothing]));
        Assert.NotNull(frame);
        Assert.Equal((4, 4), (frame.Width, frame.Height));
        Assert.Equal(new ushort[] { Y1, Y1, Y2, Y2 }, Row(frame, 0));
        Assert.Equal(new ushort[] { Y1, Y1, Y2, Y2 }, Row(frame, 1));
        Assert.Equal(new ushort[] { Y2, Y2, Y3, Y3 }, Row(frame, 2));
        Assert.Equal(new ushort[] { Y2, Y2, Y3, Y3 }, Row(frame, 3));

        // a C delta of +1 is red and blue only: 565 green 2 then 4 is 555 green 1 then 2
        frame = decoder.DecodeFrame(Frame(1, 4, 4, [Plus, Plus, Plus, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing, Nothing]));
        Assert.Equal(new ushort[] { 0x0822, 0x0822, 0x0C43, 0x0C43 }, Row(frame!, 0));
    }

    [Fact]
    public void AnInterFrameKeepsTheUnchangedBlocksAndPredictsOnFromThem()
    {
        var decoder = new TrueMotion1Decoder();
        var key = decoder.DecodeFrame(Frame(1, 8, 4, [Nothing, Plus, Plus, Nothing, Plus, Plus, .. Enumerable.Repeat(Nothing, 13)]));
        Assert.NotNull(key);
        for (int y = 0; y < 4; y++)
        {
            Assert.Equal(new ushort[] { Y1, Y1, Y2, Y2, Y3, Y3, Y4, Y4 }, Row(key, y));
        }

        // both blocks' change bits set: nothing changes, and the same surface comes back
        var same = decoder.DecodeFrame(Frame(1, 8, 4, [0x03, Nothing], version: 2, headerType: 2, flags: 1 << 3));
        Assert.Same(key, same);
        Assert.Equal(new ushort[] { Y1, Y1, Y2, Y2, Y3, Y3, Y4, Y4 }, Row(same!, 3));

        // the first block kept, the second given no deltas: it carries on from the kept block's
        // right-hand pair
        var inter = decoder.DecodeFrame(Frame(1, 8, 4, [0x01, .. Enumerable.Repeat(Nothing, 10)], version: 2, headerType: 2, flags: 1 << 3));
        for (int y = 0; y < 4; y++)
        {
            Assert.Equal(new ushort[] { Y1, Y1, Y2, Y2, Y2, Y2, Y2, Y2 }, Row(inter!, y));
        }
    }

    [Fact]
    public void FramesWithoutAPictureGiveNullAndKeepTheLastOne()
    {
        var decoder = new TrueMotion1Decoder();
        var key = decoder.DecodeFrame(Frame(1, 4, 4, [Nothing, Plus, Plus, .. Enumerable.Repeat(Nothing, 7)]));
        Assert.NotNull(key);

        // a header too small, a frame of no change (type 0), a 24-bit frame (type 10), a sprite
        // frame, vector table 0
        var small = Frame(1, 4, 4, [Nothing]);
        small[0] = 0x0F;
        Assert.Null(decoder.DecodeFrame(small));
        Assert.Null(decoder.DecodeFrame([]));
        Assert.Null(decoder.DecodeFrame(Frame(0, 4, 4, [Nothing])));
        Assert.Null(decoder.DecodeFrame(Frame(10, 4, 4, [Nothing])));
        Assert.Null(decoder.DecodeFrame(Frame(1, 4, 4, [Nothing], version: 2, headerType: 2, flags: 1 << 5)));
        Assert.Null(decoder.DecodeFrame(Frame(2, 4, 4, [Nothing], vectable: 0)));

        // ScummVM's interpolated frames: narrow, tall and an old header type
        Assert.Null(decoder.DecodeFrame(Frame(1, 176, 216, [Nothing])));

        var kept = decoder.DecodeFrame(Frame(1, 4, 4, [0x01, Nothing], version: 2, headerType: 2, flags: 1 << 3));
        Assert.Same(key, kept);
        Assert.Equal(new ushort[] { Y1, Y1, Y2, Y2 }, Row(kept!, 3));
    }

    [Fact]
    public void AnIndexStreamThatRunsOutEndsTheFrameThere()
    {
        // ScummVM stops with an error; here the first row is decoded and the rest stays black
        var decoder = new TrueMotion1Decoder();
        var frame = decoder.DecodeFrame(Frame(1, 4, 4, [Nothing, Plus, Plus, Nothing]));
        Assert.NotNull(frame);
        Assert.Equal(new ushort[] { Y1, Y1, Y2, Y2 }, Row(frame, 0));
        Assert.Equal(new ushort[4], Row(frame, 1));
        Assert.Equal(new ushort[4], Row(frame, 3));
    }

    [Fact]
    public void NemesisSafeAnimationDecodesToAPicture()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // ac4g's safe: 176x216, key frames and inter frames by turns
        var game = new Game(path, "znemesis");
        var (width, height, chunks) = ReadAvi(game.Engine.Files.OpenFile("ac4ga11c.avi")!);
        Assert.Equal((176, 216), (width, height));
        Assert.True(chunks.Count >= 40);

        var decoder = new TrueMotion1Decoder();
        ushort[]? first = null;
        ushort[]? previous = null;
        for (int i = 0; i < 12; i++)
        {
            var frame = decoder.DecodeFrame(chunks[i]);
            Assert.NotNull(frame);
            Assert.Equal((width, height), (frame.Width, frame.Height));
            var pixels = frame.Data.ToArray();

            // a picture: many colours (it is mostly greys), and not one colour over a quarter of it
            Assert.True(pixels.Distinct().Count() > 100);
            Assert.True(pixels.GroupBy(p => p).Max(g => g.Count()) < pixels.Length / 4);

            // each frame changes part of the one before, not all of it
            if (previous is not null)
            {
                int changed = pixels.Zip(previous).Count(p => p.First != p.Second);
                Assert.InRange(changed, 1, pixels.Length * 3 / 4);
            }

            first ??= pixels;
            previous = pixels;
        }

        Assert.NotEqual(first, previous);
    }

    [Theory]
    [InlineData("zork-nemesis", "znemesis")]
    [InlineData("ZGI_DVD.iso", "zgi")]
    public void EveryAviFrameDecodes(string library, string gameId)
    {
        if (GameLibrary.Path(library) is not { } path)
        {
            return;
        }

        var game = new Game(path, gameId);
        var files = game.Engine.Files;
        var names = files.EnumerateFiles().Select(f => f.Name).Where(n => n.EndsWith(".avi", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(names.Count > 100, $"{names.Count} AVIs");
        var problems = new List<string>();
        int noChange = 0;
        foreach (var name in names)
        {
            var (width, height, chunks) = ReadAvi(files.OpenFile(name)!);
            Assert.NotEmpty(chunks);
            var decoder = new TrueMotion1Decoder();
            (int, int)? size = null;
            for (int i = 0; i < chunks.Count; i++)
            {
                // the empty chunks and the short frames of no change (compression type 0 and the
                // like) give no picture
                var chunk = chunks[i];
                var frame = decoder.DecodeFrame(chunk);
                if (frame is null && i > 0 && (chunk.Length == 0 || (chunk.Length > 2 && (chunk[1] ^ chunk[2]) is 0 or 9 or 11 or 13 or 15)))
                {
                    noChange++;
                    continue;
                }

                // the frames' own headers give their size, which is not always the AVI's: the
                // movies shown at twice the size are half of it (u000a11c, the intro, is 256x160
                // in a 512x320 AVI), and vb5eac1c is 256x240 in a 260x240 one
                size ??= frame is null ? null : (frame.Width, frame.Height);
                if (frame is null || frame.Width > width || frame.Height > height || frame.Width * frame.Height == 0
                    || (frame.Width, frame.Height) != size)
                {
                    problems.Add($"{name}: frame {i}");
                    break;
                }
            }
        }

        Assert.Equal("", string.Join("; ", problems));
        Assert.True(noChange > 0);
    }

    /// <summary>
    /// A frame with a 16-byte header: the header's bytes are each the XOR of two in the frame, the
    /// last of them with the first byte after the header, so the frame is built back from there.
    /// The first byte gives the size turned three bits left; its bit 4 is not part of it and is
    /// set, as ScummVM takes a first byte under 0x10 as a bad header.
    /// </summary>
    private static byte[] Frame(int compression, int width, int height, byte[] data, int version = 1, int headerType = 0, int flags = 0, int vectable = 1)
    {
        const int headerSize = 16;
        var header = new byte[headerSize - 1];
        header[0] = (byte)compression;
        header[2] = (byte)vectable;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(3), (ushort)height);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(5), (ushort)width);
        header[9] = (byte)version;
        header[10] = (byte)headerType;
        header[11] = (byte)flags;

        var frame = new byte[headerSize + data.Length];
        data.CopyTo(frame, headerSize);
        for (int i = headerSize - 1; i >= 1; i--)
        {
            frame[i] = (byte)(header[i - 1] ^ frame[i + 1]);
        }

        frame[0] = (byte)((headerSize >> 3) | ((headerSize & 7) << 5) | 0x10);
        return frame;
    }

    private static ushort[] Row(Surface555 surface, int y) => surface.Row(y).ToArray();

    /// <summary>The main header's picture size and stream 0's video chunks in the movie list, in order.</summary>
    private static (int Width, int Height, List<byte[]> Chunks) ReadAvi(Stream stream)
    {
        using var memory = new MemoryStream();
        using (stream)
        {
            stream.CopyTo(memory);
        }

        var data = memory.ToArray();
        int width = 0, height = 0;
        var chunks = new List<byte[]>();
        void Walk(int pos, int end)
        {
            while (pos + 8 <= end)
            {
                string tag = System.Text.Encoding.ASCII.GetString(data, pos, 4);
                int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 4));
                int body = pos + 8;
                if (size < 0 || body + size > data.Length)
                {
                    return;
                }

                if (tag is "RIFF" or "LIST")
                {
                    Walk(body + 4, body + size);
                }
                else if (tag == "avih")
                {
                    width = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(body + 32));
                    height = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(body + 36));
                }
                else if (tag is "00dc" or "00db")
                {
                    chunks.Add(data.AsSpan(body, size).ToArray());
                }

                pos = body + size + (size & 1);
            }
        }

        Walk(0, data.Length);
        return (width, height, chunks);
    }
}
