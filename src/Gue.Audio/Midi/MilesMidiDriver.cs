using System.Buffers.Binary;

namespace Gue.Audio.Midi;

/// <summary>
/// MidiDriver_Miles_Xmidi_Timbres (audio/miles.h): a driver that takes the timbre chunk (TIMB)
/// of each XMIDI track. The XMIDI parser hands it over when a track starts.
/// </summary>
internal interface IMilesXmidiTimbres
{
    /// <summary>
    /// processXMIDITimbreChunk: loads the custom timbres a track lists.
    /// </summary>
    /// <param name="timbreList">The chunk's data, running on to the end of the music data as ScummVM's pointer does.</param>
    /// <param name="timbreListSize">The chunk's length.</param>
    void ProcessXmidiTimbreChunk(ReadOnlySpan<byte> timbreList, uint timbreListSize);
}

/// <summary>
/// The Miles Audio (AIL 2) MT-32 MIDI driver, a port of MidiDriver_Miles_Midi in ScummVM's
/// audio/miles_midi.cpp as MADE creates it: MidiDriver_Miles_MIDI_create(MT_MT32, ""), on a
/// native MT-32. On top of <see cref="MidiDriverMt32Gm"/> it does the AIL initialization of the
/// MT-32 (part assignment, partial reserve, reverb and channel defaults), the XMIDI controllers
/// (patch banks, channel locking and protection, patch reverb and bender, reverb settings and the
/// three SysEx queues that write MT-32 memory) and keeps patches assigned to their timbres.
/// </summary>
/// <remarks>
/// <para>
/// MADE passes no instrument file (""), so there is no SAMPLE.MT timbre table: the XMIDI parser
/// still hands over each track's TIMB chunk, but installCustomTimbre finds no instrument for it
/// and nothing is installed. So no custom timbre is ever in use: searchCustomTimbre returns -1,
/// setupPatch always assigns the built-in timbre (group A or B) and writeRhythmSetup (controller
/// 58 with a custom timbre) is never reached; the instrument loading and timbre upload of
/// MidiDriver_Miles_MIDI_create and installCustomTimbre are left out.
/// </para>
/// <para>
/// Also left out: the GM device and GM data paths, and Miles version 3 (PROP_MILES_VERSION),
/// whose initialization differs; MADE uses the default, MILES_VERSION_2.
/// </para>
/// </remarks>
internal sealed class MilesMidiDriver : MidiDriverMt32Gm, IMilesXmidiTimbres
{
    // miles.h: the controllers Miles Audio supports
    private const byte MilesControllerSelectPatchBank = 114;
    private const byte MilesControllerProtectTimbre = 113;
    private const byte MilesControllerLockChannel = 110;
    private const byte MilesControllerProtectChannel = 111;
    private const byte MilesControllerPatchReverb = 59;
    private const byte MilesControllerPatchBender = 60;
    private const byte MilesControllerReverbMode = 61;
    private const byte MilesControllerReverbTime = 62;
    private const byte MilesControllerReverbLevel = 63;
    private const byte MilesControllerRhythmKeyTimbre = 58;

    // 3 SysEx controllers, each range 5: 32-36 for the 1st queue, 37-41 the 2nd, 42-46 the 3rd
    private const byte MilesControllerSysExRangeBegin = 32;
    private const byte MilesControllerSysExRangeEnd = 46;

    private const int MilesControllerSysExQueueCount = 3;
    private const int MilesControllerSysExQueueSize = 32;

    private const byte MilesControllerSysExCommandAddress1 = 0;
    private const byte MilesControllerSysExCommandAddress2 = 1;
    private const byte MilesControllerSysExCommandAddress3 = 2;
    private const byte MilesControllerSysExCommandData = 3;
    private const byte MilesControllerSysExCommandFinalData = 4;

    private const byte MilesControllerXmidiRangeBegin = 110;
    private const byte MilesControllerXmidiRangeEnd = 120;

    private const int MilesMt32PatchesCount = 128;

    private const byte MilesMt32TimbreBankStandardRoland = 0;
    private const byte MilesMt32TimbreBankMelodicModule = 127;

