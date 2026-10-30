using System.Buffers.Binary;
using Gue.Core.Graphics;

namespace Gue.Made.Graphics;

/// <summary>
/// The MADE picture codecs, port of ScummVM's <c>made/graphics.cpp</c>. Pictures are coded in
/// 4x4 blocks: a 2-bit command per block picks one colour, two colours and a 16-bit mask, four
/// colours and a 32-bit mask, or (for pictures) 16 literal pixels and (for delta frames) a skip.
/// </summary>
public static class ImageDecoder
{
    private static readonly int[] BlockOffsets =
    [
        0, 1, 2, 3,
        320, 321, 322, 323,
        640, 641, 642, 643,
        960, 961, 962, 963,
    ];

    /// <summary>
    /// Reads pixels (a byte each, or a nibble each in nibble mode) and mask words. Reading past
    /// the end gives zero: the original read whatever memory followed.
    /// </summary>
    private ref struct ValueReader(ReadOnlySpan<byte> buffer, int position, bool nibbleMode)
    {
        private readonly ReadOnlySpan<byte> _buffer = buffer;
        private int _position = position;
        private bool _nibbleSwitch;

        public byte ReadPixel()
        {
            byte value;
            if (nibbleMode)
            {
                if (_nibbleSwitch)
                {
                    value = (byte)((At(_position) >> 4) & 0x0F);
                    _position++;
                }
                else
                {
                    value = (byte)(At(_position) & 0x0F);
                }

                _nibbleSwitch = !_nibbleSwitch;
            }
            else
            {
                value = At(_position);
                _position++;
            }

            return value;
        }

        public ushort ReadUInt16()
        {
            var value = (ushort)(At(_position) | At(_position + 1) << 8);
            _position += 2;
            return value;
        }

        public uint ReadUInt32()
        {
            uint value = ReadUInt16();
            return value | (uint)ReadUInt16() << 16;
        }

        public void ResetNibbleSwitch() => _nibbleSwitch = false;

        private readonly byte At(int index) => (uint)index < (uint)_buffer.Length ? _buffer[index] : (byte)0;
    }

