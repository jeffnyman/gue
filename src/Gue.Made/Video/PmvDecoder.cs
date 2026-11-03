using System.Buffers.Binary;
using Gue.Core.Graphics;
using Gue.Made.Graphics;
using Gue.Made.Sound;

namespace Gue.Made.Video;

/// <summary>
/// Reads a PMV movie, the decoding half of ScummVM's <c>PmvPlayer</c> (<c>made/pmvplayer.cpp</c>).
/// A PMV is a "MOVE" file: an "MHED" header with the frame count, rate, sound frequency and first
/// palette, then one "MFRM" chunk per frame holding any of a sound chunk, a palette change and an
/// image in the movie block format. Images are deltas over the previous frame.
/// </summary>
internal sealed class PmvDecoder : IDisposable
{
    private const uint Move = 'M' << 24 | 'O' << 16 | 'V' << 8 | 'E';
    private const uint Mhed = 'M' << 24 | 'H' << 16 | 'E' << 8 | 'D';
    private const uint Mfrm = 'M' << 24 | 'F' << 16 | 'R' << 8 | 'M';

    private readonly Stream _stream;
    private readonly SoundDecoderData _soundDecoderData = new();
    private byte[] _frameData = [];

    private PmvDecoder(Stream stream)
    {
        _stream = stream;
    }

    public uint FrameCount { get; private set; }

    /// <summary>The frame the next <see cref="DecodeFrame"/> reads, counting from 0.</summary>
    public uint FrameNumber { get; set; }

    /// <summary>Milliseconds per frame, from the frames per second the file gives.</summary>
    public int FrameDelay { get; private set; }

    /// <summary>11127 or 22254 Hz, the Macintosh rates.</summary>
    public int SoundFreq { get; private set; }

    /// <summary>The palette as 768 RGB bytes; frames may change it.</summary>
    public byte[] Palette { get; } = new byte[768];

    /// <summary>The latest image; null until a frame has one.</summary>
    public Surface8? Surface { get; private set; }

    /// <summary>True once a read has run past the end of the file, as ScummVM's eos.</summary>
    public bool EndOfStream { get; private set; }

    /// <summary>Opens a movie, or returns null (with the reason) when the stream is not one.</summary>
    public static PmvDecoder? Open(Stream stream, out string? error)
    {
        var decoder = new PmvDecoder(stream);
        error = decoder.ReadHeader();
        if (error is null)
        {
            return decoder;
        }

        decoder.Dispose();
        return null;
    }

