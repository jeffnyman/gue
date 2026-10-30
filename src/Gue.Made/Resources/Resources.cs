using System.Buffers.Binary;
using System.Text;
using Gue.Core.Graphics;
using Gue.Made.Graphics;

namespace Gue.Made.Resources;

/// <summary>A resource decoded from its bytes. Port of the resource classes in <c>made/resource.cpp</c>.</summary>
public abstract class Resource
{
    public abstract void Load(ReadOnlySpan<byte> source);
}

/// <summary>A picture (<c>FLEX</c>): an 8-bit image and, for backgrounds, the palette that goes with it.</summary>
public sealed class PictureResource : Resource
{
    private const int RawHeaderSize = 18;

    public Surface8 Picture { get; private set; } = null!;

    /// <summary>The picture's own colours, or empty when it uses the current palette.</summary>
    public Rgb[] Palette { get; private set; } = [];

    public bool HasPalette { get; private set; }

    public override void Load(ReadOnlySpan<byte> source)
    {
        if (BinaryPrimitives.ReadUInt32BigEndian(source) == ('F' << 24 | 'l' << 16 | 'e' << 8 | 'x'))
        {
            LoadChunked(source);
        }
        else
        {
            LoadRaw(source);
        }
    }

    /// <summary>The "raw" picture of Return to Zork, LGOP2, The Manhole N&amp;E and Rodney's Funscreen.</summary>
    private void LoadRaw(ReadOnlySpan<byte> source)
    {
        HasPalette = source[0] != 0;
        byte cmdFlags = source[1];
        byte pixelFlags = source[2];
        byte maskFlags = source[3];
        int cmdOffs = BinaryPrimitives.ReadUInt16LittleEndian(source[4..]);
        int pixelOffs = BinaryPrimitives.ReadUInt16LittleEndian(source[6..]);
        int maskOffs = BinaryPrimitives.ReadUInt16LittleEndian(source[8..]);
        int lineSize = BinaryPrimitives.ReadUInt16LittleEndian(source[10..]);
        int width = BinaryPrimitives.ReadUInt16LittleEndian(source[14..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(source[16..]);

        if (HasPalette)
        {
            Palette = ReadPalette(source.Slice(RawHeaderSize, (cmdOffs - RawHeaderSize) / 3 * 3));
        }

        Picture = new Surface8(width, height);
        ImageDecoder.DecompressImage(source, Picture, cmdOffs, pixelOffs, maskOffs, lineSize, cmdFlags, pixelFlags, maskFlags);
    }

    /// <summary>The "chunked" picture of The Manhole EGA. Return to Zork does not use it.</summary>
    private void LoadChunked(ReadOnlySpan<byte> source)
    {
        byte cmdFlags = 0, pixelFlags = 0, maskFlags = 0;
        int cmdOffs = 0, pixelOffs = 0, maskOffs = 0;
        int lineSize = 0, width = 0, height = 0;

        int pos = 36; // the "Flex" header
        while (pos + 8 <= source.Length)
        {
            uint chunkType = BinaryPrimitives.ReadUInt32BigEndian(source[pos..]);
            int chunkSize = (int)BinaryPrimitives.ReadUInt32BigEndian(source[(pos + 4)..]);
            pos += 8;

            switch (ResourceType.Name(chunkType))
            {
                case "Rect":
                    height = BinaryPrimitives.ReadUInt16BigEndian(source[(pos + 4)..]);
                    width = BinaryPrimitives.ReadUInt16BigEndian(source[(pos + 6)..]);
                    pos += 8;
                    break;
                case "fMap":
                    lineSize = BinaryPrimitives.ReadUInt16BigEndian(source[pos..]);
                    cmdFlags = source[pos + 13];
                    cmdOffs = pos + 14;
                    pos += chunkSize;
                    break;
                case "fLCo":
                    pixelFlags = source[pos + 9];
                    pixelOffs = pos + 10;
                    pos += chunkSize;
                    break;
                case "fPix":
                    maskFlags = source[pos + 9];
                    maskOffs = pos + 10;
                    pos += chunkSize;
                    break;
                case "fGCo":
                    HasPalette = true;
                    Palette = ReadPalette(source.Slice(pos, chunkSize / 3 * 3));
                    pos += chunkSize / 3 * 3;
                    break;
                default:
                    throw new InvalidDataException($"PictureResource: invalid chunk {chunkType:X8} at {pos - 8:X8}.");
            }
        }

        if (cmdOffs == 0 || pixelOffs == 0 || lineSize == 0 || width == 0 || height == 0)
        {
            throw new InvalidDataException("PictureResource: one or more chunks or parameters are missing.");
        }

        Picture = new Surface8(width, height);
        ImageDecoder.DecompressImage(source, Picture, cmdOffs, pixelOffs, maskOffs, lineSize, cmdFlags, pixelFlags, maskFlags);
    }

    private static Rgb[] ReadPalette(ReadOnlySpan<byte> rgb)
    {
        var colors = new Rgb[rgb.Length / 3];
        for (int i = 0; i < colors.Length; i++)
        {
            colors[i] = new Rgb(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]);
        }

        return colors;
    }
}

/// <summary>An animation (<c>ANIM</c>): frames of one size, each a delta over a blank surface.</summary>
public sealed class AnimationResource : Resource
{
    private readonly List<Surface8> _frames = [];

