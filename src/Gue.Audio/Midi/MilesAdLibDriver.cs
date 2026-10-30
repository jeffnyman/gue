using System.Diagnostics;
using Gue.Audio.Opl;
using Gue.Core.Hosting;

namespace Gue.Audio.Midi;

/// <summary>
/// The Miles Audio (AIL 2) AdLib/OPL3 MIDI driver, a port of MidiDriver_Miles_AdLib in ScummVM's
/// audio/miles_adlib.cpp, driving a <see cref="DosBoxOpl"/>. MIDI channels pick timbres from a
/// Miles global timbre library (SAMPLE.AD); notes are given virtual FM voices, which are mapped
/// onto the chip's physical voices and, when those run out, stolen by priority.
/// </summary>
/// <remarks>
/// <para>
/// Of MidiDriver_Multisource (audio/mididrv_ms.cpp) only what this driver uses is here: source 0's
/// volume (always neutral, as MADE never changes it), the user volume scaling MADE turns on with
/// PROP_USER_VOLUME_SCALING (<see cref="MusicVolume"/>), controller defaults (none are set, so
/// applying them does nothing, as in ScummVM for MADE), deinitSource, and the timer callback.
/// Fades and instrument remapping are left out: MADE uses neither.
/// </para>
/// <para>
/// As in ScummVM with its default ("auto") OPL emulator setting, the chip is an OPL3: the first
/// emulator that claims OPL3 support in OPL::Config::detect is DOSBox's (MAME's is OPL2 only), so
/// MidiDriver_Miles_AdLib::open gets an OPL3 and runs 18 physical and 20 virtual voices with
/// stereo panning. The other chip types are kept for the downgrade paths of open().
/// </para>
/// </remarks>
internal sealed class MilesAdLibDriver : MidiDriver
{
    // miles.h
    private const byte MilesControllerSelectPatchBank = 114;
    private const byte MilesControllerProtectVoice = 112;
    private const byte MilesControllerProtectTimbre = 113;
    private const byte MilesControllerPitchRange = 6;

    private const int VirtualFmVoicesCountMax = 20; // MILES_ADLIB_VIRTUAL_FMVOICES_COUNT_MAX
    private const int PhysicalFmVoicesCountMax = 18; // MILES_ADLIB_PHYSICAL_FMVOICES_COUNT_MAX
    private const byte PercussionBank = 127; // MILES_ADLIB_PERCUSSION_BANK
    private const byte StereoPanningThresholdLeft = 27;
    private const byte StereoPanningThresholdRight = 100;

    /// <summary>MidiDriver_Multisource::DEFAULT_SOURCE_NEUTRAL_VOLUME; source 0 stays at it.</summary>
    private const int SourceNeutralVolume = 255;

    // kMilesAdLibUpdateFlags
    private const int UpdateReg20 = 1 << 0;
    private const int UpdateReg40 = 1 << 1;
    private const int UpdateReg60 = 1 << 2; // register 0x6x + 0x8x
    private const int UpdateRegC0 = 1 << 3;
    private const int UpdateRegE0 = 1 << 4;
    private const int UpdateRegA0 = 1 << 5; // register 0xAx + 0xBx
    private const int UpdateRegAll = 0x3F;

    private static readonly ushort[] Operator1Register =
    [
        0x0000, 0x0001, 0x0002, 0x0008, 0x0009, 0x000A, 0x0010, 0x0011, 0x0012,
        0x0100, 0x0101, 0x0102, 0x0108, 0x0109, 0x010A, 0x0110, 0x0111, 0x0112,
    ];

    private static readonly ushort[] Operator2Register =
    [
        0x0003, 0x0004, 0x0005, 0x000B, 0x000C, 0x000D, 0x0013, 0x0014, 0x0015,
        0x0103, 0x0104, 0x0105, 0x010B, 0x010C, 0x010D, 0x0113, 0x0114, 0x0115,
    ];

    private static readonly ushort[] ChannelRegister =
    [
        0x0000, 0x0001, 0x0002, 0x0003, 0x0004, 0x0005, 0x0006, 0x0007, 0x0008,
        0x0100, 0x0101, 0x0102, 0x0103, 0x0104, 0x0105, 0x0106, 0x0107, 0x0108,
    ];

