using System.Diagnostics;

namespace Gue.Audio.Midi;

/// <summary>
/// A parsed MIDI event: ScummVM's EventInfo (audio/midiparser.h). Positions are offsets into the
/// parser's music data instead of pointers.
/// </summary>
internal struct EventInfo
{
    /// <summary>Where the event starts (at its delta for SMF and XMIDI).</summary>
    public int Start;

    /// <summary>The subtrack containing this event.</summary>
    public byte Subtrack;

    /// <summary>Ticks after the previous event that this event occurs.</summary>
    public uint Delta;

    /// <summary>Upper 4 bits the command, lower 4 the channel; 0xFF for META, 0xF0 for SysEx.</summary>
    public byte Event;

    public byte Param1;
    public byte Param2;

    /// <summary>For META events, the META type.</summary>
    public byte Type;

    /// <summary>For META and SysEx events, the buffer and offset of the data.</summary>
    public byte[]? Data;
    public int DataOffset;

    /// <summary>
    /// For META and SysEx, the data length. For Note On, non-zero means no Note Off will follow
    /// and the parser must turn the note off itself after this many ticks.
    /// </summary>
    public uint Length;

    /// <summary>The event loops (part of) the MIDI data.</summary>
    public bool Loop;

    /// <summary>Only the delta of the event is to be handled.</summary>
    public bool Noop;

    public readonly byte Channel => (byte)(Event & 0x0F);

    public readonly byte Command => (byte)(Event >> 4);

    public readonly ReadOnlySpan<byte> DataSpan => Data is null ? default : Data.AsSpan(DataOffset, (int)Length);

    public void Clear()
    {
        Start = -1;
        Delta = 0;
        Event = 0;
        Param1 = 0;
        Param2 = 0;
        Type = 0;
        Data = null;
        DataOffset = 0;
        Length = 0;
        Loop = false;
        Noop = false;
    }
}

/// <summary>A note the parser must turn off itself: ScummVM's NoteTimer.</summary>
internal struct NoteTimer
{
    public byte Channel;
    public byte Note;

    /// <summary>Microseconds before the note is turned off; 0 for an unused entry.</summary>
    public uint TimeLeft;
}

/// <summary>The playing position in the active track: ScummVM's Tracker.</summary>
internal sealed class Tracker
{
    public const int MaximumSubtracks = 35; // AUDIO_MIDIPARSER_MAXIMUM_SUBTRACKS

    /// <summary>Current time in microseconds; may be between event times.</summary>
    public uint PlayTime;

    /// <summary>Current MIDI tick; may be between event ticks.</summary>
    public uint PlayTick;

    /// <summary>Time in microseconds of the last event parsed across all subtracks.</summary>
    public uint LastEventTime;

    /// <summary>Tick of the last event parsed across all subtracks.</summary>
    public uint LastEventTick;

    public readonly SubtrackStatus[] Subtracks = new SubtrackStatus[MaximumSubtracks];

    public Tracker()
    {
        Clear();
    }

    public void Clear()
    {
        PlayTime = 0;
        PlayTick = 0;
        LastEventTime = 0;
        LastEventTick = 0;
        for (int i = 0; i < MaximumSubtracks; i++)
        {
            Subtracks[i].Clear();
        }
    }

    public void CopyFrom(Tracker other)
    {
        PlayTime = other.PlayTime;
        PlayTick = other.PlayTick;
        LastEventTime = other.LastEventTime;
        LastEventTick = other.LastEventTick;
        Array.Copy(other.Subtracks, Subtracks, MaximumSubtracks);
    }

    public Tracker Clone()
    {
        var copy = new Tracker();
        copy.CopyFrom(this);
        return copy;
    }

    public bool IsTracking()
    {
        for (int i = 0; i < MaximumSubtracks; i++)
        {
            if (Subtracks[i].IsTracking)
            {
                return true;
            }
        }

        return false;
    }

    public bool IsTracking(int subtrack) => Subtracks[subtrack].IsTracking;

    public void StopTracking()
    {
        for (int i = 0; i < MaximumSubtracks; i++)
        {
            Subtracks[i].PlayPos = -1;
        }
    }

