using Gue.Audio;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Video;

/// <summary>
/// A video track at a fixed frame rate: ScummVM's <c>VideoDecoder::FixedRateVideoTrack</c>
/// (<c>video/video_decoder.cpp</c>). Frame times are in milliseconds, rounded down as
/// <c>Audio::Timestamp::msecs</c> rounds them.
/// </summary>
internal abstract class FixedRateVideoTrack
{
    public abstract int Width { get; }

    public abstract int Height { get; }

    /// <summary>The frame last decoded, -1 before the first.</summary>
    public abstract int CurFrame { get; }

    public abstract int FrameCount { get; }

    /// <summary>The frame rate as a fraction, frames a second.</summary>
    protected abstract (long Numerator, long Denominator) FrameRate { get; }

    public virtual bool IsSeekable => true;

    /// <summary>VideoTrack::endOfTrack: the last frame has been decoded.</summary>
    public virtual bool EndOfTrack => CurFrame >= FrameCount - 1;

    /// <summary>getFrameTime: when a frame starts, in milliseconds.</summary>
    public uint GetFrameTime(int frame)
    {
        var (numerator, denominator) = FrameRate;
        return (uint)(frame * denominator * 1000 / numerator);
    }

    /// <summary>getNextFrameStartTime: 0 before the first frame and after the last.</summary>
    public uint NextFrameStartTime => EndOfTrack || CurFrame < 0 ? 0 : GetFrameTime(CurFrame + 1);

    /// <summary>The next frame, or null when the track has no picture to give.</summary>
    public abstract Surface555? DecodeNextFrame();

    /// <summary>seek: the next frame decoded is <paramref name="frame"/>.</summary>
    public abstract bool Seek(int frame);

    /// <summary>rewind: back to before the first frame.</summary>
    public virtual bool Rewind() => Seek(0);
}

/// <summary>
/// ScummVM's <c>VideoDecoder::AudioTrack</c>: a video's sound, played on its own channel of the
/// engine's mixer from when the video starts. While it plays, the video keeps time by it.
/// </summary>
internal abstract class VideoAudioTrack(Mixer mixer) : IDisposable
{
    private readonly AudioChannel _channel = AddChannel(mixer);

    /// <summary>The stream the track plays, or null when it has none.</summary>
    protected abstract SampleStream? AudioStream { get; }

    /// <summary>The stream has nothing more to give for now: AudioStream::endOfData.</summary>
    protected abstract bool EndOfData { get; }

    /// <summary>The mixer channel, for tests.</summary>
    internal AudioChannel Channel => _channel;

    /// <summary>endOfTrack: no stream, the channel stopped, or the stream run dry.</summary>
    public virtual bool EndOfTrack => AudioStream is null || !_channel.IsPlaying || EndOfData;

    /// <summary>getRunningTime: how long the channel has played, in milliseconds; 0 when stopped.</summary>
    public uint RunningTime => _channel.IsPlaying ? (uint)_channel.Elapsed.TotalMilliseconds : 0;

    public void Start()
    {
        Stop();
        if (AudioStream is { } stream)
        {
            // a new sound handle, which a pauseAll before it does not pause
            _channel.Paused = false;
            _channel.Play(new Unowned(stream));
        }
    }

    /// <summary>start(limit): plays only the first <paramref name="limit"/> milliseconds.</summary>
    public void Start(uint limit)
    {
        Stop();
        if (AudioStream is { } stream)
        {
            _channel.Paused = false;
            _channel.Play(new Limiting(stream, (long)limit * stream.Rate / 1000));
        }
    }

    public void Stop() => _channel.Stop();

    /// <summary>rewind: the stream made again from the start.</summary>
    public abstract bool Rewind();

    public virtual void Dispose()
    {
        _channel.Stop();
        mixer.Remove(_channel);
        GC.SuppressFinalize(this);
    }

    private static AudioChannel AddChannel(Mixer mixer)
    {
        var channel = new AudioChannel(mixer.SampleRate);
        mixer.Add(channel);
        return channel;
    }

    /// <summary>The track keeps its stream through a stop and a start (DisposeAfterUse::NO).</summary>
    private sealed class Unowned(SampleStream stream) : SampleStream
    {
        public override int Rate => stream.Rate;

        public override int Channels => stream.Channels;

        public override int Read(Span<short> buffer) => stream.Read(buffer);
    }

    /// <summary>Audio::makeLimitingAudioStream: the stream cut off after so many frames.</summary>
    private sealed class Limiting(SampleStream stream, long frames) : SampleStream
    {
        private long _framesLeft = frames;