    /// <summary>
    /// Decodes a picture or animation frame into <paramref name="surface"/>. The offsets are
    /// relative to the start of <paramref name="source"/>. A delta frame leaves the pixels its
    /// blocks do not set (colour 0) as they were.
    /// </summary>
    public static void DecompressImage(ReadOnlySpan<byte> source, Surface8 surface, int cmdOffs, int pixelOffs, int maskOffs,
        int lineSize, byte cmdFlags, byte pixelFlags, byte maskFlags, bool deltaFrame = false)
    {
        int width = surface.Width;
        int height = surface.Height;

        int cmdPos = cmdOffs;
        var maskReader = new ValueReader(source, maskOffs, (maskFlags & 2) != 0);
        var pixelReader = new ValueReader(source, pixelOffs, (pixelFlags & 2) != 0);

        if (maskFlags != 0 && maskFlags != 2 && pixelFlags != 0 && pixelFlags != 2 && cmdFlags != 0)
        {
            throw new InvalidDataException($"decompressImage: unsupported flags cmd {cmdFlags:X2}, mask {maskFlags:X2}, pixel {pixelFlags:X2}.");
        }

        var destination = surface.Pixels;
        int destPos = 0;

        Span<byte> lineBuf = stackalloc byte[640 * 4];
        Span<byte> bitBuf = stackalloc byte[40];

        int bitBufLastOfs = (((lineSize + 1) >> 1) << 1) - 2;
        int bitBufLastCount = ((width + 3) >> 2) & 7;
        if (bitBufLastCount == 0)
        {
            bitBufLastCount = 8;
        }

        while (height > 0)
        {
            int drawDestOfs = 0;

            lineBuf.Clear();
            bitBuf.Clear();
            source.Slice(cmdPos, Math.Min(lineSize, source.Length - cmdPos)).CopyTo(bitBuf);
            cmdPos += lineSize;

            for (int bitBufOfs = 0; bitBufOfs < lineSize; bitBufOfs += 2)
            {
                int bits = BinaryPrimitives.ReadUInt16LittleEndian(bitBuf[bitBufOfs..]);
                int bitCount = bitBufOfs == bitBufLastOfs ? bitBufLastCount : 8;

                for (int curCmd = 0; curCmd < bitCount; curCmd++)
                {
                    int cmd = bits & 3;
                    bits >>= 2;

                    switch (cmd)
                    {
                        case 0:
                        {
                            byte pixel = pixelReader.ReadPixel();
                            for (int i = 0; i < 16; i++)
                            {
                                lineBuf[drawDestOfs + BlockOffsets[i]] = pixel;
                            }

                            break;
                        }

                        case 1:
                        {
                            byte p0 = pixelReader.ReadPixel();
                            byte p1 = pixelReader.ReadPixel();
                            uint mask = maskReader.ReadUInt16();
                            for (int i = 0; i < 16; i++)
                            {
                                lineBuf[drawDestOfs + BlockOffsets[i]] = (mask & 1) != 0 ? p1 : p0;
                                mask >>= 1;
                            }

                            break;
                        }

                        case 2:
                        {
                            Span<byte> pixels = [pixelReader.ReadPixel(), pixelReader.ReadPixel(), pixelReader.ReadPixel(), pixelReader.ReadPixel()];
                            uint mask = maskReader.ReadUInt32();
                            for (int i = 0; i < 16; i++)
                            {
                                lineBuf[drawDestOfs + BlockOffsets[i]] = pixels[(int)(mask & 3)];
                                mask >>= 2;
                            }

                            break;
                        }

                        default:
                            if (!deltaFrame)
                            {
                                // EGA pictures: the pixels start at a new byte, and they come from the mask stream
                                maskReader.ResetNibbleSwitch();
                                for (int i = 0; i < 16; i++)
                                {
                                    lineBuf[drawDestOfs + BlockOffsets[i]] = maskReader.ReadPixel();
                                }
                            }

                            break;
                    }

                    drawDestOfs += 4;
                }
            }

            for (int y = 0; y < 4 && height > 0; y++, height--)
            {
                var line = lineBuf.Slice(y * 320, width);
                var row = destination.AsSpan(destPos, width);
                if (deltaFrame)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (line[x] != 0)
                        {
                            row[x] = line[x];
                        }
                    }
                }
                else
                {
                    line.CopyTo(row);
                }

                destPos += surface.Pitch;
            }
        }
    }

    /// <summary>
    /// Decodes a PMV movie frame. Each of the three streams may be run-length coded (flag bit 0);
    /// command 3 leaves its block as it was.
    /// </summary>
    public static void DecompressMovieImage(ReadOnlySpan<byte> source, Surface8 surface, int width, int height,
        int cmdOffs, int pixelOffs, int maskOffs, int cmdSize, int pixelSize, int maskSize, int lineSize,
        int cmdFlags, int pixelFlags, int maskFlags)
    {
        if ((maskFlags & ~1) != 0 || (pixelFlags & ~1) != 0 || (cmdFlags & ~1) != 0)
        {
            throw new InvalidDataException($"decompressMovieImage: unsupported flags cmd {cmdFlags:X2}, mask {maskFlags:X2}, pixel {pixelFlags:X2}.");
        }

        var cmdBuffer = Stream(source, cmdOffs, cmdSize, cmdFlags);
        var pixelBuffer = Stream(source, pixelOffs, pixelSize, pixelFlags);
        var maskBuffer = Stream(source, maskOffs, maskSize, maskFlags);

        var destination = surface.Pixels;
        int stride = surface.Width;
        int bx = 0, by = 0, bw = (width + 3) / 4 * 4;

        Span<byte> bitBuf = stackalloc byte[40];
        Span<byte> pixels = stackalloc byte[4];
        Span<byte> block = stackalloc byte[16];

        int bitBufLastOfs = (((lineSize + 1) >> 1) << 1) - 2;
        int bitBufLastCount = ((width + 3) >> 2) & 7;
        if (bitBufLastCount == 0)
        {
            bitBufLastCount = 8;
        }

        int cmdPos = 0, pixelPos = 0, maskPos = 0;
        for (int row = 0; row < height; row += 4)
        {
            bitBuf.Clear();
            cmdBuffer.AsSpan(cmdPos, Math.Min(lineSize, cmdBuffer.Length - cmdPos)).CopyTo(bitBuf);
            cmdPos += lineSize;

            for (int bitBufOfs = 0; bitBufOfs < lineSize; bitBufOfs += 2)
            {
                int bits = BinaryPrimitives.ReadUInt16LittleEndian(bitBuf[bitBufOfs..]);
                int bitCount = bitBufOfs == bitBufLastOfs ? bitBufLastCount : 8;

                for (int curCmd = 0; curCmd < bitCount; curCmd++)
                {
                    int cmd = bits & 3;
                    bits >>= 2;

                    switch (cmd)
                    {
                        case 0:
                            block.Fill(pixelBuffer[pixelPos++]);
                            break;

                        case 1:
                        {
                            pixels[0] = pixelBuffer[pixelPos++];
                            pixels[1] = pixelBuffer[pixelPos++];
                            uint mask = BinaryPrimitives.ReadUInt16LittleEndian(maskBuffer.AsSpan(maskPos));
                            maskPos += 2;
                            for (int i = 0; i < 16; i++)
                            {
                                block[i] = pixels[(int)(mask & 1)];
                                mask >>= 1;
                            }

                            break;
                        }

                        case 2:
                        {
                            pixelBuffer.AsSpan(pixelPos, 4).CopyTo(pixels);
                            pixelPos += 4;
                            uint mask = BinaryPrimitives.ReadUInt32LittleEndian(maskBuffer.AsSpan(maskPos));
                            maskPos += 4;
                            for (int i = 0; i < 16; i++)
                            {
                                block[i] = pixels[(int)(mask & 3)];
                                mask >>= 2;
                            }

                            break;
                        }

                        default:
                            // skip: a delta frame keeps the block
                            break;
                    }

                    if (cmd != 3)
                    {
                        int maxW = Math.Min(4, width - bx);
                        int maxH = Math.Min(4, height - by);
                        for (int yc = 0; yc < maxH; yc++)
                        {
                            block.Slice(yc * 4, maxW).CopyTo(destination.AsSpan((by + yc) * stride + bx, maxW));
                        }
                    }

                    bx += 4;
                    if (bx >= bw)
                    {
                        bx = 0;
                        by += 4;
                    }
                }
            }
        }
    }

    private static byte[] Stream(ReadOnlySpan<byte> source, int offset, int size, int flags)
        => (flags & 1) != 0 ? RleDecompress(source.Slice(offset, size)) : source[offset..].ToArray();

    /// <summary>PackBits: a count below 0x80 copies count + 1 bytes, otherwise repeats the next byte 257 - count times.</summary>
    internal static byte[] RleDecompress(ReadOnlySpan<byte> source)
    {
        var dest = new List<byte>(source.Length * 2);
        int pos = 0;
        while (pos < source.Length)
        {
            int count = source[pos++];
            if (count < 0x80)
            {
                for (count++; count > 0 && pos < source.Length; count--)
                {
                    dest.Add(source[pos++]);
                }
            }
            else if (pos < source.Length)
            {
                byte value = source[pos++];
                for (count = 257 - count; count > 0; count--)
                {
                    dest.Add(value);
                }
            }
        }

        return [.. dest];
    }
}