    private string? ReadHeader()
    {
        if (ReadChunk(out _) != Move)
        {
            return "Unexpected PMV video header, expected 'MOVE'";
        }

        if (ReadChunk(out _) != Mhed)
        {
            return "Unexpected PMV video header, expected 'MHED'";
        }

        Span<byte> header = stackalloc byte[18 + 40];
        if (!ReadExactly(header))
        {
            return "PMV header cut short";
        }

        // a word (98 + streams), 4 bytes, the frame count, a word ("low speed frameskip"), the
        // sound frequency, frames per second, the stream count, and 20 stream types
        FrameCount = BinaryPrimitives.ReadUInt32LittleEndian(header[6..]);
        SoundFreq = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]);
        int fps = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        FrameDelay = fps == 0 ? 0 : 1000 / fps;

        return ReadExactly(Palette) ? null : "PMV palette cut short";
    }

    /// <summary>
    /// Decodes the next frame: its image into <see cref="Surface"/>, its palette changes into
    /// <see cref="Palette"/>. Returns the frame's sound as unsigned 8-bit samples (empty for
    /// none), or null when there is no frame to read.
    /// </summary>
    public byte[]? DecodeFrame(out bool paletteChanged, out bool imageChanged)
    {
        paletteChanged = imageChanged = false;

        if (ReadChunk(out uint chunkSize) != Mfrm)
        {
            return null;
        }

        if (_frameData.Length < chunkSize)
        {
            _frameData = new byte[chunkSize];
        }

        var frame = _frameData.AsSpan(0, (int)chunkSize);
        if (!ReadExactly(frame) || EndOfStream)
        {
            return null;
        }

        // offsets count from the start of the chunk, 8 bytes before its data
        int soundChunkOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian(frame[8..]);
        int imageDataOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian(frame[12..]);
        int palChunkOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian(frame[16..]);

        byte[] sound = [];
        if (soundChunkOfs != 0)
        {
            var audioData = frame[(soundChunkOfs - 8)..];
            int soundChunkSize = BinaryPrimitives.ReadUInt16LittleEndian(audioData[4..]);
            int chunkCount = BinaryPrimitives.ReadUInt16LittleEndian(audioData[6..]);
            sound = new byte[chunkCount * soundChunkSize];
            sound.AsSpan().Fill(0x80);
            SoundDecoder.Decompress(audioData[8..], sound, soundChunkSize, chunkCount, decoderData: _soundDecoderData);
        }

        if (palChunkOfs != 0)
        {
            var palData = frame[(palChunkOfs - 8)..];
            int palSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(palData[4..]);
            DecompressPalette(palData.Slice(8, Math.Min(palSize, palData.Length - 8)), Palette);
            paletteChanged = true;
        }

        if (imageDataOfs != 0)
        {
            var imageData = frame[(imageDataOfs - 8)..];
            int imageChunkSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(imageData) + 4;
            int width = BinaryPrimitives.ReadUInt16LittleEndian(imageData[8..]);
            int height = BinaryPrimitives.ReadUInt16LittleEndian(imageData[10..]);
            int cmdOffs = BinaryPrimitives.ReadUInt16LittleEndian(imageData[12..]);
            int cmdFlags = BinaryPrimitives.ReadUInt16LittleEndian(imageData[14..]);
            int pixelOffs = BinaryPrimitives.ReadUInt16LittleEndian(imageData[16..]);
            int pixelFlags = BinaryPrimitives.ReadUInt16LittleEndian(imageData[18..]);
            int maskOffs = BinaryPrimitives.ReadUInt16LittleEndian(imageData[20..]);
            int maskFlags = BinaryPrimitives.ReadUInt16LittleEndian(imageData[22..]);
            int lineSize = BinaryPrimitives.ReadUInt16LittleEndian(imageData[24..]);

            // a frame larger than the first gets a fresh surface, as ScummVM does (with a warning)
            if (Surface is null || Surface.Width < width || Surface.Height < height)
            {
                Surface = new Surface8(width, height);
            }

            ImageDecoder.DecompressMovieImage(imageData, Surface, width, height, cmdOffs, pixelOffs, maskOffs,
                pixelOffs - cmdOffs, maskOffs - pixelOffs, imageChunkSize - maskOffs, lineSize,
                cmdFlags, pixelFlags, maskFlags);
            imageChanged = true;
        }

        return sound;
    }

    public void Dispose() => _stream.Dispose();

    /// <summary>Runs of colours: a count less one and a first entry, then the RGB triples; 255, 255 ends it.</summary>
    internal static void DecompressPalette(ReadOnlySpan<byte> palData, Span<byte> outPal)
    {
        int pos = 0;
        while (pos + 2 <= palData.Length)
        {
            int count = palData[pos++];
            int entry = palData[pos++];
            if (count == 255 && entry == 255)
            {
                break;
            }

            int bytes = Math.Min((count + 1) * 3, Math.Min(palData.Length - pos, outPal.Length - entry * 3));
            palData.Slice(pos, bytes).CopyTo(outPal[(entry * 3)..]);
            pos += (count + 1) * 3;
        }
    }

    /// <summary>A chunk's type (big-endian tag) and size (little-endian); 0 past the end.</summary>
    private uint ReadChunk(out uint size)
    {
        Span<byte> header = stackalloc byte[8];
        size = 0;
        if (!ReadExactly(header))
        {
            return 0;
        }

        size = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        return BinaryPrimitives.ReadUInt32BigEndian(header);
    }

    private bool ReadExactly(Span<byte> buffer)
    {
        int read = _stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (read < buffer.Length)
        {
            EndOfStream = true;
            return false;
        }

        return true;
    }
}