    public void StopTracking(int subtrack) => Subtracks[subtrack].PlayPos = -1;

    /// <summary>Tracker::SubtrackStatus.</summary>
    public struct SubtrackStatus
    {
        /// <summary>Offset of the next event to parse; -1 when the subtrack is not playing (a null pointer in ScummVM).</summary>
        public int PlayPos;
        public uint LastEventTime;
        public uint LastEventTick;
        public byte RunningStatus;

        public readonly bool IsTracking => PlayPos >= 0;

        public void Clear()
        {
            PlayPos = -1;
            LastEventTime = 0;
            LastEventTick = 0;
            RunningStatus = 0;
        }
    }
}

/// <summary>
/// The format-independent MIDI sequencer of ScummVM's MidiParser (audio/midiparser.cpp): times
/// events by a timer callback, tracks active and hanging notes, handles loops, jumps, pausing and
/// unloading. A format subclass loads the data and parses events. Positions in the music are
/// offsets into <see cref="MusicData"/>.
/// </summary>
internal abstract class MidiParser
{
    protected const int MaximumTracks = 120;
    protected const int MaximumSubtracks = Tracker.MaximumSubtracks;

    // properties (MidiParser::mp*)
    public const int MpAutoLoop = 2;
    public const int MpSmartJump = 3;
    public const int MpCenterPitchWheelOnUnload = 4;
    public const int MpSendSustainOffOnNotesOff = 5;
    public const int MpDisableAllNotesOffMidiEvents = 6;
    public const int MpDisableAutoStartPlayback = 7;

    /// <summary>Each entry is a bit mask of the channels that have that note on.</summary>
    protected readonly ushort[] _activeNotes = new ushort[128];

    /// <summary>Expiry of up to 32 notes, for "smart jump" and formats without Note Off events.</summary>
    protected readonly NoteTimer[] _hangingNotes = new NoteTimer[32];
    protected int _hangingNotesCount;

    protected MidiDriver? _driver;
    protected uint _timerRate = 0x4A0000;
    protected uint _ppqn = 96;
    protected uint _tempo = 500000;
    protected uint _psecPerTick = 5208; // 500000 / 96
    protected uint _sysExDelay;
    protected bool _autoLoop;
    protected uint _loopStartPoint = 0xFFFFFFFF;
    protected uint _loopEndPoint = 0xFFFFFFFF;
    protected uint _loopStartPointMs = 0xFFFFFFFF;
    protected uint _loopEndPointMs = 0xFFFFFFFF;
    protected bool _smartJump;
    protected bool _centerPitchWheelOnUnload;
    protected bool _sendSustainOffOnNotesOff;
    protected bool _disableAllNotesOffMidiEvents;
    protected bool _disableAutoStartPlayback;

    /// <summary>Start offsets of each track's subtracks in <see cref="MusicData"/>; -1 for none.</summary>
    protected readonly int[,] _tracks = new int[MaximumTracks, MaximumSubtracks];
    protected int _numTracks;
    protected readonly byte[] _numSubtracks = new byte[MaximumTracks];
    protected int _activeTrack = 255;

    protected readonly Tracker _position = new();

    /// <summary>Index into <see cref="_nextSubtrackEvents"/> of the next event to transmit.</summary>
    protected int _nextEvent;

    /// <summary>The next event of each subtrack of the active track, parsed ahead.</summary>
    protected readonly EventInfo[] _nextSubtrackEvents = new EventInfo[MaximumSubtracks];

    protected bool _abortParse;
    protected bool _jumpingToTick;
    protected bool _doParse = true;
    protected bool _pause;

    protected readonly int _source;

    /// <summary>The loaded music; ScummVM keeps a pointer to the caller's buffer instead.</summary>
    protected byte[] MusicData = [];

    protected MidiParser(int source = -1)
    {
        _source = source;
        ClearTracks();
        for (int i = 0; i < MaximumSubtracks; i++)
        {
            _nextSubtrackEvents[i].Clear();
            _nextSubtrackEvents[i].Subtrack = (byte)i;
        }

        _nextEvent = 0;
    }

