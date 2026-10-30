using System.Buffers.Binary;

namespace Gue.Audio.Midi;

/// <summary>
/// The XMIDI (Miles Audio extended MIDI) parser: a port of MidiParser_XMIDI in ScummVM's
/// audio/midiparser_xmidi.cpp, itself adapted from Exult. XMIDI is an IFF file (FORM XDIR with an
/// INFO track count, then CAT XMID holding a FORM XMID per track with optional TIMB and RBRN
/// chunks and the EVNT chunk). Events differ from SMF in three ways: deltas are sums of bytes
/// below 0x80, there is no running status, and Note On carries its duration (a VLQ in ticks)
/// instead of having a Note Off. Time is 120 ticks a second: PPQN 60 at a fixed 500000 µs tempo.
/// </summary>
/// <remarks>
/// A track's TIMB chunk goes to the driver when the track starts, if the driver takes timbre
/// chunks (<see cref="IMilesXmidiTimbres"/>, the Miles MT-32 driver). Left out: determineDataSize,
/// which MADE does not call. The callback trigger controller (0x77) calls
/// <see cref="CallbackProc"/>; MADE passes none.
/// </remarks>
internal sealed class MidiParserXmidi : MidiParser
{
    private const int MaximumTrackBranches = 128;

    // a META tempo event is always played at 500000 µs per quarter note
    private static readonly byte[] Tempo500K = [0x07, 0xA1, 0x20];

    private readonly Loop[] _loop = new Loop[4];
    private int _loopCount = -1;

    /// <summary>The sequence branches (RBRN) of each track: offsets into the data, -1 for none.</summary>
    private readonly int[,] _trackBranches = new int[MaximumTracks, MaximumTrackBranches];

    private readonly int[] _tracksTimbreList = new int[MaximumTracks];
    private readonly uint[] _tracksTimbreListSize = new uint[MaximumTracks];

    // _newTimbreListDriver: the driver, if it takes timbre chunks
    private IMilesXmidiTimbres? _newTimbreListDriver;

    /// <param name="callbackProc">XMidiCallbackProc for controller 0x77, or null (as MADE passes).</param>
    /// <param name="source">The driver source the events are sent with; MADE uses 0.</param>
    public MidiParserXmidi(Action<byte>? callbackProc = null, int source = -1)
        : base(source)
    {
        CallbackProc = callbackProc;
        ClearBranches();
    }

    public Action<byte>? CallbackProc { get; }

    /// <summary>setMidiDriver: also notes whether the driver takes the TIMB chunks.</summary>
    public override void SetMidiDriver(MidiDriver driver)
    {
        base.SetMidiDriver(driver);
        _newTimbreListDriver = driver as IMilesXmidiTimbres;
    }

    /// <summary>onTrackStart: hands the track's custom timbres to the driver.</summary>
    protected override void OnTrackStart(int track)
    {
        if (_newTimbreListDriver is not null && _tracksTimbreListSize[track] > 0)
        {
            _newTimbreListDriver.ProcessXmidiTimbreChunk(MusicData.AsSpan(_tracksTimbreList[track]), _tracksTimbreListSize[track]);
        }
    }

    private void ClearBranches()
    {
        for (int t = 0; t < MaximumTracks; t++)
        {
            for (int b = 0; b < MaximumTrackBranches; b++)
            {
                _trackBranches[t, b] = -1;
            }
        }
    }

    /// <summary>
    /// readVLQ2, the XMIDI delta: the sum of the bytes up to the first one with the high bit set
    /// (the event's status byte, which is not consumed).
    /// </summary>
    internal static uint ReadVlq2(byte[] data, ref int pos)
    {
        uint value = 0;
        while ((data[pos] & 0x80) == 0)
        {
            value += data[pos++];
        }

        return value;
    }

    protected override void ResetTracking()
    {
        base.ResetTracking();
        _loopCount = -1;
    }

    public bool HasJumpIndex(int index)
    {
        if (_activeTrack >= _numTracks)
        {
            return false;
        }

        return index is >= 0 and < MaximumTrackBranches && _trackBranches[_activeTrack, index] >= 0;
    }