    /// <summary>milesAdLibFrequencyLookUpTable, dumped from ADLIB.MDI by ScummVM.</summary>
    private static readonly ushort[] FrequencyLookUpTable =
    [
        0x02B2, 0x02B4, 0x02B7, 0x02B9, 0x02BC, 0x02BE, 0x02C1, 0x02C3, 0x02C6, 0x02C9, 0x02CB, 0x02CE,
        0x02D0, 0x02D3, 0x02D6, 0x02D8, 0x02DB, 0x02DD, 0x02E0, 0x02E3, 0x02E5, 0x02E8, 0x02EB, 0x02ED,
        0x02F0, 0x02F3, 0x02F6, 0x02F8, 0x02FB, 0x02FE, 0x0301, 0x0303, 0x0306, 0x0309, 0x030C, 0x030F,
        0x0311, 0x0314, 0x0317, 0x031A, 0x031D, 0x0320, 0x0323, 0x0326, 0x0329, 0x032B, 0x032E, 0x0331,
        0x0334, 0x0337, 0x033A, 0x033D, 0x0340, 0x0343, 0x0346, 0x0349, 0x034C, 0x034F, 0x0352, 0x0356,
        0x0359, 0x035C, 0x035F, 0x0362, 0x0365, 0x0368, 0x036B, 0x036F, 0x0372, 0x0375, 0x0378, 0x037B,
        0x037F, 0x0382, 0x0385, 0x0388, 0x038C, 0x038F, 0x0392, 0x0395, 0x0399, 0x039C, 0x039F, 0x03A3,
        0x03A6, 0x03A9, 0x03AD, 0x03B0, 0x03B4, 0x03B7, 0x03BB, 0x03BE, 0x03C1, 0x03C5, 0x03C8, 0x03CC,
        0x03CF, 0x03D3, 0x03D7, 0x03DA, 0x03DE, 0x03E1, 0x03E5, 0x03E8, 0x03EC, 0x03F0, 0x03F3, 0x03F7,
        0x03FB, 0x03FE, 0xFE01, 0xFE03, 0xFE05, 0xFE07, 0xFE08, 0xFE0A, 0xFE0C, 0xFE0E, 0xFE10, 0xFE12,
        0xFE14, 0xFE16, 0xFE18, 0xFE1A, 0xFE1C, 0xFE1E, 0xFE20, 0xFE21, 0xFE23, 0xFE25, 0xFE27, 0xFE29,
        0xFE2B, 0xFE2D, 0xFE2F, 0xFE31, 0xFE34, 0xFE36, 0xFE38, 0xFE3A, 0xFE3C, 0xFE3E, 0xFE40, 0xFE42,
        0xFE44, 0xFE46, 0xFE48, 0xFE4A, 0xFE4C, 0xFE4F, 0xFE51, 0xFE53, 0xFE55, 0xFE57, 0xFE59, 0xFE5C,
        0xFE5E, 0xFE60, 0xFE62, 0xFE64, 0xFE67, 0xFE69, 0xFE6B, 0xFE6D, 0xFE6F, 0xFE72, 0xFE74, 0xFE76,
        0xFE79, 0xFE7B, 0xFE7D, 0xFE7F, 0xFE82, 0xFE84, 0xFE86, 0xFE89, 0xFE8B, 0xFE8D, 0xFE90, 0xFE92,
        0xFE95, 0xFE97, 0xFE99, 0xFE9C, 0xFE9E, 0xFEA1, 0xFEA3, 0xFEA5, 0xFEA8, 0xFEAA, 0xFEAD, 0xFEAF,
    ];

    /// <summary>milesAdLibVolumeSensitivityTable, dumped from ADLIB.MDI by ScummVM.</summary>
    private static readonly byte[] VolumeSensitivityTable = [82, 85, 88, 91, 94, 97, 100, 103, 106, 109, 112, 115, 118, 121, 124, 127];

    /// <summary>milesAdLibPanningVolumeLookUpTable: MIDI panning to register volume for dual OPL2.</summary>
    private static readonly byte[] PanningVolumeLookUpTable = BuildPanningTable();

    private readonly OplType _oplType;
    private readonly int _modePhysicalFmVoicesCount;
    private readonly int _modeVirtualFmVoicesCount;
    private readonly bool _modeStereo;
    private readonly DosBoxOpl _opl;

    private readonly MilesAdLibInstrument[] _instruments;
    private readonly MidiChannelEntry[] _midiChannels = new MidiChannelEntry[MidiChannelCount];
    private readonly VirtualFmVoiceEntry[] _virtualFmVoices = new VirtualFmVoiceEntry[VirtualFmVoicesCountMax];
    private readonly PhysicalFmVoiceEntry[] _physicalFmVoices = new PhysicalFmVoiceEntry[PhysicalFmVoicesCountMax];

    // Older Miles Audio drivers did not do a circular assign for physical FM voices;
    // ScummVM always uses the circular one (Sherlock Holmes 2 needs it).
    private readonly bool _circularPhysicalAssignment = true;

    // so the first circular physical FM voice search starts at voice 0
    private int _circularPhysicalAssignmentFmVoice = PhysicalFmVoicesCountMax;

    // PROP_MILES_VERSION: MILES_VERSION_2 by default, and what MADE uses
    private readonly bool _milesVersion3;

    private int _userMusicVolume = AudioVolume.Unity;

    /// <param name="sampleRate">The rate the OPL renders at.</param>
    /// <param name="instruments">The timbres of SAMPLE.AD.</param>
    /// <param name="oplType">
    /// The chip ScummVM's open() would get; <see cref="OplType.Opl3"/> is what it gets with the
    /// DOSBox emulator.
    /// </param>
    /// <param name="milesVersion3">PROP_MILES_VERSION set to MILES_VERSION_3 (per-channel pitch bend range).</param>
    public MilesAdLibDriver(int sampleRate, MilesAdLibInstrument[] instruments, OplType oplType = OplType.Opl3, bool milesVersion3 = false)
    {
        _instruments = instruments;
        _milesVersion3 = milesVersion3;

        // constructor: set up for OPL3; open() downgrades for the other chips
        _oplType = oplType;
        _modeVirtualFmVoicesCount = 20;
        _modePhysicalFmVoicesCount = 18;
        _modeStereo = true;
        if (_oplType != OplType.Opl3)
        {
            _modeVirtualFmVoicesCount = 16;
            _modePhysicalFmVoicesCount = 9;
            _modeStereo = false;
        }

        // open()
        _opl = new DosBoxOpl(sampleRate, _oplType);
        ResetData();
        ApplyControllerDefaults(0xFF);
        _opl.Start(OnTimer, DosBoxOpl.DefaultCallbackFrequency);
        ResetAdLib();
    }

    /// <summary>MidiDriver_Miles_AdLib::getBaseTempo: 1000000 / OPL::OPL::kDefaultCallbackFrequency (4000 µs).</summary>
    public override uint BaseTempo => 1000000 / DosBoxOpl.DefaultCallbackFrequency;