    private void ClearTracks()
    {
        for (int t = 0; t < MaximumTracks; t++)
        {
            for (int s = 0; s < MaximumSubtracks; s++)
            {
                _tracks[t, s] = -1;
            }
        }

        Array.Fill(_numSubtracks, (byte)1);
    }

    public abstract bool LoadMusic(byte[] data);

    public virtual void SetMidiDriver(MidiDriver driver) => _driver = driver;

    /// <summary>The time in microseconds between <see cref="OnTimer"/> calls, from the driver.</summary>
    public void SetTimerRate(uint rate) => _timerRate = rate;

    public uint Ppqn => _ppqn;

    public uint Tempo => _tempo;

    public uint MicrosecondsPerTick => _psecPerTick;

    public int NumTracks => _numTracks;

    public int ActiveTrack => _activeTrack;

    public virtual uint Tick => _position.PlayTick;

    public bool IsPlaying => _position.IsTracking() && _doParse;

    public void Property(int prop, int value)
    {
        switch (prop)
        {
            case MpAutoLoop:
                _autoLoop = value != 0;
                break;
            case MpSmartJump:
                _smartJump = value != 0;
                break;
            case MpCenterPitchWheelOnUnload:
                _centerPitchWheelOnUnload = value != 0;
                break;
            case MpSendSustainOffOnNotesOff:
                _sendSustainOffOnNotesOff = value != 0;
                break;
            case MpDisableAllNotesOffMidiEvents:
                _disableAllNotesOffMidiEvents = value != 0;
                break;
            case MpDisableAutoStartPlayback:
                _disableAutoStartPlayback = value != 0;
                break;
        }
    }

    protected virtual void SendToDriver(uint b)
    {
        if (_source < 0)
        {
            _driver!.Send(b);
        }
        else
        {
            _driver!.Send(_source, b);
        }
    }

    protected void SendToDriver(int status, int firstOp, int secondOp) =>
        SendToDriver((uint)(byte)status | ((uint)(byte)firstOp << 8) | ((uint)(byte)secondOp << 16));

    protected virtual void SendMetaEventToDriver(byte type, ReadOnlySpan<byte> data) =>
        _driver!.MetaEvent(_source, type, data);

    public virtual void SetTempo(uint tempo)
    {
        _tempo = tempo;
        if (_ppqn != 0)
        {
            _psecPerTick = (tempo + (_ppqn >> 2)) / _ppqn;
        }
    }

    /// <summary>The conventional (SMF) variable length quantity: up to four 7-bit groups, high bit set on all but the last.</summary>
    internal static uint ReadVlq(byte[] data, ref int pos)
    {
        uint value = 0;
        for (int i = 0; i < 4; ++i)
        {
            byte str = data[pos];
            ++pos;
            value = (value << 7) | (uint)(str & 0x7F);
            if ((str & 0x80) == 0)
            {
                break;
            }
        }

        return value;
    }

    protected void ActiveNote(byte channel, byte note, bool active)
    {
        if (note >= 128 || channel >= 16)
        {
            return;
        }

        if (active)
        {
            _activeNotes[note] |= (ushort)(1 << channel);
        }
        else
        {
            _activeNotes[note] &= (ushort)~(1 << channel);
        }

        // see if there are hanging notes that can be cancelled
        for (int i = 0; i < _hangingNotes.Length; i++)
        {
            ref var ptr = ref _hangingNotes[i];
            if (ptr.Channel == channel && ptr.Note == note && ptr.TimeLeft != 0)
            {
                ptr.TimeLeft = 0;
                --_hangingNotesCount;
                break;
            }
        }
    }