        public override int Rate => stream.Rate;

        public override int Channels => stream.Channels;

        public override int Read(Span<short> buffer)
        {
            int samples = (int)Math.Min(buffer.Length, _framesLeft * stream.Channels);
            int read = stream.Read(buffer[..samples]);
            _framesLeft -= read / stream.Channels;
            return read;
        }
    }
}

/// <summary>
/// ScummVM's <c>Video::VideoDecoder</c> for the games' videos, one video track and any audio
/// tracks: when the next frame is due by the clock, seeking, playing to an end frame, starting
/// and stopping. The clock is the engine's, as <c>g_system->getMillis</c> is ScummVM's, except
/// while a sound track plays, when it is how far the sound has played. Pausing, reverse play and
/// other playback rates are not needed by the Z-Vision engine.
/// </summary>
internal class VideoDecoder(Func<uint> millis)
{
    private readonly List<VideoAudioTrack> _audioTracks = [];
    private FixedRateVideoTrack? _track;
    private FixedRateVideoTrack? _nextVideoTrack;
    private int _playbackRate;
    private uint _startTime;
    private uint _lastTimeChange;
    private uint _endTime;
    private bool _endTimeSet;
    private bool _needsUpdate;

    public bool IsVideoLoaded => _track is not null || _audioTracks.Count > 0;

    public int Width => _track?.Width ?? 0;

    public int Height => _track?.Height ?? 0;

    public int CurFrame => _track?.CurFrame ?? -1;

    public int FrameCount => _track?.FrameCount ?? 0;

    public bool IsPlaying => _playbackRate != 0;

    public virtual bool IsSeekable => _track is { IsSeekable: true };

    /// <summary>isRewindable: every track can go back to its start.</summary>
    protected virtual bool IsRewindable => IsSeekable;

    public bool HasAudio => _audioTracks.Count > 0;

    /// <summary>The video's sound tracks, for tests.</summary>
    internal IReadOnlyList<VideoAudioTrack> AudioTracks => _audioTracks;

    protected FixedRateVideoTrack? Track => _track;

    /// <summary>getTime: how far into the video playback is, in milliseconds.</summary>
    public uint Time
    {
        get
        {
            if (!IsPlaying)
            {
                return _lastTimeChange;
            }

            // useAudioSync: the first sound still playing gives the time
            foreach (var audio in _audioTracks)
            {
                if (!audio.EndOfTrack)
                {
                    uint time = audio.RunningTime;
                    if (time != 0)
                    {
                        return time + _lastTimeChange;
                    }
                }
            }

            return (uint)Math.Max((int)unchecked(millis() - _startTime), 0);
        }
    }

    /// <summary>getTimeToNextFrame: 0 when a frame is due.</summary>
    public uint TimeToNextFrame
    {
        get
        {
            if (EndOfVideo || _needsUpdate || _nextVideoTrack is null)
            {
                return 0;
            }

            uint currentTime = Time;
            uint nextFrameStartTime = _nextVideoTrack.NextFrameStartTime;
            return nextFrameStartTime <= currentTime ? 0 : nextFrameStartTime - currentTime;
        }
    }

    /// <summary>needsUpdate: a frame is left and due.</summary>
    public bool NeedsUpdate => HasFramesLeft && TimeToNextFrame == 0;

    /// <summary>endOfVideo: every track is over, the video's at its last frame or the end frame while playing.</summary>
    public bool EndOfVideo => (_track is null || TrackEnded(_track)) && _audioTracks.All(a => a.EndOfTrack);

    private bool HasFramesLeft => _track is not null && !TrackEnded(_track);

    /// <summary>addTrack, which the decoders call as they load.</summary>
    protected void AddTrack(FixedRateVideoTrack track)
    {
        _track = track;
        if (_nextVideoTrack is null || track.NextFrameStartTime < _nextVideoTrack.NextFrameStartTime)
        {
            _nextVideoTrack = track;
        }
    }

    protected void AddTrack(VideoAudioTrack track) => _audioTracks.Add(track);

    public virtual void Close()
    {
        if (IsPlaying)
        {
            Stop();
        }

        foreach (var audio in _audioTracks)
        {
            audio.Dispose();
        }

        _audioTracks.Clear();
        _track = null;
        _nextVideoTrack = null;
        _startTime = 0;
        _needsUpdate = false;
        _lastTimeChange = 0;
        _endTime = 0;
        _endTimeSet = false;
    }