    public OplType OplType => _oplType;

    public int InstrumentCount => _instruments.Length;

    /// <summary>The OPL, whose rendering drives <see cref="OnTimer"/>.</summary>
    public DosBoxOpl Opl => _opl;

    /// <summary>MidiDriver::setTimerCallback: called on every timer tick (every <see cref="BaseTempo"/> µs of audio).</summary>
    public Action? TimerCallback { get; set; }

    /// <summary>
    /// The user music volume, 0 to 256 (MidiDriver_Multisource::_userMusicVolume), which scales
    /// the operator volumes because MADE turns on PROP_USER_VOLUME_SCALING. ScummVM reads it from
    /// the music_volume setting (192 by default) in syncSoundSettings; here it defaults to
    /// <see cref="AudioVolume.Unity"/> since GUE's hosts apply the user's volume to the whole mix.
    /// </summary>
    public int MusicVolume
    {
        get => _userMusicVolume;
        set
        {
            _userMusicVolume = Math.Clamp(value, 0, AudioVolume.Unity);
            ApplySourceVolume(0xFF);
        }
    }

    /// <summary>The number of virtual FM voices sounding, for tests.</summary>
    internal int ActiveVirtualVoices => _virtualFmVoices.Take(_modeVirtualFmVoicesCount).Count(v => v.InUse);

    /// <summary>MidiDriver_Multisource::onTimer: fading (not ported) and then the timer callback.</summary>
    private void OnTimer() => TimerCallback?.Invoke();

    private void ResetData()
    {
        for (int i = 0; i < _virtualFmVoices.Length; i++)
        {
            _virtualFmVoices[i] = new VirtualFmVoiceEntry();
        }

        for (int i = 0; i < _physicalFmVoices.Length; i++)
        {
            _physicalFmVoices[i] = new PhysicalFmVoiceEntry();
        }

        for (int midiChannel = 0; midiChannel < MidiChannelCount; midiChannel++)
        {
            // defaults, were sent to the driver during driver initialization
            _midiChannels[midiChannel] = new MidiChannelEntry
            {
                CurrentVolume = 0x7F,
                CurrentPanning = 0x40, // center
                CurrentVolumeExpression = 127,

                // Miles Audio 2: hardcoded pitch range as a global (not channel specific), set to 12
                // Miles Audio 3: pitch range per MIDI channel; default 2 semitones
                CurrentPitchBender = MidiPitchBendDefault,
                CurrentPitchRange = (byte)(_milesVersion3 ? 2 : 12),
            };
        }
    }

    private void ResetAdLib()
    {
        if (_oplType == OplType.Opl3)
        {
            SetRegister(0x105, 1); // enable OPL3
            SetRegister(0x104, 0); // activate 18 2-operator FM voices
        }

        // enable waveform control on both operators
        SetRegister(0x01, _oplType == OplType.Opl3 ? 0 : 0x20);
        if (_oplType == OplType.Opl3)
        {
            SetRegister(0x101, 0);
        }

        // timer control
        SetRegister(0x02, 0);
        SetRegister(0x03, 0);
        SetRegister(0x04, 0x60);
        SetRegister(0x04, 0x80);

        // set note select and disable CSM mode
        SetRegister(0x08, 0);

        // disable rhythm; set vibrato and modulation depth to 1
        SetRegister(0xBD, 0xC0);

        // reset FM voice instrument data
        ResetAdLibOperatorRegisters(0x20, 1);
        ResetAdLibOperatorRegisters(0x40, 0x3F);
        ResetAdLibOperatorRegisters(0x60, 0xFF);
        ResetAdLibOperatorRegisters(0x80, 0x0F);
        ResetAdLibFmVoiceChannelRegisters(0xA0, 0);
        ResetAdLibFmVoiceChannelRegisters(0xB0, 0);
        ResetAdLibFmVoiceChannelRegisters(0xC0, 0);
        ResetAdLibOperatorRegisters(0xE0, 0);
    }

    private void ResetAdLibOperatorRegisters(int baseRegister, int value)
    {
        for (int physicalFmVoice = 0; physicalFmVoice < _modePhysicalFmVoicesCount; physicalFmVoice++)
        {
            SetRegister(baseRegister + Operator1Register[physicalFmVoice], value);
            SetRegister(baseRegister + Operator2Register[physicalFmVoice], value);
        }
    }

    private void ResetAdLibFmVoiceChannelRegisters(int baseRegister, int value)
    {
        for (int physicalFmVoice = 0; physicalFmVoice < _modePhysicalFmVoicesCount; physicalFmVoice++)
        {
            SetRegister(baseRegister + ChannelRegister[physicalFmVoice], value);
        }
    }

    public override void Send(uint b)
    {
        byte command = (byte)(b & 0xf0);
        byte channel = (byte)(b & 0xf);
        byte op1 = (byte)((b >> 8) & 0xff);
        byte op2 = (byte)((b >> 16) & 0xff);

        switch (command)
        {
            case 0x80:
                NoteOff(channel, op1);
                break;
            case 0x90:
                NoteOn(channel, op1, op2);
                break;
            case 0xb0: // control change
                ControlChange(channel, op1, op2);
                break;
            case 0xc0: // program change
                ProgramChange(channel, op1);
                break;
            case 0xa0: // polyphonic key pressure (aftertouch)
            case 0xd0: // channel pressure (aftertouch)
                // aftertouch doesn't seem to be implemented in the Miles Audio AdLib driver
                break;
            case 0xe0:
                PitchBendChange(channel, op1, op2);
                break;
            case 0xf0: // SysEx
                Warning($"MILES-ADLIB: SysEx: {b:x}");
                break;
            default:
                Warning($"MILES-ADLIB: Unknown event {command:x2}");
                break;
        }
    }

