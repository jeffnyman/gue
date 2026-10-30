using Gue.ZVision.Graphics;

namespace Gue.ZVision.Video;

/// <summary>
/// A video track at a fixed frame rate: ScummVM's <c>VideoDecoder::FixedRateVideoTrack</c>
/// (<c>video/video_decoder.cpp</c>). Frame times are in milliseconds, rounded down as
/// <c>Audio::Timestamp::msecs</c> rounds them.
/// </summary>
public abstract class FixedRateVideoTrack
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
    public bool EndOfTrack => CurFrame >= FrameCount - 1;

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
}

/// <summary>
/// ScummVM's <c>Video::VideoDecoder</c> for the one video track the games' animations have: when
/// the next frame is due by the clock, seeking, playing to an end frame, starting and stopping.
/// The clock is the engine's, as <c>g_system->getMillis</c> is ScummVM's. Sound, pausing and
/// other playback rates are not needed by the Z-Vision engine.
/// </summary>
public class VideoDecoder(Func<uint> millis)
{
    private FixedRateVideoTrack? _track;
    private FixedRateVideoTrack? _nextVideoTrack;
    private int _playbackRate;
    private uint _startTime;
    private uint _lastTimeChange;
    private uint _endTime;
    private bool _endTimeSet;
    private bool _needsUpdate;

    public bool IsVideoLoaded => _track is not null;

    public int Width => _track?.Width ?? 0;

    public int Height => _track?.Height ?? 0;

    public int CurFrame => _track?.CurFrame ?? -1;

    public int FrameCount => _track?.FrameCount ?? 0;

    public bool IsPlaying => _playbackRate != 0;

    public bool IsSeekable => _track is { IsSeekable: true };

    /// <summary>getTime: how far into the video playback is, in milliseconds.</summary>
    public uint Time => !IsPlaying ? _lastTimeChange : (uint)Math.Max((int)unchecked(millis() - _startTime), 0);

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
    public bool NeedsUpdate => _track is not null && HasFramesLeft && TimeToNextFrame == 0;

    /// <summary>endOfVideo: the last frame, or the end frame while playing, has been reached.</summary>
    public bool EndOfVideo => _track is null || TrackEnded(_track);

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

    public virtual void Close()
    {
        if (IsPlaying)
        {
            Stop();
        }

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
        if (_nextVideoTrack is null)
        {
            return null;
        }

        var frame = _nextVideoTrack.DecodeNextFrame();
        FindNextVideoTrack();
        return frame;
    }

    public bool Rewind()
    {
        if (!IsSeekable || !_track!.Seek(0))
        {
            return false;
        }

        _lastTimeChange = 0;
        _startTime = millis();
        FindNextVideoTrack();
        return true;
    }

    /// <summary>seekToFrame: the next frame decoded is <paramref name="frame"/>, playing on from its time.</summary>
    public bool SeekToFrame(int frame)
    {
        if (!IsSeekable || frame < 0 || frame >= _track!.FrameCount)
        {
            return false;
        }

        uint time = _track.GetFrameTime(frame);
        if (!_track.Seek(frame))
        {
            return false;
        }

        _lastTimeChange = time;
        if (IsPlaying)
        {
            _startTime = unchecked(millis() - time);
        }

        FindNextVideoTrack();
        _needsUpdate = true;
        return true;
    }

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
        }

        _endTime = endTime;
        _endTimeSet = true;
        if (startTime > endTime)
        {
            return;
        }

        if (IsPlaying)
        {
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
    }

    private bool TrackEnded(FixedRateVideoTrack track)
    {
        bool videoEndTimeReached = _endTimeSet && track.NextFrameStartTime >= _endTime;
        return track.EndOfTrack || (IsPlaying && videoEndTimeReached);
    }

    private void FindNextVideoTrack() => _nextVideoTrack = _track is { EndOfTrack: false } ? _track : null;
}
