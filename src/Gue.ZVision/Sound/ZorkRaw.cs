using Gue.Audio;
using Gue.Core.Hosting;
using Gue.ZVision.Detection;

namespace Gue.ZVision.Sound;

/// <summary>
/// The games' ADPCM, port of ScummVM's <c>RawChunkStream</c> (<c>sound/zork_raw.cpp</c>): each
/// byte is a sign and seven magnitude bits scaled by a step that adapts as in IMA ADPCM, the
/// channels interleaved byte by byte. The state carries from one call to the next, as the AVI
/// movies' audio chunks need.
/// </summary>
internal sealed class RawChunkDecoder
{
    private static readonly short[] StepAdjustmentTable = [-1, -1, -1, 1, 4, 7, 10, 12];

    private static readonly int[] AmplitudeLookupTable =
    [
        0x0007, 0x0008, 0x0009, 0x000A, 0x000B, 0x000C, 0x000D, 0x000E,
        0x0010, 0x0011, 0x0013, 0x0015, 0x0017, 0x0019, 0x001C, 0x001F,
        0x0022, 0x0025, 0x0029, 0x002D, 0x0032, 0x0037, 0x003C, 0x0042,
        0x0049, 0x0050, 0x0058, 0x0061, 0x006B, 0x0076, 0x0082, 0x008F,
        0x009D, 0x00AD, 0x00BE, 0x00D1, 0x00E6, 0x00FD, 0x0117, 0x0133,
        0x0151, 0x0173, 0x0198, 0x01C1, 0x01EE, 0x0220, 0x0256, 0x0292,
        0x02D4, 0x031C, 0x036C, 0x03C3, 0x0424, 0x048E, 0x0502, 0x0583,
        0x0610, 0x06AB, 0x0756, 0x0812, 0x08E0, 0x09C3, 0x0ABD, 0x0BD0,
        0x0CFF, 0x0E4C, 0x0FBA, 0x114C, 0x1307, 0x14EE, 0x1706, 0x1954,
        0x1BDC, 0x1EA5, 0x21B6, 0x2515, 0x28CA, 0x2CDF, 0x315B, 0x364B,
        0x3BB9, 0x41B2, 0x4844, 0x4F7E, 0x5771, 0x602F, 0x69CE, 0x7462, 0x7FFF,
    ];

    // the last sample and step index of the left (0) and right (1) channels
    private readonly int[] _lastSample = new int[2];
    private readonly short[] _lastIndex = new short[2];
    private readonly int _stereo;

    public RawChunkDecoder(bool stereo)
    {
        _stereo = stereo ? 1 : 0;
    }

    public void Init()
    {
        Array.Clear(_lastSample);
        Array.Clear(_lastIndex);
    }

    /// <summary>readBuffer: one sample a byte, the channels taking turns from the left.</summary>
    public void Decode(ReadOnlySpan<byte> encoded, Span<short> buffer)
    {
        // each call starts on the left channel, as ScummVM's readBuffer does
        int channel = 0;
        for (int i = 0; i < encoded.Length; i++)
        {
            byte encodedSample = encoded[i];
            short index = _lastIndex[channel];
            int lookUpSample = AmplitudeLookupTable[index];

            int sample = 0;
            if ((encodedSample & 0x40) != 0)
            {
                sample += lookUpSample;
            }

            if ((encodedSample & 0x20) != 0)
            {
                sample += lookUpSample >> 1;
            }

            if ((encodedSample & 0x10) != 0)
            {
                sample += lookUpSample >> 2;
            }

            if ((encodedSample & 8) != 0)
            {
                sample += lookUpSample >> 3;
            }

            if ((encodedSample & 4) != 0)
            {
                sample += lookUpSample >> 4;
            }

            if ((encodedSample & 2) != 0)
            {
                sample += lookUpSample >> 5;
            }

            if ((encodedSample & 1) != 0)
            {
                sample += lookUpSample >> 6;
            }

            if ((encodedSample & 0x80) != 0)
            {
                sample = -sample;
            }

            sample = Math.Clamp(sample + _lastSample[channel], -32768, 32767);
            buffer[i] = (short)sample;

            index = (short)Math.Clamp(index + StepAdjustmentTable[(encodedSample >> 4) & 7], 0, 88);
            _lastSample[channel] = sample;
            _lastIndex[channel] = index;

            channel = (channel + 1) & _stereo;
        }
    }
}

/// <summary>
/// makeRawZorkStream (<c>sound/zork_raw.cpp</c>): a sound file's format is a letter in its name
/// (the seventh in Nemesis's, the eighth in Grand Inquisitor's) standing for the rate, mono or
/// stereo, ADPCM or plain PCM, and 8 or 16 bits. The whole file is decoded at once; a looped
/// sound plays it again from the start, as ScummVM's rewind resets the ADPCM state.
/// </summary>
internal static class ZorkRaw
{
    public readonly record struct SoundParams(char Identifier, int Rate, bool Stereo, bool Packed, bool Bits16);