    /// <summary>send(int8 source, uint32 b): only source 0 (or none) is played ("TODO Implement proper multisource support").</summary>
    public override void Send(int source, uint b)
    {
        if (source is -1 or 0)
        {
            Send(b);
        }
    }

    public override void MetaEvent(int source, byte type, ReadOnlySpan<byte> data)
    {
        if (type == MidiMetaEndOfTrack && source >= 0)
        {
            // stop hanging notes and release resources used by this source
            DeinitSource((byte)source);
        }
    }

    /// <summary>stopAllNotes(uint8 source, uint8 channel): releases the voices of a channel, or all with 0xFF.</summary>
    private void StopAllNotes(byte source, byte channel)
    {
        if (!(source == 0 || source == 0xFF))
        {
            return;
        }

        for (int i = 0; i < _modeVirtualFmVoicesCount; i++)
        {
            if (_virtualFmVoices[i].InUse && (channel == 0xFF || _virtualFmVoices[i].ActualMidiChannel == channel))
            {
                ReleaseFmVoice(i);
            }
        }
    }

    private void ApplySourceVolume(byte source)
    {
        if (!(source == 0 || source == 0xFF))
        {
            return;
        }

        for (int i = 0; i < _modeVirtualFmVoicesCount; i++)
        {
            if (_virtualFmVoices[i].InUse)
            {
                UpdatePhysicalFmVoice(i, true, UpdateReg40);
            }
        }
    }

    private int SearchFreeVirtualFmVoiceChannel()
    {
        for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
        {
            if (!_virtualFmVoices[virtualFmVoice].InUse)
            {
                return virtualFmVoice;
            }
        }

        return -1;
    }

    private int SearchFreePhysicalFmVoiceChannel()
    {
        if (!_circularPhysicalAssignment)
        {
            // older assign logic
            for (int physicalFmVoice = 0; physicalFmVoice < _modePhysicalFmVoicesCount; physicalFmVoice++)
            {
                if (!_physicalFmVoices[physicalFmVoice].InUse)
                {
                    return physicalFmVoice;
                }
            }
        }
        else
        {
            // newer one: remembers the last physical FM voice and searches from that spot
            int physicalFmVoice = _circularPhysicalAssignmentFmVoice;
            for (int count = 0; count < _modePhysicalFmVoicesCount; count++)
            {
                physicalFmVoice++;
                if (physicalFmVoice >= _modePhysicalFmVoicesCount)
                {
                    physicalFmVoice = 0;
                }

                if (!_physicalFmVoices[physicalFmVoice].InUse)
                {
                    _circularPhysicalAssignmentFmVoice = physicalFmVoice;
                    return physicalFmVoice;
                }
            }
        }

        return -1;
    }

    private void NoteOn(byte midiChannel, byte note, byte velocity)
    {
        if (velocity == 0)
        {
            NoteOff(midiChannel, note);
            return;
        }

        MilesAdLibInstrument? instrument;
        if (midiChannel == 9)
        {
            // percussion channel: the instrument is chosen by the note
            instrument = SearchInstrument(PercussionBank, note);
        }
        else
        {
            // the channel's instrument
            instrument = _midiChannels[midiChannel].CurrentInstrument;
        }

        if (instrument is null)
        {
            Warning("MILES-ADLIB: noteOn: invalid instrument");
            return;
        }

        int virtualFmVoice = SearchFreeVirtualFmVoiceChannel();
        if (virtualFmVoice == -1)
        {
            // out of virtual voices, can't do anything about it
            return;
        }

        // scale back velocity
        velocity = (byte)((velocity & 0x7F) >> 3);
        velocity = VolumeSensitivityTable[velocity];

        var voice = _virtualFmVoices[virtualFmVoice];
        if (midiChannel != 9)
        {
            voice.CurrentNote = note;
            voice.CurrentTransposition = instrument.Transposition;
        }
        else
        {
            // percussion channel: the timbre's transposition is the note to play
            voice.CurrentNote = (byte)instrument.Transposition;
            voice.CurrentTransposition = 0;
        }

        voice.InUse = true;
        voice.ActualMidiChannel = midiChannel;
        voice.CurrentOriginalMidiNote = note;
        voice.CurrentInstrument = instrument;
        voice.CurrentVelocity = velocity;
        voice.IsPhysical = false;
        voice.Sustained = false;
        voice.CurrentPriority = 32767;

        int physicalFmVoice = SearchFreePhysicalFmVoiceChannel();
        if (physicalFmVoice == -1)
        {
            // none found: go through priorities and reshuffle voices
            PrioritySort();
            return;
        }

        // another voice active on this MIDI channel
        _midiChannels[midiChannel].CurrentActiveVoicesCount++;

        // connect the virtual and the physical FM voice
        voice.IsPhysical = true;
        voice.PhysicalFmVoice = (byte)physicalFmVoice;
        _physicalFmVoices[physicalFmVoice].InUse = true;
        _physicalFmVoices[physicalFmVoice].VirtualFmVoice = (byte)virtualFmVoice;

        UpdatePhysicalFmVoice(virtualFmVoice, true, UpdateRegAll);
    }

    private void NoteOff(byte midiChannel, byte note)
    {
        // search through all virtual FM voices for the current MIDI channel + note
        for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
        {
            var voice = _virtualFmVoices[virtualFmVoice];
            if (voice.InUse && voice.ActualMidiChannel == midiChannel && voice.CurrentOriginalMidiNote == note)
            {
                if (_midiChannels[midiChannel].CurrentSustain >= 64)
                {
                    voice.Sustained = true;
                    continue;
                }

                ReleaseFmVoice(virtualFmVoice);
            }
        }
    }