    public bool JumpToIndex(int index, bool stopNotes = true)
    {
        if (_activeTrack >= _numTracks || _pause)
        {
            return false;
        }

        if (index is < 0 or >= MaximumTrackBranches || _trackBranches[_activeTrack, index] < 0)
        {
            MidiDriver.Warning($"MidiParser-XMIDI: jumpToIndex called with invalid sequence branch index {index:x}");
            return false;
        }

        _jumpingToTick = true;

        if (stopNotes)
        {
            if (!_smartJump || !_position.IsTracking())
            {
                AllNotesOff();
            }
            else
            {
                HangAllActiveNotes();
            }
        }

        ResetTracking();
        _position.Subtracks[0].PlayPos = _trackBranches[_activeTrack, index];
        ParseNextEvent(ref _nextSubtrackEvents[_nextEvent]);

        _jumpingToTick = false;
        return true;
    }

    protected override void ParseNextEvent(ref EventInfo info)
    {
        var data = MusicData;
        int playPos = _position.Subtracks[0].PlayPos;
        info.Start = playPos;
        info.Delta = ReadVlq2(data, ref playPos);
        info.Loop = false;

        // process the next event
        info.Event = data[playPos++];
        switch (info.Event >> 4)
        {
            case 0x9: // Note On
                info.Param1 = data[playPos++];
                info.Param2 = data[playPos++];
                info.Length = ReadVlq(data, ref playPos);
                if (info.Length == 0)
                {
                    // The AIL driver plays a length 0 note very briefly, but the parser treats it as
                    // an active note that waits for a Note Off, which XMIDI never has: make it 1.
                    info.Length = 1;
                }

                if (info.Param2 == 0)
                {
                    info.Event = (byte)(info.Channel | 0x80);
                    info.Length = 0;
                }

                break;

            case 0xC:
            case 0xD:
                info.Param1 = data[playPos++];
                info.Param2 = 0;
                break;

            case 0x8:
            case 0xA:
            case 0xE:
                info.Param1 = data[playPos++];
                info.Param2 = data[playPos++];
                break;

            case 0xB:
                info.Param1 = data[playPos++];
                info.Param2 = data[playPos++];

                // not a full XMIDI implementation, but "good enough" (ScummVM)
                switch (info.Param1)
                {
                    case 0x74: // XMIDI_CONTROLLER_FOR_LOOP: simplified XMIDI looping
                        if (_loopCount < _loop.Length - 1)
                        {
                            _loopCount++;
                        }
                        else
                        {
                            MidiDriver.Warning($"XMIDI: Exceeding maximum loop count {_loop.Length}");
                        }

                        _loop[_loopCount].Pos = playPos;
                        _loop[_loopCount].Repeat = info.Param2;
                        break;

                    case 0x75: // XMIDI_CONTROLLER_NEXT_BREAK
                        if (_loopCount >= 0)
                        {
                            if (info.Param2 < 64)
                            {
                                // end the current loop
                                _loopCount--;
                            }
                            else if (_loop[_loopCount].Repeat != 0)
                            {
                                if (--_loop[_loopCount].Repeat == 0)
                                {
                                    _loopCount--;
                                }
                                else
                                {
                                    playPos = _loop[_loopCount].Pos;
                                    info.Loop = true;
                                }
                            }
                            else
                            {
                                // repeat 0 means "loop forever"
                                playPos = _loop[_loopCount].Pos;
                                info.Loop = true;
                            }
                        }

                        break;

                    case 0x77: // XMIDI_CONTROLLER_CALLBACK_TRIG
                        CallbackProc?.Invoke(info.Param2);
                        break;

                    case 0x78: // XMIDI_CONTROLLER_SEQ_BRANCH_INDEX
                        // a branch point, converted to an RBRN entry by the XMIDI tool; not needed to play
                        break;

                    case 0x6e: // XMIDI_CONTROLLER_CHAN_LOCK
                    case 0x6f: // XMIDI_CONTROLLER_CHAN_LOCK_PROT
                    case 0x70: // XMIDI_CONTROLLER_VOICE_PROT
                    case 0x71: // XMIDI_CONTROLLER_TIMBRE_PROT
                    case 0x72: // XMIDI_CONTROLLER_BANK_CHANGE
                        // handled in the Miles drivers
                        break;

                    default:
                        // 0x73 XMIDI_CONTROLLER_IND_CTRL_PREFIX, 0x76 XMIDI_CONTROLLER_CLEAR_BB_COUNT
                        if (info.Param1 is >= 0x73 and <= 0x76)
                        {
                            MidiDriver.Warning($"Unsupported XMIDI controller {info.Param1} (0x{info.Param1:x2})");
                        }

                        break;
                }

                // the XMIDI controllers are still passed on to the driver, as in ScummVM
                break;

            case 0xF: // META or SysEx event
                switch (info.Event & 0x0F)
                {
                    case 0x2: // Song Position Pointer
                        info.Param1 = data[playPos++];
                        info.Param2 = data[playPos++];
                        break;

                    case 0x3: // Song Select
                        info.Param1 = data[playPos++];
                        info.Param2 = 0;
                        break;

                    case 0x6:
                    case 0x8:
                    case 0xA:
                    case 0xB:
                    case 0xC:
                    case 0xE:
                        info.Param1 = info.Param2 = 0;
                        break;

                    case 0x0: // SysEx
                        info.Length = ReadVlq(data, ref playPos);
                        info.Data = data;
                        info.DataOffset = playPos;
                        playPos += (int)info.Length;
                        break;

                    case 0xF: // META event
                        info.Type = data[playPos++];
                        info.Length = ReadVlq(data, ref playPos);
                        info.Data = data;
                        info.DataOffset = playPos;
                        playPos += (int)info.Length;
                        if (info.Type == 0x51 && info.Length == 3)
                        {
                            // tempo events are made a constant 500000
                            info.Data = Tempo500K;
                            info.DataOffset = 0;
                        }

                        break;

                    default:
                        MidiDriver.Warning($"MidiParser_XMIDI::parseNextEvent: Unsupported event code {info.Event:x}");
                        break;
                }

                break;
        }

        _position.Subtracks[0].PlayPos = playPos;
    }

