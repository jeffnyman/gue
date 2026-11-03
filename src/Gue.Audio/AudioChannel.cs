using Gue.Core.Hosting;

namespace Gue.Audio;

/// <summary>
/// One playing stream in the mix, ScummVM's sound handle: converts the stream's rate to the
/// mixer's with linear interpolation, as ScummVM's rate converter does, applies a volume from 0
/// to 255, and counts the stream's frames played, which is what games time their sounds by.
/// </summary>
internal sealed class AudioChannel : IAudioSource
{
    public const int MaxVolume = 255;

    private readonly Lock _lock = new();
    private readonly int _outputRate;
    private SampleStream? _stream;
    private int _volume = MaxVolume;
    private int _balance;
    private volatile bool _paused;
    private long _framesPlayed;

    // the two source frames being interpolated between, and where between them the output is (16.16)
    private readonly short[] _frame = new short[4];
    private long _fraction;
    private short[] _readBuffer = [];
    private int _readCount;
    private int _readPosition;
    private bool _primed;

    public AudioChannel(int outputRate)
    {
        _outputRate = outputRate;
    }

    /// <summary>True from <see cref="Play"/> until the stream runs out or <see cref="Stop"/>.</summary>
    public bool IsPlaying
    {
        get
        {
            lock (_lock)
            {
                return _stream is not null;
            }
        }
    }

    /// <summary>How much of the stream has been played: ScummVM's getElapsedTime.</summary>
    public TimeSpan Elapsed
    {
        get
        {
            lock (_lock)
            {
                return _stream is null ? TimeSpan.Zero : TimeSpan.FromSeconds((double)_framesPlayed / _stream.Rate);
            }
        }
    }

    /// <summary>Frames of the stream played, at the stream's own rate.</summary>
    public long FramesPlayed
    {
        get
        {
            lock (_lock)
            {
                return _framesPlayed;
            }
        }
    }

    public int Volume
    {
        get => Volatile.Read(ref _volume);
        set => Volatile.Write(ref _volume, Math.Clamp(value, 0, MaxVolume));
    }

    /// <summary>ScummVM's channel balance, from -127 (left only) to 127 (right only).</summary>
    public int Balance
    {
        get => Volatile.Read(ref _balance);
        set => Volatile.Write(ref _balance, Math.Clamp(value, -127, 127));
    }

    /// <summary>A paused channel plays silence and keeps its place, ScummVM's pauseHandle.</summary>
    public bool Paused
    {
        get => _paused;
        set => _paused = value;
    }

    /// <summary>Starts a stream, replacing (and disposing, if it is disposable) whatever was playing.</summary>
    public void Play(SampleStream stream, int volume = MaxVolume)
    {
        lock (_lock)
        {
            Release();
            _stream = stream;
            _volume = Math.Clamp(volume, 0, MaxVolume);
            _balance = 0;
            _framesPlayed = 0;
            _fraction = 0;
            _readCount = _readPosition = 0;
            _primed = false;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            Release();
        }
    }

    private void Release()
    {
        (_stream as IDisposable)?.Dispose();
        _stream = null;
    }

    public void Read(Span<short> interleavedStereo)
    {
        lock (_lock)
        {
            int frames = interleavedStereo.Length / 2;
            int i = 0;
            if (_stream is { } stream && !_paused)
            {
                int channels = stream.Channels;
                long step = ((long)stream.Rate << 16) / _outputRate;

                // Channel::updateChannelVolumes: the balance takes from the other side
                int volume = _volume, balance = _balance;
                int volumeLeft = balance > 0 ? (127 - balance) * volume / 127 : volume;
                int volumeRight = balance < 0 ? (127 + balance) * volume / 127 : volume;

                if (!_primed)
                {
                    _primed = NextFrame(stream, 0) && NextFrame(stream, 1);
                }

                for (; i < frames && _primed; i++)
                {
                    int f = (int)_fraction;
                    int left = _frame[0] + (((_frame[2] - _frame[0]) * f) >> 16);
                    int right = channels == 2 ? _frame[1] + (((_frame[3] - _frame[1]) * f) >> 16) : left;
                    interleavedStereo[2 * i] = (short)(left * volumeLeft / MaxVolume);
                    interleavedStereo[2 * i + 1] = (short)(right * volumeRight / MaxVolume);

                    _fraction += step;
                    while (_fraction >= 0x10000)
                    {
                        _fraction -= 0x10000;
                        _framesPlayed++;
                        _frame[0] = _frame[2];
                        _frame[1] = _frame[3];
                        if (!NextFrame(stream, 1))
                        {
                            _primed = false;
                            Release();
                            break;
                        }
                    }
                }
            }

            interleavedStereo[(2 * i)..].Clear();
        }
    }

    /// <summary>Reads one frame into slot 0 or 1 of <see cref="_frame"/>; false at the end of the stream.</summary>
    private bool NextFrame(SampleStream stream, int slot)
    {
        int channels = stream.Channels;
        if (_readPosition + channels > _readCount)
        {
            if (_readBuffer.Length < 1024)
            {
                _readBuffer = new short[1024];
            }

            _readCount = stream.Read(_readBuffer.AsSpan(0, 1024 / channels * channels));
            _readPosition = 0;
            if (_readCount < channels)
            {
                return false;
            }
        }

        _frame[slot * 2] = _readBuffer[_readPosition];
        _frame[slot * 2 + 1] = channels == 2 ? _readBuffer[_readPosition + 1] : _readBuffer[_readPosition];
        _readPosition += channels;
        return true;
    }
}