    private void PrioritySort()
    {
        var virtualPriorities = new ushort[VirtualFmVoicesCountMax];
        int virtualFmVoicesCount = 0;

        // first calculate priorities for all virtual FM voices that are in use
        for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
        {
            var voice = _virtualFmVoices[virtualFmVoice];
            if (voice.InUse)
            {
                virtualFmVoicesCount++;

                var channel = _midiChannels[voice.ActualMidiChannel];
                ushort virtualPriority = channel.CurrentVoiceProtection >= 64
                    ? (ushort)0xFFFF // voice protection enabled
                    : voice.CurrentPriority;

                if (virtualPriority >= channel.CurrentActiveVoicesCount)
                {
                    virtualPriority -= channel.CurrentActiveVoicesCount;
                }
                else
                {
                    virtualPriority = 0; // overflow, should never happen
                }

                virtualPriorities[virtualFmVoice] = virtualPriority;
            }
        }

        while (virtualFmVoicesCount != 0)
        {
            ushort unvoicedHighestPriority = 0;
            int unvoicedHighestFmVoice = 0;
            ushort voicedLowestPriority = 65535;
            int voicedLowestFmVoice = 0;

            for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
            {
                var voice = _virtualFmVoices[virtualFmVoice];
                if (voice.InUse)
                {
                    ushort virtualPriority = virtualPriorities[virtualFmVoice];
                    if (!voice.IsPhysical)
                    {
                        // currently not physical, so unvoiced
                        if (virtualPriority >= unvoicedHighestPriority)
                        {
                            unvoicedHighestPriority = virtualPriority;
                            unvoicedHighestFmVoice = virtualFmVoice;
                        }
                    }
                    else
                    {
                        // currently physical, so voiced
                        if (virtualPriority <= voicedLowestPriority)
                        {
                            voicedLowestPriority = virtualPriority;
                            voicedLowestFmVoice = virtualFmVoice;
                        }
                    }
                }
            }

            if (unvoicedHighestPriority < voicedLowestPriority)
            {
                break; // done
            }

            if (unvoicedHighestPriority == 0)
            {
                break;
            }

            Debug.Assert(_virtualFmVoices[voicedLowestFmVoice].IsPhysical);
            Debug.Assert(!_virtualFmVoices[unvoicedHighestFmVoice].IsPhysical);

            // steal this physical voice
            byte physicalFmVoice = _virtualFmVoices[voicedLowestFmVoice].PhysicalFmVoice;
            ReleaseFmVoice(voicedLowestFmVoice);

            var unvoiced = _virtualFmVoices[unvoicedHighestFmVoice];
            _midiChannels[unvoiced.ActualMidiChannel].CurrentActiveVoicesCount++;

            unvoiced.IsPhysical = true;
            unvoiced.PhysicalFmVoice = physicalFmVoice;
            _physicalFmVoices[physicalFmVoice].InUse = true;
            _physicalFmVoices[physicalFmVoice].VirtualFmVoice = (byte)unvoicedHighestFmVoice;

            UpdatePhysicalFmVoice(unvoicedHighestFmVoice, true, UpdateRegAll);

            virtualFmVoicesCount--;
        }
    }

    private void ReleaseFmVoice(int virtualFmVoice)
    {
        var voice = _virtualFmVoices[virtualFmVoice];

        // virtual voice not actually played? -> exit
        if (!voice.IsPhysical)
        {
            voice.InUse = false;
            return;
        }

        byte midiChannel = voice.ActualMidiChannel;
        byte physicalFmVoice = voice.PhysicalFmVoice;

        // stop the note from playing
        UpdatePhysicalFmVoice(virtualFmVoice, false, UpdateRegA0);

        voice.IsPhysical = false;
        voice.InUse = false;
        _physicalFmVoices[physicalFmVoice].InUse = false;

        // one less voice active on this MIDI channel
        Debug.Assert(_midiChannels[midiChannel].CurrentActiveVoicesCount != 0);
        _midiChannels[midiChannel].CurrentActiveVoicesCount--;
    }

    private void ReleaseSustain(byte midiChannel)
    {
        // note off for every sustained note of the channel (which checks the sustain controller again)
        for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
        {
            var voice = _virtualFmVoices[virtualFmVoice];
            if (voice.InUse && voice.ActualMidiChannel == midiChannel && voice.Sustained)
            {
                NoteOff(midiChannel, voice.CurrentOriginalMidiNote);
            }
        }
    }