    public Surface555? DecodeNextFrame()
    {
        _needsUpdate = false;
        ReadNextPacket();
        if (_nextVideoTrack is null)
        {
            return null;
        }

        var frame = _nextVideoTrack.DecodeNextFrame();
        FindNextVideoTrack();
        return frame;
    }

    /// <summary>readNextPacket: the container reads ahead what the tracks need for the next frame.</summary>
    protected virtual void ReadNextPacket()
    {
    }

    public virtual bool Rewind()
    {
        if (!IsVideoLoaded || !IsRewindable)
        {
            return false;
        }

        if (IsPlaying)
        {
            StopAudio();
        }

        if (!RewindTracks())
        {
            return false;
        }

        if (IsPlaying)
        {
            StartAudio();
        }

        _lastTimeChange = 0;
        _startTime = millis();
        FindNextVideoTrack();
        return true;
    }

    /// <summary>Each track's rewind.</summary>
    protected virtual bool RewindTracks()
    {
        if (_track is not null && !_track.Rewind())
        {
            return false;
        }

        return _audioTracks.All(a => a.Rewind());
    }

    /// <summary>seekToFrame: the next frame decoded is <paramref name="frame"/>, playing on from its time.</summary>
    public bool SeekToFrame(int frame)
    {
        if (!IsSeekable || frame < 0 || frame >= _track!.FrameCount)
        {
            return false;
        }

        // seek
        uint time = _track.GetFrameTime(frame);
        if (IsPlaying)
        {
            StopAudio();
        }

        if (!SeekIntern(frame, time))
        {
            return false;
        }

        _lastTimeChange = time;
        if (IsPlaying)
        {
            StartAudio();
            _startTime = unchecked(millis() - time);
        }

        FindNextVideoTrack();
        _needsUpdate = true;
        return true;
    }

    /// <summary>seekIntern: the tracks moved to <paramref name="frame"/>, which starts at <paramref name="time"/>.</summary>
    protected virtual bool SeekIntern(int frame, uint time) => _track!.Seek(frame);

    public void Start()
    {
        if (!IsPlaying)
        {
            SetRate(1);
        }
    }

    public void Stop()
    {
        if (!IsPlaying)
        {
            return;
        }

        // the sound is stopped first so it does not give the time
        StopAudio();
        _lastTimeChange = Time;
        _playbackRate = 0;
        _startTime = 0;
        _needsUpdate = false;
    }

    /// <summary>setEndFrame: the video ends after <paramref name="frame"/>.</summary>
    public void SetEndFrame(int frame)
    {
        if (_track is null)
        {
            return;
        }

        // setEndTime
        uint endTime = _track.GetFrameTime(frame + 1);
        uint startTime = 0;
        if (IsPlaying)
        {
            startTime = Time;
            StopAudio();
        }

        _endTime = endTime;
        _endTimeSet = true;
        if (startTime > endTime)
        {
            return;
        }

        if (IsPlaying)
        {
            StartAudioLimit(_endTime - startTime);
            _lastTimeChange = startTime;
        }
    }

    private void SetRate(int rate)
    {
        if (!IsVideoLoaded || _playbackRate == rate)
        {
            return;
        }

        // setReverse(false), which the forward-only tracks accept
        FindNextVideoTrack();
        if (_playbackRate != 0)
        {
            _lastTimeChange = Time;
        }

        _playbackRate = rate;
        _startTime = millis();
        if (_lastTimeChange != 0)
        {
            _startTime = unchecked(_startTime - _lastTimeChange);
        }

        StartAudio();
    }

    private void StartAudio()
    {
        if (_endTimeSet)
        {
            StartAudioLimit(_endTime > _lastTimeChange ? _endTime - _lastTimeChange : 0);
            return;
        }

        foreach (var audio in _audioTracks)
        {
            audio.Start();
        }
    }

    private void StartAudioLimit(uint limit)
    {
        foreach (var audio in _audioTracks)
        {
            audio.Start(limit);
        }
    }

    private void StopAudio()
    {
        foreach (var audio in _audioTracks)
        {
            audio.Stop();
        }
    }

    private bool TrackEnded(FixedRateVideoTrack track)
    {
        bool videoEndTimeReached = _endTimeSet && track.NextFrameStartTime >= _endTime;
        return track.EndOfTrack || (IsPlaying && videoEndTimeReached);
    }

    private void FindNextVideoTrack() => _nextVideoTrack = _track is { EndOfTrack: false } ? _track : null;
}