    protected void HangingNote(byte channel, byte note, uint timeLeft, bool recycle = true)
    {
        if (_hangingNotesCount >= _hangingNotes.Length)
        {
            MidiDriver.Warning("MidiParser::hangingNote(): Exceeded polyphony");
            return;
        }

        int best = -1;
        for (int i = 0; i < _hangingNotes.Length; i++)
        {
            ref var ptr = ref _hangingNotes[i];
            if (ptr.Channel == channel && ptr.Note == note)
            {
                if (ptr.TimeLeft != 0 && ptr.TimeLeft < timeLeft && recycle)
                {
                    return;
                }

                best = i;
                if (ptr.TimeLeft != 0)
                {
                    if (recycle)
                    {
                        SendToDriver(0x80 | channel, note, 0);
                    }

                    --_hangingNotesCount;
                }

                break;
            }
            else if (best < 0 && ptr.TimeLeft == 0)
            {
                best = i;
            }
        }

        // a zero or negative note length (on and off in the same iteration) is played until the next cycle
        if (timeLeft == 0 || (timeLeft & 0x80000000) != 0)
        {
            timeLeft = 1;
        }

        if (best >= 0)
        {
            _hangingNotes[best].Channel = channel;
            _hangingNotes[best].Note = note;
            _hangingNotes[best].TimeLeft = timeLeft;
            ++_hangingNotesCount;
        }
        else
        {
            MidiDriver.Warning("MidiParser::hangingNote(): Internal error");
        }
    }

    /// <summary>
    /// MidiParser::onTimer: advances the play position by one timer period, turning off expired
    /// hanging notes and sending every event that falls within the period.
    /// </summary>
    public virtual void OnTimer()
    {
        // the SysEx delay can decrease whenever time passes, even when not parsing
        _sysExDelay -= _sysExDelay > _timerRate ? _timerRate : _sysExDelay;

        if (!_position.IsTracking() || _driver is null || !_doParse || _pause || !_driver.IsReady(_source))
        {
            return;
        }

        _abortParse = false;
        uint endTime = _position.PlayTime + _timerRate;

        // turn off the hanging notes that have expired
        if (_hangingNotesCount != 0)
        {
            for (int i = 0; i < _hangingNotes.Length; i++)
            {
                ref var ptr = ref _hangingNotes[i];
                if (ptr.TimeLeft != 0)
                {
                    if (ptr.TimeLeft <= _timerRate)
                    {
                        SendToDriver(0x80 | ptr.Channel, ptr.Note, 0);
                        ptr.TimeLeft = 0;
                        --_hangingNotesCount;
                    }
                    else
                    {
                        ptr.TimeLeft -= _timerRate;
                    }
                }
            }
        }

        bool loopEvent = false;
        while (!_abortParse)
        {
            // a copy: processEvent may re-parse the subtrack's slot (end of track looping)
            var info = _nextSubtrackEvents[_nextEvent];
            byte subtrack = info.Subtrack;

            uint eventTick = _position.Subtracks[subtrack].LastEventTick + info.Delta;
            uint eventTime = _position.LastEventTime + (eventTick - _position.LastEventTick) * _psecPerTick;

            if (_loopStartPoint == 0xFFFFFFFF && _loopStartPointMs != 0xFFFFFFFF && eventTime >= _loopStartPointMs)
            {
                _loopStartPoint = eventTick;
            }

            if (_loopStartPoint != 0xFFFFFFFF && _loopEndPoint != 0)
            {
                uint endTick = (endTime - _position.LastEventTime) / _psecPerTick + _position.LastEventTick;

                if ((_loopEndPoint != 0xFFFFFFFF && eventTick > _loopEndPoint && endTick > _loopEndPoint) ||
                    (eventTime > _loopEndPointMs && endTime > _loopEndPointMs))
                {
                    // loop
                    JumpToTick(_loopStartPoint);
                    _abortParse = true;
                    break;
                }
            }

            if (eventTime > endTime)
            {
                break;
            }

            if (!info.Noop)
            {
                // process the next event
                if (info.Event < 0x80)
                {
                    MidiDriver.Warning($"Bad command or running status {info.Event:X2}");
                    _position.StopTracking();
                    return;
                }

                if (info.Command == 0x8)
                {
                    ActiveNote(info.Channel, info.Param1, false);
                }
                else if (info.Command == 0x9)
                {
                    if (info.Length > 0)
                    {
                        HangingNote(info.Channel, info.Param1, info.Length * _psecPerTick - (endTime - eventTime));
                    }
                    else
                    {
                        ActiveNote(info.Channel, info.Param1, true);
                    }
                }

                // (SCUMM's Player::metaEvent may delete the parser, so the original returns
                // immediately when processEvent says so)
                if (!ProcessEvent(info))
                {
                    return;
                }
            }

            loopEvent |= info.Loop;

            if (!_abortParse)
            {
                _position.PlayTime = eventTime;
                _position.LastEventTime = eventTime;
                _position.Subtracks[subtrack].LastEventTime = eventTime;

                _position.PlayTick = eventTick;
                _position.LastEventTick = eventTick;
                _position.Subtracks[subtrack].LastEventTick = eventTick;

                if (_position.IsTracking(subtrack))
                {
                    ParseNextEvent(ref _nextSubtrackEvents[subtrack]);
                }

                DetermineNextEvent();
            }
        }

        if (!_abortParse)
        {
            _position.PlayTime = endTime;
            _position.PlayTick = (endTime - _position.LastEventTime) / _psecPerTick + _position.LastEventTick;
            if (loopEvent)
            {
                // an event looped (part of) the data: rebase the tracker so infinite looping
                // cannot overflow its time
                RebaseTracking();
            }
        }
    }