    private void UpdatePhysicalFmVoice(int virtualFmVoice, bool keyOn, int registerUpdateFlags)
    {
        var voice = _virtualFmVoices[virtualFmVoice];
        byte midiChannel = voice.ActualMidiChannel;

        if (!voice.IsPhysical)
        {
            // no physical FM voice assigned? -> ignore
            return;
        }

        int physicalFmVoice = voice.PhysicalFmVoice;
        var instrument = voice.CurrentInstrument!;
        var channel = _midiChannels[midiChannel];

        int op1Reg = Operator1Register[physicalFmVoice];
        int op2Reg = Operator2Register[physicalFmVoice];
        int channelReg = ChannelRegister[physicalFmVoice];

        int compositeVolume = 0;
        int leftVolume = 0;
        int rightVolume = 0;

        if ((registerUpdateFlags & UpdateReg40) != 0)
        {
            // calculate the new volume
            compositeVolume = channel.CurrentVolume * channel.CurrentVolumeExpression * 2;
            compositeVolume >>= 8; // get upmost 8 bits
            if (compositeVolume != 0)
            {
                compositeVolume++; // round up in case the result wasn't 0
            }

            compositeVolume = compositeVolume * voice.CurrentVelocity * 2;
            compositeVolume >>= 8;
            if (compositeVolume != 0)
            {
                compositeVolume++;
            }

            // scale by source volume (always neutral here)
            compositeVolume = compositeVolume * SourceNeutralVolume / SourceNeutralVolume;

            // PROP_USER_VOLUME_SCALING is on (MADE sets it); source 0 is music and nothing is muted
            compositeVolume = (compositeVolume * _userMusicVolume) >> 8;

            // source volume scaling might clip the volume, so reduce to maximum
            compositeVolume = Math.Min(compositeVolume, 0x7F);

            if (_oplType == OplType.DualOpl2)
            {
                // Miles pans dual OPL2 notes by playing the same note on the left and right chips
                // at different volumes, calculated from the panning value
                leftVolume = (PanningVolumeLookUpTable[channel.CurrentPanning] * compositeVolume) >> 7;
                if (leftVolume != 0)
                {
                    leftVolume++;
                }

                byte invertedPanning = (byte)(0 - (channel.CurrentPanning - 127));
                rightVolume = (PanningVolumeLookUpTable[invertedPanning] * compositeVolume) >> 7;
                if (rightVolume != 0)
                {
                    rightVolume++;
                }

                // uint8 in the original
                leftVolume &= 0xFF;
                rightVolume &= 0xFF;
            }
        }

        if ((registerUpdateFlags & UpdateReg20) != 0)
        {
            // amplitude modulation / vibrato / envelope generator type / keyboard scaling rate / modulator frequency multiple
            int reg20op1 = instrument.Reg20Op1;
            int reg20op2 = instrument.Reg20Op2;

            if (channel.CurrentModulation >= 64)
            {
                // set bit 6 (vibrato)
                reg20op1 |= 0x40;
                reg20op2 |= 0x40;
            }

            SetRegister(0x20 + op1Reg, reg20op1);
            SetRegister(0x20 + op2Reg, reg20op2);
        }

        if ((registerUpdateFlags & UpdateReg40) != 0)
        {
            // volume (level key scaling / total level)
            int reg40op1 = instrument.Reg40Op1;
            int reg40op2 = instrument.Reg40Op2;

            int volumeOp1 = ~reg40op1 & 0x3F;
            int volumeOp2 = ~reg40op2 & 0x3F;

            if (_oplType != OplType.DualOpl2)
            {
                if ((instrument.RegC0 & 1) != 0)
                {
                    // operator 2 enabled (additive): scale operator 1 too
                    volumeOp1 = volumeOp1 * compositeVolume / 127;
                }

                // the 2nd operator is always scaled
                volumeOp2 = volumeOp2 * compositeVolume / 127;

                volumeOp1 = ~volumeOp1 & 0x3F; // negate it to get the register value
                volumeOp2 = ~volumeOp2 & 0x3F;
                reg40op1 = (reg40op1 & 0xC0) | volumeOp1; // keep "scaling level" and merge in our volume
                reg40op2 = (reg40op2 & 0xC0) | volumeOp2;

                SetRegister(0x40 + op1Reg, reg40op1);
                SetRegister(0x40 + op2Reg, reg40op2);
            }
            else
            {
                // separate register values for the left and right OPL2 chip
                int volumeLeftOp1 = volumeOp1;
                int volumeRightOp1 = volumeOp1;

                if ((instrument.RegC0 & 1) != 0)
                {
                    volumeLeftOp1 = (volumeLeftOp1 * leftVolume / 127) & 0xFF;
                    volumeRightOp1 = (volumeRightOp1 * rightVolume / 127) & 0xFF;
                }

                int volumeLeftOp2 = (volumeOp2 * leftVolume / 127) & 0xFF;
                int volumeRightOp2 = (volumeOp2 * rightVolume / 127) & 0xFF;

                volumeLeftOp1 = ~volumeLeftOp1 & 0x3F;
                volumeRightOp1 = ~volumeRightOp1 & 0x3F;
                volumeLeftOp2 = ~volumeLeftOp2 & 0x3F;
                volumeRightOp2 = ~volumeRightOp2 & 0x3F;

                SetRegisterStereo(0x40 + op1Reg, (reg40op1 & 0xC0) | volumeLeftOp1, (reg40op1 & 0xC0) | volumeRightOp1);
                SetRegisterStereo(0x40 + op2Reg, (reg40op2 & 0xC0) | volumeLeftOp2, (reg40op2 & 0xC0) | volumeRightOp2);
            }
        }

        if ((registerUpdateFlags & UpdateReg60) != 0)
        {
            // attack rate / decay rate, sustain level / release rate
            SetRegister(0x60 + op1Reg, instrument.Reg60Op1);
            SetRegister(0x60 + op2Reg, instrument.Reg60Op2);
            SetRegister(0x80 + op1Reg, instrument.Reg80Op1);
            SetRegister(0x80 + op2Reg, instrument.Reg80Op2);
        }

        if ((registerUpdateFlags & UpdateRegE0) != 0)
        {
            // waveform select
            SetRegister(0xE0 + op1Reg, instrument.RegE0Op1);
            SetRegister(0xE0 + op2Reg, instrument.RegE0Op2);
        }

        if ((registerUpdateFlags & UpdateRegC0) != 0)
        {
            // feedback / algorithm
            int regC0 = instrument.RegC0;

            if (_oplType == OplType.Opl3)
            {
                // panning for OPL3
                byte panning = channel.CurrentPanning;
                if (panning <= StereoPanningThresholdLeft)
                {
                    regC0 |= 0x20; // left speaker only
                }
                else if (panning >= StereoPanningThresholdRight)
                {
                    regC0 |= 0x10; // right speaker only
                }
                else
                {
                    regC0 |= 0x30; // center
                }
            }

            SetRegister(0xC0 + channelReg, regC0);
        }

        if ((registerUpdateFlags & UpdateRegA0) != 0)
        {
            // frequency / key on: octave / F-number / key on
            if (!keyOn)
            {
                // turn off the note: remove bit 5 "key on"
                byte regB0 = (byte)(_physicalFmVoices[physicalFmVoice].CurrentB0hReg & 0x1F);
                SetRegister(0xB0 + channelReg, regB0);
            }
            else
            {
                // turn on the note: calculate frequency, octave...
                short pitchBender = (short)channel.CurrentPitchBender;
                byte pitchRange = channel.CurrentPitchRange;
                int currentNote = voice.CurrentNote;

                pitchBender -= 0x2000;
                pitchBender = (short)(pitchBender >> 5); // divide by 32
                pitchBender = (short)(pitchBender * pitchRange); // pitch range 12: now +0x0C00 to -0xC00

                // ScummVM adds _virtualFmVoices->currentTransposition, the transposition of virtual
                // voice 0, not of this voice; kept as is, since that is what ScummVM plays
                currentNote += _virtualFmVoices[0].CurrentTransposition;

                // normalize the note
                currentNote -= 24;
                do
                {
                    currentNote += 12;
                }
                while (currentNote < 0);
                currentNote += 12;

                do
                {
                    currentNote -= 12;
                }
                while (currentNote > 95);

                // combine note + pitch bender, also adjust by 8 for rounding
                currentNote = (short)((currentNote << 8) + pitchBender + 8);
                currentNote >>= 4; // get the actual note

                // normalize
                currentNote -= 12 * 16;
                do
                {
                    currentNote += 12 * 16;
                }
                while (currentNote < 0);

                currentNote += 12 * 16;
                do
                {
                    currentNote -= 12 * 16;
                }
                while (currentNote > (96 * 16) - 1);

                int physicalNote = currentNote >> 4;
                int halfTone = physicalNote % 12;

                int frequencyIdx = (halfTone << 4) + (currentNote & 0x0F);
                Debug.Assert(frequencyIdx < FrequencyLookUpTable.Length);
                int frequency = FrequencyLookUpTable[frequencyIdx];

                byte octave = (byte)((physicalNote / 12) - 1);

                if ((frequency & 0x8000) != 0)
                {
                    octave++;
                }

                if ((octave & 0x80) != 0)
                {
                    octave++;
                    frequency >>= 1;
                }

                byte regA0 = (byte)(frequency & 0xFF);
                byte regB0 = (byte)(((frequency >> 8) & 0x03) | (octave << 2) | 0x20);

                SetRegister(0xA0 + channelReg, regA0);
                SetRegister(0xB0 + channelReg, regB0);

                _physicalFmVoices[physicalFmVoice].CurrentB0hReg = regB0;
            }
        }
    }

