using System.Buffers.Binary;

namespace Gue.Made.Sound;

/// <summary>How loud a chunk of a sound is, 0 to 4, from where it ends: what moves the mouths.</summary>
internal readonly record struct SoundEnergyItem(uint Position, byte Energy);

/// <summary>
/// Carries a decoder's state from one call to the next, for streams decoded in pieces (PMV
/// movie audio): ScummVM's <c>SoundDecoderData</c>.
/// </summary>
internal sealed class SoundDecoderData
{
    internal byte[] SoundBuffer { get; } = CreateBuffer();

    internal short PrevSample { get; set; }

    internal static byte[] CreateBuffer()
    {
        var buffer = new byte[1025];
        buffer.AsSpan().Fill(0x80);
        return buffer;
    }
}

/// <summary>
/// MADE's sound codec, port of <c>decompressSound</c> (<c>made/sound.cpp</c>). Sounds are chunks of
/// unsigned 8-bit samples, each chunk silence, a repeat of the last, raw, or a delta code with 2,
/// 4 or 16 steps; a chunk may also be stored at half or quarter length and stretched back.
/// </summary>
internal static class SoundDecoder
{
    private static readonly int[,] ModeValues =
    {
        { 2, 8, 0x01, 1 },
        { 4, 4, 0x03, 2 },
        { 16, 2, 0x0F, 4 },
    };

    /// <summary>
    /// Decodes <paramref name="chunkCount"/> chunks of <paramref name="chunkSize"/> samples. Returns
    /// the bytes of source it used. An unknown chunk type ends the sound there, as in the original.
    /// </summary>
    public static int Decompress(ReadOnlySpan<byte> source, Span<byte> dest, int chunkSize, int chunkCount,
        List<SoundEnergyItem>? soundEnergyArray = null, SoundDecoderData? decoderData = null)
    {
        Span<byte> deltaSoundBuffer = stackalloc byte[1024];
        Span<short> soundBuffer2 = stackalloc short[16];
        deltaSoundBuffer.Clear();

        soundEnergyArray?.Clear();

        var soundBuffer = decoderData?.SoundBuffer ?? SoundDecoderData.CreateBuffer();
        short prevSample = decoderData?.PrevSample ?? 0;
        uint position = 0;
        int src = 0;
        int dst = 0;

        while (chunkCount-- > 0)
        {
            int deltaType = source[src] >> 6;
            int workChunkSize = deltaType switch
            {
                1 => chunkSize / 2,
                2 => chunkSize / 4,
                _ => chunkSize,
            };

            int type = source[src++] & 0x0F;
            short workSample = prevSample;
            position += (uint)chunkSize;

            switch (type)
            {
                case 0: // silence
                    soundBuffer.AsSpan(0, workChunkSize).Fill(0x80);
                    workSample = 0;
                    soundEnergyArray?.Add(new SoundEnergyItem(position, 0));
                    break;

                case 1: // the last chunk again
                    break;

                case 2 or 3 or 4: // deltas from a table of 2, 4 or 16
                {
                    int byteCount = ModeValues[type - 2, 0];
                    int bitCount = ModeValues[type - 2, 1];
                    int bitMask = ModeValues[type - 2, 2];
                    int bitShift = ModeValues[type - 2, 3];
                    int ofs = 0;

                    for (int i = 0; i < byteCount; i++)
                    {
                        soundBuffer2[i] = (short)(source[src++] * 2 - 128);
                    }

                    while (ofs < workChunkSize)
                    {
                        int val = source[src++];
                        for (int i = 0; i < bitCount; i++)
                        {
                            workSample = (short)Math.Clamp(workSample + soundBuffer2[val & bitMask], -127, 127);
                            val >>= bitShift;
                            soundBuffer[ofs++] = (byte)(workSample + 128);
                        }
                    }

                    soundEnergyArray?.Add(new SoundEnergyItem(position, (byte)(type - 1)));
                    break;
                }

                case 5: // raw
                    source.Slice(src, workChunkSize).CopyTo(soundBuffer);
                    src += workChunkSize;
                    workSample = (short)(soundBuffer[workChunkSize - 1] - 128);
                    soundEnergyArray?.Add(new SoundEnergyItem(position, 4));
                    break;

                default:
                    return src;
            }

            if (deltaType > 0)
            {
                // ScummVM adds this value; the original read past the filled part of the buffer
                soundBuffer[workChunkSize] = soundBuffer[workChunkSize - 1];

                if (deltaType == 1)
                {
                    for (int i = 0; i < chunkSize - 1; i += 2)
                    {
                        int l = i / 2;
                        deltaSoundBuffer[i] = soundBuffer[l];
                        deltaSoundBuffer[i + 1] = (byte)((soundBuffer[l] + soundBuffer[l + 1]) / 2);
                    }
                }
                else if (deltaType == 2)
                {
                    for (int i = 0; i < chunkSize - 1; i += 4)
                    {
                        int l = i / 4;
                        deltaSoundBuffer[i] = soundBuffer[l];
                        deltaSoundBuffer[i + 2] = (byte)((soundBuffer[l] + soundBuffer[l + 1]) / 2);
                        deltaSoundBuffer[i + 1] = (byte)((deltaSoundBuffer[i + 2] + soundBuffer[l]) / 2);
                        deltaSoundBuffer[i + 3] = (byte)((deltaSoundBuffer[i + 2] + soundBuffer[l + 1]) / 2);
                    }
                }

                deltaSoundBuffer[..chunkSize].CopyTo(soundBuffer);
            }

            prevSample = workSample;
            soundBuffer.AsSpan(0, chunkSize).CopyTo(dest[dst..]);
            dst += chunkSize;
        }

        if (decoderData is not null)
        {
            decoderData.PrevSample = prevSample;
        }

        return src;
    }
}

/// <summary>A sound (<c>SNDS</c>), decoded to unsigned 8-bit samples, with its energy table.</summary>
internal sealed class SoundResource : Resources.Resource
{
    public byte[] Samples { get; private set; } = [];

    public List<SoundEnergyItem> Energy { get; } = [];

    public override void Load(ReadOnlySpan<byte> source)
    {
        // an IFF-like header: type, size, then (16-bit) chunk count and chunk size
        int chunkCount = BinaryPrimitives.ReadUInt16LittleEndian(source[8..]);
        int chunkSize = BinaryPrimitives.ReadUInt16LittleEndian(source[12..]);

        // silence where an unknown chunk type cut the sound short (ScummVM leaves the memory as it was)
        Samples = new byte[chunkCount * chunkSize];
        Samples.AsSpan().Fill(0x80);
        SoundDecoder.Decompress(source[14..], Samples, chunkSize, chunkCount, Energy);
    }
}