    protected virtual void RebaseTracking()
    {
        uint earliestLastEventTick = 0xFFFFFFFF;
        int earliestLastEventTickSubtrack = -1;
        for (int i = 0; i < _numSubtracks[_activeTrack]; i++)
        {
            if (_position.IsTracking(i) && _position.Subtracks[i].LastEventTick < earliestLastEventTick)
            {
                earliestLastEventTick = _position.Subtracks[i].LastEventTick;
                earliestLastEventTickSubtrack = i;
            }
        }

        if (earliestLastEventTickSubtrack == -1)
        {
            // shouldn't happen
            return;
        }

        uint earliestLastEventTime = _position.Subtracks[earliestLastEventTickSubtrack].LastEventTime;

        // subtract the same value from all times and ticks to keep a common timebase
        for (int i = 0; i < _numSubtracks[_activeTrack]; i++)
        {
            if (_position.IsTracking(i))
            {
                ref var subtrack = ref _position.Subtracks[i];
                subtrack.LastEventTime = subtrack.LastEventTime >= earliestLastEventTime ? subtrack.LastEventTime - earliestLastEventTime : 0;
                subtrack.LastEventTick -= earliestLastEventTick;
            }
        }

        _position.PlayTime = _position.PlayTime >= earliestLastEventTime ? _position.PlayTime - earliestLastEventTime : 0;
        _position.LastEventTime = _position.LastEventTime >= earliestLastEventTime ? _position.LastEventTime - earliestLastEventTime : 0;
        _position.PlayTick -= earliestLastEventTick;
        _position.LastEventTick -= earliestLastEventTick;
    }

    protected virtual void DetermineNextEvent()
    {
        uint lowestNextEventTick = 0xFFFFFFFF;
        int lowestNextEventTickSubtrack = -1;
        for (int i = 0; i < _numSubtracks[_activeTrack]; i++)
        {
            if (_position.IsTracking(i))
            {
                uint subtrackNextEventTick = _position.Subtracks[i].LastEventTick + _nextSubtrackEvents[i].Delta;
                if (subtrackNextEventTick < lowestNextEventTick)
                {
                    lowestNextEventTick = subtrackNextEventTick;
                    lowestNextEventTickSubtrack = i;
                }
            }
        }

        _nextEvent = lowestNextEventTickSubtrack >= 0 ? lowestNextEventTickSubtrack : 0;
    }

    /// <summary>Parses the event at the subtrack's play position into <paramref name="info"/> and advances the position.</summary>
    protected abstract void ParseNextEvent(ref EventInfo info);

    protected virtual void OnTrackStart(int track)
    {
    }