    private void ControlChange(byte midiChannel, byte controllerNumber, byte controllerValue)
    {
        int registerUpdateFlags = 0;
        var channel = _midiChannels[midiChannel];

        switch (controllerNumber)
        {
            case MilesControllerSelectPatchBank:
                channel.CurrentPatchBank = controllerValue;
                break;

            case MilesControllerProtectVoice:
                channel.CurrentVoiceProtection = controllerValue;
                break;

            case MilesControllerProtectTimbre:
                // can be ignored, because timbres are not cached at all
                break;

            case MidiControllerModulation:
                channel.CurrentModulation = controllerValue;
                registerUpdateFlags = UpdateReg20;
                break;

            case MidiControllerVolume:
                channel.CurrentVolume = controllerValue;
                registerUpdateFlags = UpdateReg40;
                break;

            case MidiControllerExpression:
                channel.CurrentVolumeExpression = controllerValue;
                registerUpdateFlags = UpdateReg40;
                break;

            case MidiControllerPanning:
                channel.CurrentPanning = controllerValue;
                if (_modeStereo)
                {
                    // update the register only in stereo mode
                    registerUpdateFlags = UpdateRegC0;
                }

                break;

            case MidiControllerSustain:
                channel.CurrentSustain = controllerValue;
                if (controllerValue < 64)
                {
                    ReleaseSustain(midiChannel);
                }

                break;

            case MilesControllerPitchRange:
                // In fact the data entry MSB controller; MSS assumes any use of it sets the pitch
                // bend range. Miles Audio 3 feature.
                if (_milesVersion3)
                {
                    channel.CurrentPitchRange = controllerValue;
                }

                break;

            case MidiControllerResetAllControllers:
                channel.CurrentSustain = 0;
                ReleaseSustain(midiChannel);
                channel.CurrentModulation = 0;
                channel.CurrentVolumeExpression = 127;
                channel.CurrentPitchBender = MidiPitchBendDefault;
                registerUpdateFlags = UpdateReg20 | UpdateReg40 | UpdateRegA0;
                break;

            case MidiControllerAllNotesOff:
                for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
                {
                    var voice = _virtualFmVoices[virtualFmVoice];
                    if (voice.InUse && voice.ActualMidiChannel == midiChannel)
                    {
                        // ScummVM passes currentNote (the transposed percussion note on channel 9)
                        // where noteOff matches currentOriginalMidiNote; kept as is
                        NoteOff(midiChannel, voice.CurrentNote);
                    }
                }

                break;
        }

        if (registerUpdateFlags != 0)
        {
            for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
            {
                var voice = _virtualFmVoices[virtualFmVoice];
                if (voice.InUse && voice.ActualMidiChannel == midiChannel)
                {
                    UpdatePhysicalFmVoice(virtualFmVoice, true, registerUpdateFlags);
                }
            }
        }
    }