    public ushort Flags { get; private set; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public int Count => _frames.Count;

    /// <summary>A frame; an index past the end gives the last frame, as ScummVM does (with a warning).</summary>
    public Surface8 GetFrame(int index) => (uint)index < (uint)_frames.Count ? _frames[index] : _frames[^1];

    public override void Load(ReadOnlySpan<byte> source)
    {
        Flags = BinaryPrimitives.ReadUInt16LittleEndian(source[10..]);
        Width = BinaryPrimitives.ReadInt16LittleEndian(source[12..]);
        Height = BinaryPrimitives.ReadInt16LittleEndian(source[14..]);
        int frameCount = BinaryPrimitives.ReadUInt16LittleEndian(source[20..]);

        for (int i = 0; i < frameCount; i++)
        {
            int frameOffs = (int)BinaryPrimitives.ReadUInt32LittleEndian(source[(26 + i * 4)..]);
            var frame = source[frameOffs..];

            int frameWidth = BinaryPrimitives.ReadUInt16LittleEndian(frame[8..]);
            int frameHeight = BinaryPrimitives.ReadUInt16LittleEndian(frame[10..]);
            int cmdOffs = BinaryPrimitives.ReadUInt16LittleEndian(frame[12..]);
            int pixelOffs = BinaryPrimitives.ReadUInt16LittleEndian(frame[16..]);
            int maskOffs = BinaryPrimitives.ReadUInt16LittleEndian(frame[20..]);
            int lineSize = BinaryPrimitives.ReadUInt16LittleEndian(frame[24..]);

            var surface = new Surface8(frameWidth, frameHeight);
            ImageDecoder.DecompressImage(frame, surface, cmdOffs, pixelOffs, maskOffs, lineSize, 0, 0, 0, (Flags & 1) != 0);
            _frames.Add(surface);
        }
    }
}

/// <summary>A string table (<c>MENU</c>). Strings keep their DOS bytes, one char per byte.</summary>
public sealed class MenuResource : Resource
{
    private readonly List<string> _strings = [];

    public int Count => _strings.Count;

    public string? GetString(int index) => (uint)index < (uint)_strings.Count ? _strings[index] : null;

    public override void Load(ReadOnlySpan<byte> source)
    {
        _strings.Clear();
        int count = BinaryPrimitives.ReadUInt16LittleEndian(source[4..]); // after "MENU"
        for (int i = 0; i < count; i++)
        {
            int offs = BinaryPrimitives.ReadUInt16LittleEndian(source[(6 + i * 2)..]);
            _strings.Add(ReadCString(source[offs..]));
        }
    }

    internal static string ReadCString(ReadOnlySpan<byte> source)
    {
        int end = source.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? source : source[..end]);
    }
}

/// <summary>
/// A bitmap font (<c>FONT</c>): a height byte, then characters 28 to 255, each a width byte and
/// one byte of pixels (high bit leftmost) per row.
/// </summary>
public sealed class FontResource : Resource
{
    private byte[] _data = [];

    public int Height => _data[0];

    public override void Load(ReadOnlySpan<byte> source) => _data = source.ToArray();

    public int GetCharWidth(int c) => CharOffset(c) is { } offset ? _data[offset] : 0;

    /// <summary>The character's rows, one byte each, or empty for a character the font lacks.</summary>
    public ReadOnlySpan<byte> GetChar(int c) => CharOffset(c) is { } offset ? _data.AsSpan(offset + 1, Height) : [];

    /// <summary>
    /// The original passes each <c>char</c> on as an unsigned number; chars are signed, so bytes of
    /// 0x80 and up come out huge and count as zero width. That is kept.
    /// </summary>
    public int GetTextWidth(string? text)
    {
        int width = 0;
        foreach (char c in text ?? string.Empty)
        {
            if ((sbyte)c >= 0)
            {
                width += GetCharWidth(c);
            }
        }

        return width;
    }

    private int? CharOffset(int c)
    {
        if (c < 28 || c > 255)
        {
            return null;
        }

        int offset = 1 + (c - 28) * (Height + 1);
        return offset + Height < _data.Length ? offset : null;
    }
}

/// <summary>Bytes kept as they are: XMIDI and MIDI music, and sounds until the sound decoder is ported.</summary>
public sealed class GenericResource : Resource
{
    public byte[] Data { get; private set; } = [];

    public override void Load(ReadOnlySpan<byte> source) => Data = source.ToArray();
}