    /// <summary>MILES_DEFAULT_SOURCE_NEUTRAL_VOLUME: some engines using Miles assume 256.</summary>
    private const ushort MilesDefaultSourceNeutralVolume = 256;

    // MIDI channels 2-10 to parts 1-8 and rhythm
    private static readonly byte[] Mt32SysExChansSetup = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09];

    private static readonly byte[] Mt32SysExPartialReserveTable = [0x03, 0x04, 0x03, 0x04, 0x03, 0x04, 0x03, 0x04, 0x04];

    // reverb mode 0, reverb time 3, reverb level 2
    private static readonly byte[] Mt32SysExInitReverb = [0x00, 0x03, 0x02];

    private readonly MidiChannelEntry[] _midiChannels = new MidiChannelEntry[MidiChannelCount];
    private readonly byte[] _patchesBank = new byte[MilesMt32PatchesCount];
    private readonly MilesMt32SysExQueueEntry[] _milesSysExQueues = new MilesMt32SysExQueueEntry[MilesControllerSysExQueueCount];

    public MilesMidiDriver(MidiDriverEmulated driver)
        : base(driver)
    {
        for (int i = 0; i < MidiChannelCount; i++)
        {
            _midiChannels[i] = new MidiChannelEntry();
        }

        for (int i = 0; i < _milesSysExQueues.Length; i++)
        {
            _milesSysExQueues[i] = new MilesMt32SysExQueueEntry();
        }

        SetSourceNeutralVolume(MilesDefaultSourceNeutralVolume);
        SetSourceVolume(MilesDefaultSourceNeutralVolume);
    }

    /// <summary>The number of notes playing on an output channel, for tests.</summary>
    internal int ActiveNotes(int outputChannel) => _midiChannels[outputChannel].ActiveNotes;

    /// <summary>Whether an output channel is locked by a source, for tests.</summary>
    internal bool IsLocked(int outputChannel) => _midiChannels[outputChannel].Locked;

    /// <summary>initControlData: the channel data, with the MT-32 power-on volume, instruments and panning.</summary>
    protected override void InitControlData()
    {
        for (int i = 0; i < MidiChannelCount; ++i)
        {
            var currentData = new MilesMidiChannelControlData();
            _controlData[i] = _midiChannels[i].CurrentData = currentData;
            _midiChannels[i].UnlockData = new MilesMidiChannelControlData();
            currentData.Volume = currentData.ScaledVolume = Mt32DefaultChannelVolume;
            if (i is >= 1 and <= 8)
            {
                currentData.Program = Mt32DefaultInstruments[i - 1];
                currentData.PanPosition = Mt32DefaultPanning[i - 1];
            }
        }
    }

    /// <summary>
    /// initMidiDevice: the MT-32 reset, then what the AIL driver sets up: part assignment, partial
    /// reserve and reverb, and (Miles 2) volume and center panning on channels 2-10.
    /// </summary>
    protected override void InitMidiDevice()
    {
        base.InitMidiDevice();

        // additional Miles AIL specific initialization
        // init part/channel assignments
        SysExMt32(Mt32SysExChansSetup, (0x10 << 14) | (0x00 << 7) | 0x0D, false, true);

        // partial reserve table
        SysExMt32(Mt32SysExPartialReserveTable, (0x10 << 14) | (0x00 << 7) | 0x04, false, true);

        // init reverb
        SysExMt32(Mt32SysExInitReverb, (0x10 << 14) | (0x00 << 7) | 0x01, false, true);

        // Miles default controller values (MILES_VERSION_2). AIL did not get full GM support until
        // version 3.00, so the defaults were only sent on the MT-32 channels (2-10).
        for (int i = 1; i < 10; ++i)
        {
            // volume 7F (max)
            Send(-1, (byte)(MidiCommandControlChange | i), MidiControllerVolume, 0x7F);

            // panning center - not the MT-32 default for all channels
            Send(-1, (byte)(MidiCommandControlChange | i), MidiControllerPanning, 0x40);

            // The AIL driver also sends modulation 0, expression 7F, sustain off and pitch bend
            // neutral; these are the MT-32 defaults, so they are not sent.
        }
    }

    /// <summary>
    /// send(int8 source, uint32 b): maps the data channel of the source to its output channel
    /// (another channel when locked) and processes the event. A channel locked by another source
    /// only has its stored values updated (the unlock data), to be restored on unlocking.
    /// </summary>
    public override void Send(int source, uint b)
    {
        byte command = (byte)(b & 0xf0);
        byte dataChannel = (byte)(b & 0xf);
        byte op1 = (byte)((b >> 8) & 0xff);
        byte op2 = (byte)((b >> 16) & 0xff);
        byte outputChannel = source < 0 ? dataChannel : (byte)_channelMap[source, dataChannel];

        var outputChannelEntry = _midiChannels[outputChannel];

        // only send the message to the device if the channel is not locked, or locked by this source
        bool channelLockedByOtherSource = source >= 0 && outputChannelEntry.Locked &&
            outputChannelEntry.CurrentData.Source != source;

        // track controller changes on the current data if the message is sent, otherwise on the unlock data
        var controlData = channelLockedByOtherSource ? outputChannelEntry.UnlockData : outputChannelEntry.CurrentData;

        if (command == MidiCommandControlChange && op1 == MilesControllerLockChannel)
        {
            // The lock channel controller allocates an output channel for the events of this data
            // channel; the data channel is not used itself, so it should not be assigned to the
            // source, which processEvent would do: controlChange is called directly.
            ControlChange(outputChannel, op1, op2, source, controlData, channelLockedByOtherSource);
        }
        else
        {
            ProcessEvent(source, b, outputChannel, controlData, channelLockedByOtherSource);
        }

        // (ScummVM then counts note events, to mark the custom timbre of the channel as used
        // now; there are no custom timbres)
    }

    /// <summary>
    /// controlChange: the XMIDI controllers (patch bank, timbre protection, channel lock and
    /// protection), the MT-32 ones (patch reverb and bender, reverb mode, time and level) and the
    /// SysEx queues; the other XMIDI controllers (110-120) are not sent, and the rest go on to
    /// <see cref="MidiDriverMt32Gm.ControlChange"/>.
    /// </summary>
    protected override void ControlChange(byte outputChannel, byte controllerNumber, byte controllerValue, int source, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        var milesControlData = channelLockedByOtherSource ? _midiChannels[outputChannel].UnlockData : _midiChannels[outputChannel].CurrentData;

        // XMIDI controllers
        switch (controllerNumber)
        {
            case MilesControllerSelectPatchBank:
                milesControlData.CurrentPatchBank = controllerValue;
                return;

            case MilesControllerProtectTimbre:
                // protects the custom timbre set on the channel; there are none
                return;

            case MilesControllerLockChannel:
                if (source >= 0)
                {
                    if (controllerValue >= 0x40)
                    {
                        LockChannel((byte)source, outputChannel);
                    }
                    else
                    {
                        UnlockChannel(outputChannel);
                    }
                }

                return;

            case MilesControllerProtectChannel:
                if (source >= 0 && !_midiChannels[outputChannel].Locked)
                {
                    _midiChannels[outputChannel].LockProtected = controllerValue >= 0x40;
                    _midiChannels[outputChannel].ProtectedSource = controllerValue >= 0x40 ? source : -1;
                }

                return;
        }

        // XMIDI MT-32 specific controllers
        switch (controllerNumber)
        {
            case MilesControllerPatchReverb:
                WritePatchByte(milesControlData.Program, 6, controllerValue);
                if (!channelLockedByOtherSource)
                {
                    _driver.Send((uint)(MidiCommandProgramChange | outputChannel | (milesControlData.Program << 8)));
                }

                return;

            case MilesControllerPatchBender:
                WritePatchByte(milesControlData.Program, 4, controllerValue);
                if (!channelLockedByOtherSource)
                {
                    _driver.Send((uint)(MidiCommandProgramChange | outputChannel | (milesControlData.Program << 8)));
                }

                return;

            case MilesControllerReverbMode:
                WriteToSystemArea(1, controllerValue);
                return;

            case MilesControllerReverbTime:
                WriteToSystemArea(2, controllerValue);
                return;

            case MilesControllerReverbLevel:
                WriteToSystemArea(3, controllerValue);
                return;

            case MilesControllerRhythmKeyTimbre:
                // writeRhythmSetup, only with a custom timbre on the channel, which there never
                // is without SAMPLE.MT
                return;
        }

        // XMIDI MT-32 SysEx controllers
        if (controllerNumber is >= MilesControllerSysExRangeBegin and <= MilesControllerSysExRangeEnd)
        {
            // figure out which queue is accessed
            int sysExQueueNr = 0;
            controllerNumber -= MilesControllerSysExRangeBegin;
            while (controllerNumber > MilesControllerSysExCommandFinalData)
            {
                sysExQueueNr++;
                controllerNumber -= MilesControllerSysExCommandFinalData + 1;
            }

            var queue = _milesSysExQueues[sysExQueueNr];
            byte sysExPos = queue.DataPos;
            bool sysExSend = false;

            switch (controllerNumber)
            {
                case MilesControllerSysExCommandAddress1:
                    queue.TargetAddress &= 0x003FFF;
                    queue.TargetAddress |= (uint)controllerValue << 14;
                    break;
                case MilesControllerSysExCommandAddress2:
                    queue.TargetAddress &= 0x1FC07F;
                    queue.TargetAddress |= (uint)controllerValue << 7;
                    break;
                case MilesControllerSysExCommandAddress3:
                    queue.TargetAddress &= 0x1FFF80;
                    queue.TargetAddress |= controllerValue;
                    break;
                case MilesControllerSysExCommandData:
                    if (sysExPos < MilesControllerSysExQueueSize)
                    {
                        // space left: put the byte in the queue
                        queue.Data[sysExPos] = controllerValue;
                        sysExPos++;
                        queue.DataPos = sysExPos;
                        if (sysExPos >= MilesControllerSysExQueueSize)
                        {
                            // full: send it now
                            sysExSend = true;
                        }
                    }

                    break;
                case MilesControllerSysExCommandFinalData:
                    if (sysExPos < MilesControllerSysExQueueSize)
                    {
                        // space left: put the byte in the queue
                        queue.Data[sysExPos] = controllerValue;
                        sysExPos++;

                        // dataPos is not incremented: further Final Data commands resend the last
                        // address byte with the new value
                        sysExSend = true;
                    }

                    break;
            }

            if (sysExSend && sysExPos > 0)
            {
                // data actually available: send it
                SysExMt32(queue.Data.AsSpan(0, sysExPos), queue.TargetAddress, false, true);

                // point the target address at the final data byte, or at the end of the data
                // in case of an overflow
                queue.TargetAddress += queue.DataPos;

                // reset the queue's data buffer
                queue.DataPos = 0;
            }

            return;
        }

        if (controllerNumber is >= MilesControllerXmidiRangeBegin and <= MilesControllerXmidiRangeEnd)
        {
            // XMIDI controllers are not sent to the device
            return;
        }

        // other controllers
        base.ControlChange(outputChannel, controllerNumber, controllerValue, source, milesControlData, channelLockedByOtherSource);
    }

    /// <summary>addActiveNote: also counts the notes of the channel.</summary>
    protected override bool AddActiveNote(byte outputChannel, byte note, int source)
    {
        bool added = base.AddActiveNote(outputChannel, note, source);

        if (added)
        {
            _midiChannels[outputChannel].ActiveNotes++;
        }

        return added;
    }

    /// <summary>removeActiveNote: also counts the notes of the channel.</summary>
    protected override bool RemoveActiveNote(byte outputChannel, byte note, int source)
    {
        bool removed = base.RemoveActiveNote(outputChannel, note, source);

        if (removed)
        {
            if (_midiChannels[outputChannel].ActiveNotes == 0)
            {
                Warning($"MILES-MIDI: active notes 0 on channel {outputChannel} when turning off note {note:x}");
            }
            else
            {
                _midiChannels[outputChannel].ActiveNotes--;
            }
        }

        return removed;
    }

    /// <summary>removeActiveNotes: unregisters the sustained, or the not sustained, notes of a channel and counts them off.</summary>
    protected override void RemoveActiveNotes(byte outputChannel, bool sustainedNotes)
    {
        for (int i = 0; i < _maximumActiveNotes; ++i)
        {
            if (_activeNotes[i].Channel == outputChannel && _activeNotes[i].Sustain == sustainedNotes)
            {
                _activeNotes[i].Clear();
                if (_midiChannels[outputChannel].ActiveNotes == 0)
                {
                    Warning($"MILES-MIDI: active notes 0 on channel {outputChannel} (sustained {sustainedNotes}) when removing active notes");
                    continue;
                }

                --_midiChannels[outputChannel].ActiveNotes;
            }
        }
    }

    /// <summary>
    /// lockChannel: reserves an output channel for a source, mapped from the data channel; the
    /// channel's notes are stopped and its values saved, to be restored on unlocking.
    /// </summary>
    private void LockChannel(byte source, byte dataChannel)
    {
        int lockChannel = FindLockChannel();
        if (lockChannel == -1)
        {
            // try again, but consider lock protected channels
            lockChannel = FindLockChannel(true);
        }

        if (lockChannel == -1)
        {
            // no channel to lock
            return;
        }

        var channel = _midiChannels[lockChannel];

        // stopNotesOnChannel turns off sustain, so keep the current value for the unlock data
        bool currentSustain = channel.CurrentData.Sustain;

        StopNotesOnChannel((byte)lockChannel);

        channel.Locked = true;
        channel.LockDataChannel = dataChannel;
        _channelMap[source, dataChannel] = lockChannel;

        // copy the current controller values so they can be restored when unlocking the channel
        channel.UnlockData.CopyFrom(channel.CurrentData);
        channel.UnlockData.Sustain = currentSustain;
        channel.CurrentData.Source = source;

        // set any configured default controller values on the channel
        ApplyControllerDefaults(source, channel.CurrentData, (byte)lockChannel, false);

        // a volume change applies the new source volume
        ControlChange((byte)lockChannel, MidiControllerVolume, 0x7F, source, channel.CurrentData);
    }

    /// <summary>
    /// findLockChannel: from the highest (non-rhythm) channel down, the unlocked channel with the
    /// fewest active notes; protected channels only when asked.
    /// </summary>
    private int FindLockChannel(bool useProtectedChannels = false)
    {
        int potentialLockChannel = -1;
        int notes = 255;
        for (int i = MidiChannelCount - 1; i >= 0; --i)
        {
            if (!IsOutputChannelUsed(i) || i == MidiRhythmChannel || _midiChannels[i].Locked ||
                (!useProtectedChannels && _midiChannels[i].LockProtected))
            {
                continue;
            }

            if (_midiChannels[i].ActiveNotes < notes)
            {
                potentialLockChannel = i;
                notes = _midiChannels[i].ActiveNotes;
            }
        }

        return potentialLockChannel;
    }

    /// <summary>
    /// unlockChannel: stops the channel's notes, frees it and restores the controller values the
    /// other sources set while it was locked.
    /// </summary>
    private void UnlockChannel(byte outputChannel)
    {
        var channel = _midiChannels[outputChannel];
        if (!channel.Locked)
        {
            return;
        }

        StopNotesOnChannel(outputChannel);

        // unlock the channel
        channel.Locked = false;
        _channelMap[channel.CurrentData.Source, channel.LockDataChannel] = channel.LockDataChannel;
        channel.LockDataChannel = -1;
        channel.CurrentData.Source = channel.UnlockData.Source;

        // send the unlock data to the device to restore the channel
        var current = channel.CurrentData;
        var unlock = channel.UnlockData;
        if (unlock.Volume != 0xFF)
        {
            ControlChange(outputChannel, MidiControllerVolume, unlock.Volume, current.Source, current);
        }
        else
        {
            current.Volume = 0xFF;
        }

        if (current.Modulation != unlock.Modulation)
        {
            ControlChange(outputChannel, MidiControllerModulation, unlock.Modulation, current.Source, current);
        }

        if (current.PanPosition != unlock.PanPosition)
        {
            ControlChange(outputChannel, MidiControllerPanning, unlock.PanPosition, current.Source, current);
        }

        if (current.Expression != unlock.Expression)
        {
            ControlChange(outputChannel, MidiControllerExpression, unlock.Expression, current.Source, current);
        }

        if (current.Sustain != unlock.Sustain)
        {
            ControlChange(outputChannel, MidiControllerSustain, (byte)(unlock.Sustain ? 0x7F : 0x00), current.Source, current);
        }

        if (current.CurrentPatchBank != unlock.CurrentPatchBank)
        {
            ControlChange(outputChannel, MilesControllerSelectPatchBank, unlock.CurrentPatchBank, current.Source, current);
        }

        if (unlock.Program != 0xFF && (current.Program != unlock.Program || current.CurrentPatchBank != unlock.CurrentPatchBank))
        {
            ProgramChange(outputChannel, unlock.Program, current.Source, current);
        }

        if (current.PitchWheel != unlock.PitchWheel)
        {
            Send(current.Source, (byte)(MidiCommandPitchBend | outputChannel), (byte)(unlock.PitchWheel & 0x7F), (byte)((unlock.PitchWheel >> 7) & 0x7F));
        }
    }

    /// <summary>stopNotesOnChannel: sustain off, then "all notes off" if notes are playing.</summary>
    private void StopNotesOnChannel(byte outputChannelNumber)
    {
        var channel = _midiChannels[outputChannelNumber];
        if (channel.CurrentData.Sustain)
        {
            ControlChange(outputChannelNumber, MidiControllerSustain, 0, channel.CurrentData.Source, channel.CurrentData);
        }

        if (channel.ActiveNotes > 0)
        {
            ControlChange(outputChannelNumber, MidiControllerAllNotesOff, 0, channel.CurrentData.Source, channel.CurrentData);
        }
    }

    /// <summary>stopAllNotes(bool): also resets the note counts.</summary>
    public override void StopAllNotes(bool stopSustainedNotes = false)
    {
        base.StopAllNotes(stopSustainedNotes);

        for (int i = 0; i < MidiChannelCount; ++i)
        {
            if (IsOutputChannelUsed(i))
            {
                _midiChannels[i].ActiveNotes = 0;
            }
        }
    }

    /// <summary>
    /// programChange: when the channel's patch bank differs from the one the patch was set up
    /// with, assigns the patch its timbre (setupPatch) first.
    /// </summary>
    protected override void ProgramChange(byte outputChannel, byte patchId, int source, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        var milesControlData = channelLockedByOtherSource ? _midiChannels[outputChannel].UnlockData : _midiChannels[outputChannel].CurrentData;

        byte channelPatchBank = milesControlData.CurrentPatchBank;
        byte activePatchBank = _patchesBank[patchId];

        if (channelPatchBank != activePatchBank)
        {
            // associate the patch with a timbre
            SetupPatch(channelPatchBank, patchId);
        }

        // (for a custom patch ScummVM remembers the custom timbre: searchCustomTimbre finds none)

        base.ProgramChange(outputChannel, patchId, source, milesControlData, channelLockedByOtherSource);
    }

    /// <summary>
    /// searchCustomTimbre: the custom timbre slot holding a bank's patch, or -1. No slot is ever
    /// used, as installCustomTimbre never succeeds without an instrument file, so it is always -1.
    /// </summary>
    private static int SearchCustomTimbre(byte patchBank, byte patchId)
    {
        _ = patchBank;
        _ = patchId;
        return -1;
    }

    /// <summary>
    /// setupPatch: points an MT-32 patch at its timbre: a loaded custom timbre for a non-built-in
    /// bank, otherwise the built-in timbre of the same number (group A for 0-63, B for 64-127).
    /// </summary>
    private void SetupPatch(byte patchBank, byte patchId, bool useSysExQueue = false)
    {
        _patchesBank[patchId] = patchBank;

        if (patchBank != 0)
        {
            // non-built-in bank
            int customTimbreId = SearchCustomTimbre(patchBank, patchId);
            if (customTimbreId >= 0)
            {
                // available: use this timbre
                WritePatchTimbre(patchId, 2, (byte)customTimbreId, useSysExQueue); // group MEMORY
                return;
            }
        }

        // for the built-in bank (or timbres that are not available) the default MT-32 timbres
        byte timbreId = (byte)(patchId & 0x3F);
        if ((patchId & 0x40) == 0)
        {
            WritePatchTimbre(patchId, 0, timbreId, useSysExQueue); // group A
        }
        else
        {
            WritePatchTimbre(patchId, 1, timbreId, useSysExQueue); // group B
        }
    }

    /// <summary>
    /// processXMIDITimbreChunk: installs the custom timbres a track lists (UINT16LE count, then
    /// patch and bank bytes), skipping the built-in banks.
    /// </summary>
    public void ProcessXmidiTimbreChunk(ReadOnlySpan<byte> timbreList, uint timbreListSize)
    {
        if (timbreListSize < 2)
        {
            Warning("MILES-MIDI: XMIDI-TIMB chunk - not enough bytes in chunk");
            return;
        }

        int timbreCount = BinaryPrimitives.ReadUInt16LittleEndian(timbreList);
        uint expectedSize = (uint)timbreCount * 2;
        if (expectedSize > timbreListSize)
        {
            Warning("MILES-MIDI: XMIDI-TIMB chunk - size mismatch");
            return;
        }

        int seeker = 2;
        while (timbreCount != 0 && seeker + 2 <= timbreList.Length)
        {
            byte patchId = timbreList[seeker++];
            byte patchBank = timbreList[seeker++];

            switch (patchBank)
            {
                case MilesMt32TimbreBankStandardRoland:
                case MilesMt32TimbreBankMelodicModule:
                    // ignore those 2 banks
                    break;

                default:
                    // install it unless it is loaded already
                    if (SearchCustomTimbre(patchBank, patchId) < 0)
                    {
                        InstallCustomTimbre(patchBank, patchId);
                    }

                    break;
            }

            timbreCount--;
        }
    }

    /// <summary>
    /// installCustomTimbre: uploads a timbre of the instrument file into a free (or the least used
    /// unprotected) timbre slot. MADE gives no instrument file, so searchCustomInstrument finds
    /// nothing and this always fails; the upload is not ported.
    /// </summary>
    private static int InstallCustomTimbre(byte patchBank, byte patchId)
    {
        _ = patchId;
        switch (patchBank)
        {
            case MilesMt32TimbreBankStandardRoland: // standard Roland MT-32 bank
            case MilesMt32TimbreBankMelodicModule: // reserved for melodic mode
                return -1;
        }

        // searchCustomInstrument: the instrument table is empty
        Warning("MILES-MIDI: instrument not found during installCustomTimbre()");
        return -1;
    }

    /// <summary>writePatchTimbre: sets a patch's timbre group (A, B, memory, rhythm) and number in patch memory (05 00 00, 8 bytes each).</summary>
    private void WritePatchTimbre(byte patchId, byte timbreGroup, byte timbreId, bool useSysExQueue)
    {
        uint targetAddress = (0x05 << 14) | (0x00 << 7) | 0x00;

        // patch memory starts at 0x050000, each entry 8 bytes
        targetAddress += (uint)(patchId << 3);

        // group 0 - A, 1 - B, 2 - memory, 3 - rhythm; timbre number 0-63
        SysExMt32([timbreGroup, timbreId], targetAddress, useSysExQueue);
    }

    /// <summary>writePatchByte: one byte of a patch in patch memory.</summary>
    private void WritePatchByte(byte patchId, byte index, byte patchValue)
    {
        uint targetAddress = (0x05 << 14) | (0x00 << 7) | 0x00;

        targetAddress += (uint)((patchId << 3) + index);

        SysExMt32([patchValue], targetAddress);
    }

    /// <summary>writeToSystemArea: one byte of the system area (10 00 00).</summary>
    private void WriteToSystemArea(byte index, byte value)
    {
        uint targetAddress = (0x10 << 14) | (0x00 << 7) | 0x00;

        targetAddress += index;

        SysExMt32([value], targetAddress);
    }

    /// <summary>deinitSource: unlocks and unprotects the channels of the source, then the base deinitialization.</summary>
    public override void DeinitSource(byte source)
    {
        for (int i = 0; i < MidiChannelCount; ++i)
        {
            if (!IsOutputChannelUsed(i))
            {
                continue;
            }

            var channel = _midiChannels[i];
            if (channel.CurrentData.Source == source && channel.Locked)
            {
                UnlockChannel((byte)i);
            }

            if (channel.LockProtected && channel.ProtectedSource == source)
            {
                channel.LockProtected = false;
                channel.ProtectedSource = -1;
            }

            if (channel.UnlockData.Source == source)
            {
                channel.UnlockData.Source = -1;
            }
        }

        base.DeinitSource(source);
    }

    /// <summary>
    /// applySourceVolume: resends the volume of the channels the source uses, or used before they
    /// were locked by another source.
    /// </summary>
    protected override void ApplySourceVolume(byte source)
    {
        for (int i = 0; i < MidiChannelCount; ++i)
        {
            if (!IsOutputChannelUsed(i))
            {
                continue;
            }

            var channel = _midiChannels[i];
            MilesMidiChannelControlData? channelData = null;
            bool channelLockedByOtherSource = false;

            // apply the new source volume to this channel if the source is active on it, or was
            // before the channel was locked
            if (source == 0xFF || channel.CurrentData.Source == source)
            {
                channelData = channel.CurrentData;
            }
            else if (channel.Locked && channel.UnlockData.Source == source)
            {
                channelData = channel.UnlockData;
                channelLockedByOtherSource = true;
            }

            if (channelData is not null && channelData.Volume != 0xFF)
            {
                ControlChange((byte)i, MidiControllerVolume, channelData.Volume, channelData.Source, channelData, channelLockedByOtherSource);
            }
        }
    }

    /// <summary>
    /// MilesMidiChannelControlData: the controller values of a channel plus its patch bank. (Its
    /// custom timbre fields, usingCustomTimbre and currentCustomTimbreId, would never be set.)
    /// </summary>
    private sealed class MilesMidiChannelControlData : MidiChannelControlData
    {
        public byte CurrentPatchBank;

        /// <summary>The struct assignment of the original.</summary>
        public void CopyFrom(MilesMidiChannelControlData other)
        {
            base.CopyFrom(other);
            CurrentPatchBank = other.CurrentPatchBank;
        }
    }

    /// <summary>MidiChannelEntry: an output channel's lock state and controller values.</summary>
    private sealed class MidiChannelEntry
    {
        // a locked channel only takes messages from the source that locked it
        public bool Locked;

        // the data channel of the lock source mapped to this channel; -1 if not locked
        public int LockDataChannel = -1;

        // protected from locking: it can still be locked, but unprotected channels go first
        public bool LockProtected;

        // the source that protected the channel; -1 if not protected
        public int ProtectedSource = -1;

        // the notes playing on the channel
        public int ActiveNotes;

        // the controller values the channel uses
        public MilesMidiChannelControlData CurrentData = new();

        // the values set by the sources that are not using the channel because it is locked,
        // set on the channel when it is unlocked
        public MilesMidiChannelControlData UnlockData = new();
    }

    /// <summary>MilesMT32SysExQueueEntry: one of the queues the XMIDI SysEx controllers fill.</summary>
    private sealed class MilesMt32SysExQueueEntry
    {
        public uint TargetAddress;
        public byte DataPos;
        public readonly byte[] Data = new byte[MilesControllerSysExQueueSize];
    }
}