    protected virtual bool ProcessEvent(in EventInfo info, bool fireEvents = true)
    {
        if (info.Event == 0xF0)
        {
            // SysEx event
            if (fireEvents)
            {
                if (_sysExDelay > 0)
                {
                    // the delay since the previous SysEx hasn't passed yet
                    return false;
                }

                // drop a trailing 0xF7
                var data = info.DataSpan;
                ushort delay = data.Length > 0 && data[^1] == 0xF7
                    ? _driver!.SysExNoDelay(data[..^1])
                    : _driver!.SysExNoDelay(data);

                // in microseconds, so the next SysEx is delayed if necessary
                _sysExDelay = delay * 1000u;
            }
        }
        else if (info.Event == 0xFF)
        {
            // META event
            bool sendEventToDriver = true;
            if (info.Type == 0x2F)
            {
                // End of Track must be processed here as well as sent to the output device
                _position.StopTracking(info.Subtrack);
                if (!_position.IsTracking())
                {
                    // all subtracks have finished playing
                    if (_loopStartPoint != 0xFFFFFFFF && _loopEndPoint == 0)
                    {
                        JumpToTick(_loopStartPoint);
                    }
                    else if (_autoLoop)
                    {
                        JumpToTick(0);
                    }
                    else
                    {
                        StopPlaying();
                        if (fireEvents)
                        {
                            SendMetaEventToDriver(info.Type, info.DataSpan);
                        }
                    }

                    return false;
                }

                // no End of Track to the driver while other subtracks still play
                sendEventToDriver = false;
            }
            else if (info.Type == 0x51)
            {
                if (info.Length >= 3)
                {
                    var data = info.DataSpan;
                    SetTempo((uint)(data[0] << 16 | data[1] << 8 | data[2]));
                }
            }

            if (fireEvents && sendEventToDriver)
            {
                SendMetaEventToDriver(info.Type, info.DataSpan);
            }
        }
        else
        {
            if (fireEvents)
            {
                SendToDriver(info.Event, info.Param1, info.Param2);
            }
        }

        return true;
    }

    protected virtual void AllNotesOff()
    {
        if (_driver is null)
        {
            return;
        }

        // turn off all active notes
        for (int i = 0; i < 128; ++i)
        {
            for (int j = 0; j < 16; ++j)
            {
                if ((_activeNotes[i] & (1 << j)) != 0)
                {
                    SendToDriver(0x80 | j, i, 0);
                }
            }
        }

        // turn off all hanging notes
        for (int i = 0; i < _hangingNotes.Length; i++)
        {
            if (_hangingNotes[i].TimeLeft != 0)
            {
                SendToDriver(0x80 | _hangingNotes[i].Channel, _hangingNotes[i].Note, 0);
                _hangingNotes[i].TimeLeft = 0;
            }
        }

        _hangingNotesCount = 0;

        if (!_disableAllNotesOffMidiEvents)
        {
            // to be sure, an "All Notes Off" (not all MIDI devices support it)
            _driver.StopAllNotes(_sendSustainOffOnNotesOff);
        }

        Array.Clear(_activeNotes);
    }

    protected virtual void ResetTracking() => _position.Clear();

    public void SetLoopSection(uint startPoint, uint endPoint = 0)
    {
        if (endPoint != 0 && endPoint <= startPoint)
        {
            MidiDriver.Warning("MidiParser::setLoopSection - Attempt to set loop end point before start point");
            return;
        }

        _loopStartPoint = startPoint;
        _loopEndPoint = endPoint;
    }

    public void SetLoopSectionMicroseconds(uint startPoint, uint endPoint = 0)
    {
        if (endPoint != 0 && endPoint <= startPoint)
        {
            MidiDriver.Warning("MidiParser::setLoopSectionMicroseconds - Attempt to set loop end point before start point");
            return;
        }

        _loopStartPointMs = startPoint;
        _loopEndPointMs = endPoint;
        _loopStartPoint = startPoint == 0 ? 0 : 0xFFFFFFFF;
        _loopEndPoint = endPoint == 0 ? 0 : 0xFFFFFFFF;
    }

    public void ClearLoopSection()
    {
        _loopStartPoint = 0xFFFFFFFF;
        _loopEndPoint = 0xFFFFFFFF;
        _loopStartPointMs = 0xFFFFFFFF;
        _loopEndPointMs = 0xFFFFFFFF;
    }