    private void ProgramChange(byte midiChannel, byte patchId)
    {
        // (no instrument remapping: MADE sets none)
        byte patchBank = _midiChannels[midiChannel].CurrentPatchBank;

        // is there data for the requested instrument?
        var instrument = SearchInstrument(patchBank, patchId);
        if (instrument is null)
        {
            Warning($"MILES-ADLIB: unknown instrument requested ({patchBank}, {patchId})");
            return;
        }

        // remember it for the MIDI channel
        _midiChannels[midiChannel].CurrentInstrument = instrument;
        _midiChannels[midiChannel].CurrentProgram = patchId;
    }

    private MilesAdLibInstrument? SearchInstrument(byte bankId, byte patchId)
    {
        foreach (var instrument in _instruments)
        {
            if (instrument.BankId == bankId && instrument.PatchId == patchId)
            {
                return instrument;
            }
        }

        return null;
    }

    private void PitchBendChange(byte midiChannel, byte parameter1, byte parameter2)
    {
        // Miles Audio actually didn't shift parameter 2 down by 1 here, so in memory it used a
        // 15-bit pitch bender with 0x4000 as the default (ScummVM's note)
        if ((parameter1 & 0x80) != 0 || (parameter2 & 0x80) != 0)
        {
            Warning("MILES-ADLIB: invalid pitch bend change");
            return;
        }

        _midiChannels[midiChannel].CurrentPitchBender = (ushort)(parameter1 | (parameter2 << 7));
        for (int virtualFmVoice = 0; virtualFmVoice < _modeVirtualFmVoicesCount; virtualFmVoice++)
        {
            var voice = _virtualFmVoices[virtualFmVoice];
            if (voice.InUse && voice.ActualMidiChannel == midiChannel)
            {
                UpdatePhysicalFmVoice(virtualFmVoice, true, UpdateRegA0);
            }
        }
    }

    private void DeinitSource(byte source)
    {
        if (!(source == 0 || source == 0xFF))
        {
            return;
        }

        // turn off sustained notes
        for (int i = 0; i < MidiChannelCount; i++)
        {
            ControlChange((byte)i, MidiControllerSustain, 0);
        }

        // MidiDriver_Multisource::deinitSource: stop fades (there are none) and turn off non-sustained notes
        StopAllNotes(source, 0xFF);

        ApplyControllerDefaults(source);
    }

    /// <summary>
    /// applyControllerDefaults: sets the channel controllers that have a default configured with
    /// MidiDriver_Multisource::setControllerDefault. MADE configures none (every default is -1),
    /// so this changes nothing; the method is kept to mark where ScummVM calls it.
    /// </summary>
    private static void ApplyControllerDefaults(byte source)
    {
        _ = source;
    }

    private void SetRegister(int reg, int value)
    {
        if ((reg & 0x100) == 0 || _oplType == OplType.DualOpl2)
        {
            _opl.Write(0x220, reg);
            _opl.Write(0x221, value);
        }

        if ((reg & 0x100) != 0 || _oplType == OplType.DualOpl2)
        {
            _opl.Write(0x222, reg & 0xFF);
            _opl.Write(0x223, value);
        }
    }

    private void SetRegisterStereo(int reg, int valueLeft, int valueRight)
    {
        _opl.Write(0x220, reg);
        _opl.Write(0x221, valueLeft);
        _opl.Write(0x222, reg);
        _opl.Write(0x223, valueRight);
    }

    private static byte[] BuildPanningTable()
    {
        // 0, 2, 4 ... 124 for panning 0 to 62, then 127 from panning 63 on
        var table = new byte[128];
        for (int i = 0; i < 128; i++)
        {
            table[i] = (byte)(i < 63 ? i * 2 : 127);
        }

        return table;
    }

    /// <summary>MidiChannelEntry: the state of a MIDI channel (not of an OPL voice).</summary>
    private sealed class MidiChannelEntry
    {
        public byte CurrentPatchBank;
        public MilesAdLibInstrument? CurrentInstrument;
        public byte CurrentProgram;
        public ushort CurrentPitchBender = MidiPitchBendDefault;
        public byte CurrentPitchRange;
        public byte CurrentVoiceProtection;
        public byte CurrentVolume;
        public byte CurrentVolumeExpression;
        public byte CurrentPanning;
        public byte CurrentModulation;
        public byte CurrentSustain;
        public byte CurrentActiveVoicesCount;
    }

    /// <summary>VirtualFmVoiceEntry: a note being played, whether or not it has a chip voice.</summary>
    private sealed class VirtualFmVoiceEntry
    {
        public bool InUse;
        public byte ActualMidiChannel;
        public MilesAdLibInstrument? CurrentInstrument;
        public bool IsPhysical;
        public byte PhysicalFmVoice;
        public ushort CurrentPriority;
        public byte CurrentOriginalMidiNote;
        public byte CurrentNote;
        public short CurrentTransposition;
        public byte CurrentVelocity;
        public bool Sustained;
    }

    /// <summary>PhysicalFmVoiceEntry: one of the chip's voices.</summary>
    private sealed class PhysicalFmVoiceEntry
    {
        public bool InUse;
        public byte VirtualFmVoice;
        public byte CurrentB0hReg;
    }
}