    /// <summary>
    /// MidiParser_XMIDI::loadMusic: finds the tracks and starts playing the first one. The data is
    /// kept (ScummVM keeps the caller's pointer).
    /// </summary>
    public override bool LoadMusic(byte[] data)
    {
        _loopCount = -1;

        UnloadMusic();

        try
        {
            return Load(data);
        }
        catch (IndexOutOfRangeException)
        {
            // ScummVM reads past the end of a truncated file; here it is a failed load
            MidiDriver.Warning("XMIDI: truncated data");
            _numTracks = 0;
            MusicData = [];
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            MidiDriver.Warning("XMIDI: truncated data");
            _numTracks = 0;
            MusicData = [];
            return false;
        }
    }

    private static bool Is(byte[] data, int pos, string tag) =>
        pos + 4 <= data.Length && data[pos] == tag[0] && data[pos + 1] == tag[1] && data[pos + 2] == tag[2] && data[pos + 3] == tag[3];

    private static uint Read4High(byte[] data, ref int pos)
    {
        uint value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos));
        pos += 4;
        return value;
    }

    private static uint Read4Low(byte[] data, ref int pos)
    {
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
        pos += 4;
        return value;
    }

    private static ushort Read2Low(byte[] data, ref int pos)
    {
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
        pos += 2;
        return value;
    }

    private static string Tag(byte[] data, int pos) =>
        pos + 4 <= data.Length ? System.Text.Encoding.ASCII.GetString(data, pos, 4) : "????";

    private bool Load(byte[] data)
    {
        int pos = 0;

        if (!Is(data, pos, "FORM"))
        {
            return false;
        }

        pos += 4;

        uint len = Read4High(data, ref pos);
        int start = pos;

        if (Is(data, pos, "XMID"))
        {
            // XDIR-less XMIDI
            MidiDriver.Warning("XMIDI doesn't have XDIR");
            pos += 4;
            _numTracks = 1;
        }
        else if (!Is(data, pos, "XDIR"))
        {
            MidiDriver.Warning($"Expected 'XDIR' but found '{Tag(data, pos)}'");
            return false;
        }
        else
        {
            pos += 4;
            _numTracks = 0;

            for (uint i = 4; i < len; i++)
            {
                // 4 bytes of type, then the chunk length
                string type = Tag(data, pos);
                pos += 4;
                uint chunkLen = Read4High(data, ref pos);
                i += 8;

                if (type == "INFO")
                {
                    // must be at least 2 bytes long
                    if (chunkLen < 2)
                    {
                        MidiDriver.Warning($"Invalid chunk length {chunkLen} for 'INFO' block");
                        return false;
                    }

                    _numTracks = (byte)Read2Low(data, ref pos);

                    if (chunkLen > 2)
                    {
                        MidiDriver.Warning($"Chunk length {chunkLen} is greater than 2");
                    }

                    break;
                }

                // must align
                pos += (int)((chunkLen + 1) & ~1u);
                i += (chunkLen + 1) & ~1u;
            }

            // didn't get to fill the header
            if (_numTracks == 0)
            {
                MidiDriver.Warning("Didn't find a valid track count");
                return false;
            }

            // part 2: go to the right place
            pos = start + (int)((len + 1) & ~1u);

            if (!Is(data, pos, "CAT "))
            {
                MidiDriver.Warning($"Expected 'CAT ' but found '{Tag(data, pos)}'");
                return false;
            }

            pos += 4;

            // the length of the catalogue
            Read4High(data, ref pos);

            if (!Is(data, pos, "XMID"))
            {
                MidiDriver.Warning($"Expected 'XMID' but found '{Tag(data, pos)}'");
                return false;
            }

            pos += 4;
        }

        // an XMIDI: find where each track is
        if (_numTracks > MaximumTracks)
        {
            MidiDriver.Warning($"Can only handle {MaximumTracks} tracks but was handed {_numTracks}");
            _numTracks = 0;
            return false;
        }

        // the data must be in place for parsing (ScummVM points into it)
        MusicData = data;

        int tracksRead = 0;
        var branchOffsets = new uint[MaximumTrackBranches];
        ClearBranches();
        Array.Fill(_tracksTimbreList, -1);
        Array.Clear(_tracksTimbreListSize);
        while (tracksRead < _numTracks)
        {
            if (Is(data, pos, "FORM"))
            {
                // skip this plus the 4 bytes after it
                pos += 8;
            }
            else if (Is(data, pos, "XMID"))
            {
                pos += 4;
            }
            else if (Is(data, pos, "TIMB"))
            {
                // custom timbres: UINT16LE count, then (patch, bank) byte pairs
                pos += 4;
                len = Read4High(data, ref pos);
                _tracksTimbreList[tracksRead] = pos;
                _tracksTimbreListSize[tracksRead] = len;
                pos += (int)((len + 1) & ~1u);
            }
            else if (Is(data, pos, "EVNT"))
            {
                // what we're looking for at last
                _tracks[tracksRead, 0] = pos + 8; // skip the EVNT and length bytes
                _numSubtracks[tracksRead] = 1;
                pos += 4;
                len = Read4High(data, ref pos);
                pos += (int)((len + 1) & ~1u);

                // the branch index positions, from the track position just found
                for (int j = 0; j < MaximumTrackBranches; ++j)
                {
                    if (branchOffsets[j] != 0)
                    {
                        long branchPos = _tracks[tracksRead, 0] + (long)branchOffsets[j];
                        if (branchPos >= pos)
                        {
                            MidiDriver.Warning("Invalid sequence branch position (after track end)");
                            branchPos = _tracks[tracksRead, 0];
                        }

                        _trackBranches[tracksRead, j] = (int)branchPos;
                    }
                }

                // clear the branch offsets for the next track
                Array.Clear(branchOffsets);
                ++tracksRead;
            }
            else if (Is(data, pos, "RBRN"))
            {
                // optional branch point offsets
                pos += 4;
                len = Read4High(data, ref pos);
                int numBranches = (ushort)((len - 2) / 6);
                ushort numBranches2 = Read2Low(data, ref pos);
                if (numBranches != numBranches2)
                {
                    MidiDriver.Warning($"Number of sequence branch definitions {numBranches2} does not match RBRN block length {len}");
                    numBranches = 0;
                }

                for (int j = 0; j < numBranches; ++j)
                {
                    ushort index = Read2Low(data, ref pos);
                    if (index >= MaximumTrackBranches)
                    {
                        MidiDriver.Warning($"Invalid sequence branch index value {index:x}");
                        pos += 4;
                        continue;
                    }

                    // the offset from the start of the track
                    branchOffsets[index] = Read4Low(data, ref pos);
                }
            }
            else
            {
                MidiDriver.Warning($"Hit invalid block '{Tag(data, pos)}' while scanning for track locations");
                _numTracks = 0;
                MusicData = [];
                return false;
            }
        }

        // the track locations are established
        _ppqn = 60;
        ResetTracking();
        SetTempo(500000);

        // start playing the first track
        SetTrack(0);

        return true;
    }

    private struct Loop
    {
        public int Pos;
        public byte Repeat;
    }
}