    public bool SetTrack(int track)
    {
        if (track < 0 || track >= _numTracks)
        {
            return false;
        }

        // restarting a finished track through setTrack is allowed (KYRA relies on it)
        if (track == _activeTrack && IsPlaying)
        {
            return true;
        }

        if (_smartJump)
        {
            HangAllActiveNotes();
        }
        else if (IsPlaying)
        {
            AllNotesOff();
        }

        ResetTracking();
        _pause = false;
        Array.Clear(_activeNotes);
        if (_disableAutoStartPlayback)
        {
            _doParse = false;
        }

        for (int i = 0; i < MaximumSubtracks; i++)
        {
            _nextSubtrackEvents[i].Clear();
        }

        _nextEvent = 0;

        OnTrackStart(track);

        _activeTrack = track;
        for (int i = 0; i < _numSubtracks[_activeTrack]; i++)
        {
            _position.Subtracks[i].PlayPos = _tracks[_activeTrack, i];
            ParseNextEvent(ref _nextSubtrackEvents[i]);
        }

        DetermineNextEvent();
        return true;
    }

    public void StopPlaying()
    {
        if (IsPlaying)
        {
            AllNotesOff();
        }

        ResetTracking();
        _pause = false;
    }

    public bool StartPlaying()
    {
        if (_activeTrack >= _numTracks || _pause)
        {
            return false;
        }

        if (!_position.IsTracking())
        {
            for (int i = 0; i < MaximumSubtracks; i++)
            {
                _nextSubtrackEvents[i].Clear();
            }

            _nextEvent = 0;
            for (int i = 0; i < _numSubtracks[_activeTrack]; i++)
            {
                _position.Subtracks[i].PlayPos = _tracks[_activeTrack, i];
                ParseNextEvent(ref _nextSubtrackEvents[i]);
            }

            DetermineNextEvent();
        }

        _doParse = true;
        return true;
    }

    public void PausePlaying()
    {
        if (IsPlaying && !_pause)
        {
            _pause = true;
            AllNotesOff();
        }
    }

    public void ResumePlaying() => _pause = false;

    protected void HangAllActiveNotes()
    {
        // search for Note Off events until every active note is accounted for
        var tempActive = (ushort[])_activeNotes.Clone();
        var currentPos = _position.Clone();

        while (true)
        {
            int i;
            for (i = 0; i < 128; ++i)
            {
                if (tempActive[i] != 0)
                {
                    break;
                }
            }

            if (i == 128)
            {
                break;
            }

            if (_position.IsTracking(_nextSubtrackEvents[_nextEvent].Subtrack))
            {
                ParseNextEvent(ref _nextSubtrackEvents[_nextSubtrackEvents[_nextEvent].Subtrack]);
            }

            DetermineNextEvent();

            ref var next = ref _nextSubtrackEvents[_nextEvent];
            byte subtrack = next.Subtrack;
            uint eventTick = _position.Subtracks[subtrack].LastEventTick + next.Delta;
            if (next.Command == 0x8)
            {
                if ((tempActive[next.Param1] & (1 << next.Channel)) != 0)
                {
                    HangingNote(next.Channel, next.Param1, (eventTick - currentPos.LastEventTick) * _psecPerTick, false);
                    tempActive[next.Param1] &= (ushort)~(1 << next.Channel);
                }
            }
            else if (!_position.IsTracking() || (next.Event == 0xFF && next.Type == 0x2F))
            {
                _position.StopTracking(subtrack);
                if (!_position.IsTracking())
                {
                    // hit End of Track with active notes left
                    for (i = 0; i < 128; ++i)
                    {
                        for (int j = 0; j < 16; ++j)
                        {
                            if ((tempActive[i] & (1 << j)) != 0)
                            {
                                ActiveNote((byte)j, (byte)i, false);
                                SendToDriver(0x80 | j, i, 0);
                            }
                        }
                    }

                    break;
                }
            }

            _position.LastEventTick = eventTick;
            _position.Subtracks[subtrack].LastEventTick = eventTick;
        }

        _position.CopyFrom(currentPos);
    }