    public static readonly SoundParams[] NemesisSoundParams =
    [
        new('0', 0x1F40, false, false, false),
        new('1', 0x1F40, true, false, false),
        new('2', 0x1F40, false, false, true),
        new('3', 0x1F40, true, false, true),
        new('4', 0x2B11, false, false, false),
        new('5', 0x2B11, true, false, false),
        new('6', 0x2B11, false, false, true),
        new('7', 0x2B11, true, false, true),
        new('8', 0x5622, false, false, false),
        new('9', 0x5622, true, false, false),
        new('a', 0x5622, false, false, true),
        new('b', 0x5622, true, false, true),
        new('c', 0xAC44, false, false, false),
        new('d', 0xAC44, true, false, false),
        new('e', 0xAC44, false, false, true),
        new('f', 0xAC44, true, false, true),
        new('g', 0x1F40, false, true, false),
        new('h', 0x1F40, true, true, false),
        new('j', 0x1F40, false, true, true),
        new('k', 0x1F40, true, true, true),
        new('l', 0x2B11, false, true, false),
        new('m', 0x2B11, true, true, false),
        new('n', 0x2B11, false, true, true),
        new('p', 0x2B11, true, true, true),
        new('q', 0x5622, false, true, false),
        new('r', 0x5622, true, true, false),
        new('s', 0x5622, false, true, true),
        new('t', 0x5622, true, true, true),
        new('u', 0xAC44, false, true, false),
        new('v', 0xAC44, true, true, false),
        new('w', 0xAC44, false, true, true),
        new('x', 0xAC44, true, true, true),
    ];

    public static readonly SoundParams[] GrandInquisitorSoundParams =
    [
        new('4', 0x2B11, false, false, false),
        new('5', 0x2B11, true, false, false),
        new('6', 0x2B11, false, false, true),
        new('7', 0x2B11, true, false, true),
        new('8', 0x5622, false, false, false),
        new('9', 0x5622, true, false, false),
        new('a', 0x5622, false, false, true),
        new('b', 0x5622, true, false, true),
        new('c', 0xAC44, false, false, false),
        new('d', 0xAC44, true, false, false),
        new('e', 0xAC44, false, false, true),
        new('f', 0xAC44, true, false, true),
        new('g', 0x2B11, false, true, false),
        new('h', 0x2B11, true, true, false),
        new('j', 0x2B11, false, true, true),
        new('k', 0x2B11, true, true, true),
        new('m', 0x5622, false, true, false),
        new('n', 0x5622, true, true, false),
        new('p', 0x5622, false, true, true),
        new('q', 0x5622, true, true, true),
        new('r', 0xAC44, false, true, false),
        new('s', 0xAC44, true, true, false),
        new('t', 0xAC44, false, true, true),
        new('u', 0xAC44, true, true, true),
    ];

    /// <summary>The format the file's name gives, or null when the letter is not in the game's table.</summary>
    public static SoundParams? GetSoundParams(string fileName, ZVisionGameId game)
    {
        string baseName = Path.GetFileName(fileName.Replace('\\', '/'));
        int position = game == ZVisionGameId.Nemesis ? 6 : 7;
        if (baseName.Length <= position)
        {
            return null;
        }

        // the tables are searched to the end, so a letter listed twice would take the last
        var table = game == ZVisionGameId.Nemesis ? NemesisSoundParams : GrandInquisitorSoundParams;
        SoundParams? found = null;
        foreach (var soundParams in table)
        {
            if (soundParams.Identifier == baseName[position])
            {
                found = soundParams;
            }
        }

        return found;
    }

    /// <summary>
    /// The file decoded to 16-bit samples, or null when its name gives no format or it cannot be
    /// opened (ScummVM's null stream, which a music effect treats as nothing to play).
    /// </summary>
    public static PcmStream? Open(ZVisionEngine engine, string fileName, bool loop)
    {
        if (GetSoundParams(fileName, engine.GameId) is not { } soundParams)
        {
            return null;
        }

        using var file = engine.Files.OpenFile(fileName, allowSrc: true);
        if (file is null)
        {
            engine.Log.Warning("zvision.sound", $"Sound {fileName} could not be opened");
            return null;
        }

        var data = new byte[file.Length];
        file.ReadExactly(data);
        return new PcmStream(Decode(data, soundParams), soundParams.Rate, soundParams.Stereo ? 2 : 1, loop);
    }

    /// <summary>The samples of a whole file in the given format.</summary>
    public static short[] Decode(ReadOnlySpan<byte> data, SoundParams soundParams)
    {
        int channels = soundParams.Stereo ? 2 : 1;
        if (soundParams.Packed)
        {
            // ScummVM asserts a stereo file's size is even; an odd last byte would be a lone left sample
            var samples = new short[data.Length / channels * channels];
            new RawChunkDecoder(soundParams.Stereo).Decode(data[..samples.Length], samples);
            return samples;
        }

        if (soundParams.Bits16)
        {
            // Audio::makeRawStream with FLAG_16BITS | FLAG_LITTLE_ENDIAN
            var samples = new short[data.Length / 2 / channels * channels];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = (short)(data[2 * i] | (data[2 * i + 1] << 8));
            }

            return samples;
        }

        // without FLAG_UNSIGNED, 8-bit raw samples are signed
        var bytes = new short[data.Length / channels * channels];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (short)((sbyte)data[i] << 8);
        }

        return bytes;
    }
}
