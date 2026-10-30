namespace Gue.Audio;

/// <summary>
/// A source of signed 16-bit samples at its own rate, mono or interleaved stereo: ScummVM's
/// <c>AudioStream</c>. Read on the host's audio thread through an <see cref="AudioChannel"/>.
/// </summary>
public abstract class SampleStream
{
    public abstract int Rate { get; }

    /// <summary>1 or 2.</summary>
    public abstract int Channels { get; }

    /// <summary>Fills as much of <paramref name="buffer"/> as it can (whole frames); returns the samples written, 0 at the end.</summary>
    public abstract int Read(Span<short> buffer);
}

/// <summary>Samples held in memory, optionally played again and again.</summary>
public sealed class PcmStream : SampleStream
{
    private readonly short[] _samples;
    private readonly bool _loop;
    private int _position;

    public PcmStream(short[] samples, int rate, int channels = 1, bool loop = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(rate, 0);
        _samples = samples;
        Rate = rate;
        Channels = channels;
        _loop = loop;
    }

    public override int Rate { get; }

    public override int Channels { get; }

    /// <summary>Unsigned 8-bit samples, as MADE's sounds are, widened to 16 bits.</summary>
    public static PcmStream FromUnsigned8(ReadOnlySpan<byte> samples, int rate, bool loop = false)
    {
        var wide = new short[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            wide[i] = (short)((samples[i] - 128) << 8);
        }

        return new PcmStream(wide, rate, 1, loop);
    }

    public override int Read(Span<short> buffer)
    {
        int written = 0;
        while (written < buffer.Length)
        {
            if (_position >= _samples.Length)
            {
                if (!_loop || _samples.Length == 0)
                {
                    break;
                }

                _position = 0;
            }

            int count = Math.Min(buffer.Length - written, _samples.Length - _position);
            _samples.AsSpan(_position, count).CopyTo(buffer[written..]);
            _position += count;
            written += count;
        }

        return written;
    }
}