    public bool JumpToTick(uint tick, bool fireEvents = false, bool stopNotes = true, bool dontSendNoteOn = false)
    {
        if (_activeTrack >= _numTracks || _pause)
        {
            return false;
        }

        Debug.Assert(!_jumpingToTick, "jumpToTick is not re-entrant");
        _jumpingToTick = true;

        var currentPos = _position.Clone();
        int currentEvent = _nextEvent;
        var currentSubtrackEvents = (EventInfo[])_nextSubtrackEvents.Clone();

        ResetTracking();
        for (int i = 0; i < _numSubtracks[_activeTrack]; i++)
        {
            _position.Subtracks[i].PlayPos = _tracks[_activeTrack, i];
            ParseNextEvent(ref _nextSubtrackEvents[i]);
        }

        DetermineNextEvent();
        if (tick > 0)
        {
            while (true)
            {
                var info = _nextSubtrackEvents[_nextEvent];
                byte subtrack = info.Subtrack;
                uint eventTick = _position.Subtracks[subtrack].LastEventTick + info.Delta;
                if (eventTick >= tick)
                {
                    _position.PlayTime += (tick - _position.LastEventTick) * _psecPerTick;
                    _position.PlayTick = tick;
                    break;
                }

                // special processing for fast forwarding
                if (info.Command == 0x9 && dontSendNoteOn)
                {
                    // no Note On: doing so "warbles" some MT-32 instruments (ScummVM bug #9262)
                }
                else if (info.Event == 0xFF && info.Type == 0x2F)
                {
                    // end of track
                    _position.StopTracking(info.Subtrack);
                    if (!_position.IsTracking())
                    {
                        // the tick was not found: go back to where we were
                        _position.CopyFrom(currentPos);
                        _nextEvent = currentEvent;
                        Array.Copy(currentSubtrackEvents, _nextSubtrackEvents, _numSubtracks[_activeTrack]);
                        _jumpingToTick = false;
                        return false;
                    }
                }
                else
                {
                    ProcessEvent(info, fireEvents);
                }

                uint eventTime = _position.LastEventTime + (eventTick - _position.LastEventTick) * _psecPerTick;
                _position.PlayTime = eventTime;
                _position.LastEventTime = eventTime;
                _position.Subtracks[subtrack].LastEventTime = eventTime;

                _position.PlayTick = eventTick;
                _position.LastEventTick = eventTick;
                _position.Subtracks[subtrack].LastEventTick = eventTick;

                if (_position.IsTracking(subtrack))
                {
                    ParseNextEvent(ref _nextSubtrackEvents[subtrack]);
                }

                DetermineNextEvent();
            }
        }

        if (stopNotes)
        {
            if (!_smartJump || !currentPos.IsTracking())
            {
                AllNotesOff();
            }
            else
            {
                var targetPosition = _position.Clone();
                int targetEvent = _nextEvent;
                var targetSubtrackEvents = (EventInfo[])_nextSubtrackEvents.Clone();

                _position.CopyFrom(currentPos);
                _nextEvent = currentEvent;
                Array.Copy(currentSubtrackEvents, _nextSubtrackEvents, _numSubtracks[_activeTrack]);
                HangAllActiveNotes();

                _position.CopyFrom(targetPosition);
                _nextEvent = targetEvent;
                Array.Copy(targetSubtrackEvents, _nextSubtrackEvents, _numSubtracks[_activeTrack]);
            }
        }

        _abortParse = true;
        _jumpingToTick = false;
        return true;
    }

    public virtual void UnloadMusic()
    {
        if (_numTracks == 0)
        {
            // no music data loaded
            return;
        }

        StopPlaying();
        _numTracks = 0;
        _activeTrack = 255;
        _abortParse = true;
        ClearTracks();
        for (int i = 0; i < MaximumSubtracks; i++)
        {
            _nextSubtrackEvents[i].Clear();
            _nextSubtrackEvents[i].Subtrack = (byte)i;
        }

        _nextEvent = 0;
        ClearLoopSection();
        MusicData = [];

        if (_centerPitchWheelOnUnload && _driver is not null)
        {
            // center the pitch wheels for the next piece of music
            for (int i = 0; i < 16; ++i)
            {
                SendToDriver(0xE0 | i, 0, 0x40);
            }
        }
    }
}
