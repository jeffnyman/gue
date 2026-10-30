namespace Gue.Audio.Midi;

/// <summary>
/// The MIDI driver for MT-32 and General MIDI devices: a port of MidiDriver_MT32GM in ScummVM's
/// audio/mt32gm.cpp, as it runs with MT-32 data on a native MT-32 (ScummVM's MT-32 emulator).
/// It keeps the controller values of each output channel, scales channel volume by the source and
/// user volumes, tracks the active notes so a source's notes can be stopped, initializes the
/// device and sends SysEx messages, queued or not, with the delays an MT-32 needs.
/// </summary>
/// <remarks>
/// <para>
/// The device is an <see cref="MidiDriverEmulated"/> around the synth, as ScummVM's
/// MidiDriver_MT32 is a MidiDriver_Emulated. Left out are the paths for other devices and data:
/// General MIDI data (GM to MT-32 instrument mapping, Roland GS bank and drumkit correction), GM
/// devices (initGM, the MT-32 to GM mapping, GS percussion volume scaling, panning reversal,
/// which only happens between MT-32 data and GM devices or with PROP_MIDI_DATA_REVERSE_PANNING,
/// which MADE does not set) and initMT32's set-up for GM data. Also left out are what MADE's
/// Miles driver never calls: send(int8, uint32) and its channel mapping (mapSourceChannel,
/// allocateSourceChannels; the Miles driver maps channels itself), clearSysExQueue, sysExMT32
/// with the address in the message, allocateChannel and getPercussionChannel.
/// </para>
/// <para>
/// SysEx delays: sysEx waits (g_system->delayMillis) the milliseconds sysExNoDelay returns, and
/// sendMT32Reset 100 ms more. With ScummVM's MT-32 emulator these waits change nothing that is
/// heard: Munt plays MIDI immediately and MidiDriver_MT32::sysEx writes Roland data sets straight
/// to its memory, so the synth is in its new state before the wait starts. The waits in open() run
/// on the engine thread before any music is loaded, and the ones during playback run inside the
/// timer callback, which the mixer calls from readBuffer, so they hold up the audio thread but not
/// the sample clock that the music follows. So <see cref="SysEx"/> does not wait. What does follow
/// the sample clock is kept: the delay sysExNoDelay returns paces the SysEx queue in
/// <see cref="OnTimer"/> and the parser's own SysEx events.
/// </para>
/// </remarks>
internal abstract class MidiDriverMt32Gm : MidiDriverMultisource
{
    /// <summary>The power-on default instruments of the MT-32 family (parts 1-8, MIDI channels 2-9).</summary>
    public static readonly byte[] Mt32DefaultInstruments = [0x44, 0x30, 0x5F, 0x4E, 0x29, 0x03, 0x6E, 0x7A];

    /// <summary>
    /// The power-on default panning of channels 2-9 of the MT-32 family, as MIDI panning values.
    /// MT-32 panning is reversed compared to the MIDI specification; this is not reflected here.
    /// </summary>
    public static readonly byte[] Mt32DefaultPanning = [0x40, 0x49, 0x40, 0x49, 0x25, 0x5B, 0x00, 0x7F];

    public const byte Mt32DefaultChannelVolume = 102;

    public const int Mt32DisplayNumChars = 20;
    public const uint Mt32DisplayMemoryAddress = 0x20 << 14;

    protected const int MaximumMt32ActiveNotes = 48;

    // the MT-32 system reset (MidiDriver::sendMT32Reset)
    private static readonly byte[] Mt32ResetSysEx = [0x41, 0x10, 0x16, 0x12, 0x7F, 0x00, 0x00, 0x01, 0x00];

    /// <summary>The wrapped MIDI device.</summary>
    protected readonly MidiDriverEmulated _driver;

    /// <summary>
    /// True if the output is an MT-32 (hardware or fully emulated). Always so here; the
    /// paths that test it are kept where they matter for the MT-32.
    /// </summary>
    protected readonly bool _nativeMt32 = true;

    /// <summary>The MIDI channels the device uses: 2-10 for MT-32 data on an MT-32.</summary>
    protected readonly ushort _outputChannelMask = 1022;

    /// <summary>The controller values of each output channel.</summary>
    protected readonly MidiChannelControlData[] _controlData = new MidiChannelControlData[MidiChannelCount];

    /// <summary>The mapping of MIDI data channels to output channels for each source.</summary>
    protected readonly int[,] _channelMap = new int[MaximumSources, MidiChannelCount];

    /// <summary>The maximum active notes for the device.</summary>
    protected readonly int _maximumActiveNotes = MaximumMt32ActiveNotes;

    /// <summary>The active note registration.</summary>
    protected readonly ActiveNote[] _activeNotes;

    // the SysEx messages waiting to be sent to the device
    private readonly LinkedList<SysExData> _sysExQueue = new();

    // the microseconds that have to pass before the next SysEx message can be sent
    private uint _sysExDelay;

    private bool _isOpen;

    /// <param name="driver">The device, as MidiDriver_MT32GM::open(MidiDriver *driver, bool nativeMT32) gets it.</param>
    protected MidiDriverMt32Gm(MidiDriverEmulated driver)
    {
        _driver = driver;

        for (int i = 0; i < MaximumSources; ++i)
        {
            // default MIDI channel mapping: data channel == output channel
            for (int j = 0; j < MidiChannelCount; ++j)
            {
                _channelMap[i, j] = j;
            }
        }

        _activeNotes = new ActiveNote[_maximumActiveNotes];
        for (int i = 0; i < _activeNotes.Length; ++i)
        {
            _activeNotes[i].Clear();
        }
    }

    /// <summary>getBaseTempo: the device's timer period, 4000 µs.</summary>
    public override uint BaseTempo => MidiDriverEmulated.BaseTempo;

    public bool IsOpen => _isOpen;

    /// <summary>
    /// open(MidiDriver *driver, bool nativeMT32): hooks up the device's timer, sets up the channel
    /// data, initializes the MT-32 and applies the user volume (syncSoundSettings).
    /// </summary>
    /// <param name="musicVolume">The user music volume syncSoundSettings reads from ScummVM's settings.</param>
    public void Open(int musicVolume)
    {
        // (PROP_CHANNEL_MASK only affects MidiDriver_MT32::allocateChannel, which is not used)
        _timerRate = MidiDriverEmulated.BaseTempo;
        _driver.TimerCallback = OnTimer;

        InitControlData();
        InitMidiDevice();
        SyncSoundSettings(musicVolume);

        _isOpen = true;
    }

    /// <summary>initControlData: the MT-32 defaults of the channel controllers.</summary>
    protected abstract void InitControlData();

    /// <summary>initMidiDevice: initMT32, as the output is an MT-32.</summary>
    protected virtual void InitMidiDevice() => InitMt32();

    /// <summary>initMT32(false): resets the MT-32 (no set-up for GM data, as the data is MT-32).</summary>
    protected void InitMt32() => SendMt32Reset();

    /// <summary>MidiDriver::sendMT32Reset: the system reset SysEx, then (in ScummVM) a 100 ms wait.</summary>
    private void SendMt32Reset() => SysEx(Mt32ResetSysEx);

    /// <summary>
    /// isReady: true when the SysEx queue is empty, or, for a source, holds nothing of that source.
    /// </summary>
    public override bool IsReady(int source = -1)
    {
        // for an unspecified source, whether the queue is empty
        if (source < 0)
        {
            return _sysExQueue.Count == 0;
        }

        // for a specific source, whether a SysEx of that source is queued
        foreach (var sysEx in _sysExQueue)
        {
            if (sysEx.Source == source)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// processEvent: hands an event, already mapped to its output channel, to the function for
    /// its type. When the channel is locked by another source, the control data is updated but
    /// nothing is sent to the device.
    /// </summary>
    protected virtual void ProcessEvent(int source, uint b, byte outputChannel, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        byte command = (byte)(b & 0xf0);
        byte op1 = (byte)((b >> 8) & 0xff);
        byte op2 = (byte)((b >> 16) & 0xff);

        if (command != MidiCommandSystem && controlData.Source != source)
        {
            // a new source has sent an event on this channel
            controlData.SourceVolumeApplied = false;
            controlData.Source = source;

            if (source >= 0)
            {
                // a real MIDI source: apply the controller defaults
                ApplyControllerDefaults((byte)source, controlData, outputChannel, channelLockedByOtherSource);
            }
        }

        switch (command)
        {
            case MidiCommandNoteOff:
            case MidiCommandNoteOn:
                if (!channelLockedByOtherSource)
                {
                    NoteOnOff(outputChannel, command, op1, op2, source, controlData);
                }

                break;
            case MidiCommandPitchBend:
                PitchBend(outputChannel, op1, op2, source, controlData, channelLockedByOtherSource);
                break;
            case MidiCommandPolyphonicAftertouch: // not supported by MT-32 or GM
                PolyAftertouch(outputChannel, op1, op2, source, controlData, channelLockedByOtherSource);
                break;
            case MidiCommandChannelAftertouch: // not supported by MT-32
                ChannelAftertouch(outputChannel, op1, source, controlData, channelLockedByOtherSource);
                break;
            case MidiCommandControlChange:
                ControlChange(outputChannel, op1, op2, source, controlData, channelLockedByOtherSource);
                break;
            case MidiCommandProgramChange:
                ProgramChange(outputChannel, op1, source, controlData, channelLockedByOtherSource);
                break;
            case MidiCommandSystem:
                // the only system event supported is SysEx, which goes through the SysEx functions
                Warning($"MidiDriver_MT32GM: send received system event (not processed): {b:x}");
                break;
            default:
                Warning($"MidiDriver_MT32GM: Received unknown event {command:x2}");
                break;
        }
    }

    /// <summary>
    /// applyControllerDefaults: sets the configured controller defaults (all but sustain, which
    /// deinitSource sets) on an output channel a source starts using. MADE configures none.
    /// </summary>
    protected virtual void ApplyControllerDefaults(byte source, MidiChannelControlData controlData, byte outputChannel, bool channelLockedByOtherSource)
    {
        var defaults = _controllerDefaults;
        if (outputChannel != MidiRhythmChannel)
        {
            // default bank and program only on melodic channels
            if (defaults.InstrumentBank >= 0 && controlData.InstrumentBank != defaults.InstrumentBank)
            {
                ControlChange(outputChannel, MidiControllerBankSelectMsb, (byte)defaults.InstrumentBank, source, controlData);
                ControlChange(outputChannel, MidiControllerBankSelectLsb, 0, source, controlData);
            }

            if (defaults.Program[outputChannel] >= 0 && controlData.Program != defaults.Program[outputChannel])
            {
                ProgramChange(outputChannel, (byte)defaults.Program[outputChannel], source, controlData);
            }
        }
        else
        {
            // default drumkit only on the rhythm channel
            if (defaults.Drumkit >= 0 && controlData.Program != defaults.Drumkit)
            {
                ProgramChange(outputChannel, (byte)defaults.Drumkit, source, controlData);
            }
        }

        if (defaults.ChannelPressure >= 0 && controlData.ChannelPressure != defaults.ChannelPressure)
        {
            ChannelAftertouch(outputChannel, (byte)defaults.ChannelPressure, source, controlData);
        }

        if (defaults.PitchBend >= 0 && controlData.PitchWheel != defaults.PitchBend)
        {
            PitchBend(outputChannel, (byte)(defaults.PitchBend & 0x7F), (byte)(defaults.PitchBend >> 7), source, controlData);
        }

        if (defaults.Modulation >= 0 && controlData.Modulation != defaults.Modulation)
        {
            ControlChange(outputChannel, MidiControllerModulation, (byte)defaults.Modulation, source, controlData);
        }

        if (defaults.Volume >= 0 && controlData.Volume != defaults.Volume)
        {
            ControlChange(outputChannel, MidiControllerVolume, (byte)defaults.Volume, source, controlData);
        }

        if (defaults.Panning >= 0 && controlData.PanPosition != defaults.Panning)
        {
            ControlChange(outputChannel, MidiControllerPanning, (byte)defaults.Panning, source, controlData);
        }

        if (defaults.Expression >= 0 && controlData.Expression != defaults.Expression)
        {
            ControlChange(outputChannel, MidiControllerExpression, (byte)defaults.Expression, source, controlData);
        }

        // setting the pitch bend sensitivity changes the RPN, so remember the current one
        ushort rpn = controlData.Rpn;
        bool setRpn = false;
        if (defaults.PitchBendSensitivity >= 0 && controlData.PitchBendSensitivity != defaults.PitchBendSensitivity)
        {
            ControlChange(outputChannel, MidiControllerRpnMsb, MidiRpnPitchBendSensitivity >> 8, source, controlData);
            ControlChange(outputChannel, MidiControllerRpnLsb, MidiRpnPitchBendSensitivity & 0xFF, source, controlData);
            ControlChange(outputChannel, MidiControllerDataEntryMsb, (byte)defaults.PitchBendSensitivity, source, controlData);
            ControlChange(outputChannel, MidiControllerDataEntryLsb, 0, source, controlData);
            if (rpn != controlData.Rpn)
            {
                // the active RPN was changed: set it back
                setRpn = true;
            }
        }

        if (defaults.Rpn >= 0 && rpn != defaults.Rpn)
        {
            // set the RPN to the default
            rpn = (ushort)defaults.Rpn;
            setRpn = true;
        }

        if (setRpn)
        {
            ControlChange(outputChannel, MidiControllerRpnMsb, (byte)(rpn >> 8), source, controlData);
            ControlChange(outputChannel, MidiControllerRpnLsb, (byte)(rpn & 0xFF), source, controlData);
        }
    }

    /// <summary>
    /// noteOnOff: applies the source volume if it has not been yet, registers or unregisters the
    /// note and sends the event.
    /// </summary>
    protected virtual void NoteOnOff(byte outputChannel, byte command, byte note, byte velocity, int source, MidiChannelControlData controlData)
    {
        if (!IsOutputChannelUsed(outputChannel))
        {
            return;
        }

        // Note On with velocity 0 is a Note Off
        bool addNote = command == MidiCommandNoteOn && velocity != 0;
        if (addNote)
        {
            if (source >= 0 && !controlData.SourceVolumeApplied)
            {
                // the source volume hasn't been applied yet: do so now
                ControlChange(outputChannel, MidiControllerVolume, controlData.Volume, source, controlData);
            }

            AddActiveNote(outputChannel, note, source);
        }
        else
        {
            RemoveActiveNote(outputChannel, note, source);
        }

        _driver.Send((byte)(command | outputChannel), note, velocity);
    }

    /// <summary>polyAftertouch: passed on (as channel aftertouch, as ScummVM sends it).</summary>
    protected virtual void PolyAftertouch(byte outputChannel, byte note, byte pressure, int source, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        if (!channelLockedByOtherSource)
        {
            _driver.Send((byte)(MidiCommandChannelAftertouch | outputChannel), note, pressure);
        }
    }

    /// <summary>
    /// controlChange: keeps the controller value in the control data, scales volume by the source
    /// and user volumes, keeps the active notes up to date for sustain and "all notes off", and
    /// sends the controller.
    /// </summary>
    protected virtual void ControlChange(byte outputChannel, byte controllerNumber, byte controllerValue, int source, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        // standard MIDI controllers
        switch (controllerNumber)
        {
            case MidiControllerBankSelectMsb:
                // keep track of the current bank of each channel
                controlData.InstrumentBank = controllerValue;
                break;
            case MidiControllerModulation:
                controlData.Modulation = controllerValue;
                break;
            case MidiControllerDataEntryMsb:
                if (controlData.Rpn == MidiRpnPitchBendSensitivity)
                {
                    controlData.PitchBendSensitivity = controllerValue;
                }

                break;
            case MidiControllerVolume:
                controlData.Volume = controllerValue;
                controlData.SourceVolumeApplied = true;
                if (source >= 0)
                {
                    // scale to the source volume (byte arithmetic, as in ScummVM)
                    controllerValue = (byte)(controllerValue * _sources[source].Volume / _sources[source].NeutralVolume);
                }

                if (UserVolumeScaling)
                {
                    // scale to the user volume; an undefined source is treated as music (nothing is muted)
                    int userVolume = source >= 0 && _sources[source].Type == SourceType.Sfx ? _userSfxVolume : _userMusicVolume;
                    controllerValue = (byte)((controllerValue * userVolume) >> 8);
                }

                // source volume scaling might exceed the maximum
                controllerValue = Math.Min(controllerValue, (byte)0x7F);
                if (controlData.ScaledVolume == controllerValue)
                {
                    // the volume is already at this value: no need to send it
                    return;
                }

                controlData.ScaledVolume = controllerValue;
                break;
            case MidiControllerPanning:
                // (not reversed: the data and the device are both MT-32)
                break;
            case MidiControllerExpression:
                controlData.Expression = controllerValue;
                break;
            case MidiControllerSustain:
                controlData.Sustain = controllerValue >= 0x40;
                if (!channelLockedByOtherSource && !controlData.Sustain)
                {
                    RemoveActiveNotes(outputChannel, true);
                }

                break;
            case MidiControllerRpnLsb:
                controlData.Rpn &= 0xFF00;
                controlData.Rpn |= controllerValue;
                break;
            case MidiControllerRpnMsb:
                controlData.Rpn &= 0x00FF;
                controlData.Rpn |= (ushort)(controllerValue << 8);
                break;
            case MidiControllerResetAllControllers:
                controlData.ChannelPressure = 0;
                controlData.PitchWheel = MidiPitchBendDefault;
                controlData.Modulation = 0;
                controlData.Expression = MidiExpressionDefault;
                controlData.Sustain = false;
                if (!channelLockedByOtherSource)
                {
                    RemoveActiveNotes(outputChannel, true);
                }

                controlData.Rpn = MidiRpnNull;
                break;
            case MidiControllerOmniOn:
            case MidiControllerOmniOff:
            case MidiControllerMonoOn:
            case MidiControllerPolyOn:
                // these act as an All Notes Off on the MT-32, but also turn sustain off
                controlData.Sustain = false;
                if (!channelLockedByOtherSource)
                {
                    RemoveActiveNotes(outputChannel, true);
                }

                // and then as All Notes Off (ScummVM falls through)
                if (!channelLockedByOtherSource)
                {
                    RemoveActiveNotes(outputChannel, false);
                }

                break;
            case MidiControllerAllNotesOff:
                if (!channelLockedByOtherSource)
                {
                    RemoveActiveNotes(outputChannel, false);
                }

                break;
        }

        if (!channelLockedByOtherSource)
        {
            _driver.Send((byte)(MidiCommandControlChange | outputChannel), controllerNumber, controllerValue);
        }
    }

    /// <summary>addActiveNote: registers a note in the first free slot.</summary>
    protected virtual bool AddActiveNote(byte outputChannel, byte note, int source)
    {
        for (int i = 0; i < _maximumActiveNotes; ++i)
        {
            ref var activeNote = ref _activeNotes[i];
            if (activeNote.Channel == 0xFF)
            {
                // add the new note
                activeNote.Source = source;
                activeNote.Channel = outputChannel;
                activeNote.Note = note;
                activeNote.Sustain = false;
                return true;
            }
        }

        Warning($"MidiDriver_MT32GM: Could not add active note {note:x} on channel {outputChannel}");
        return false;
    }

    /// <summary>
    /// removeActiveNote: unregisters a note, or marks it sustained when the channel's sustain is
    /// on (it is then removed when sustain goes off).
    /// </summary>
    protected virtual bool RemoveActiveNote(byte outputChannel, byte note, int source)
    {
        for (int i = 0; i < _maximumActiveNotes; ++i)
        {
            ref var activeNote = ref _activeNotes[i];
            if (activeNote.Channel == outputChannel && activeNote.Source == source && activeNote.Note == note)
            {
                if (_controlData[outputChannel].Sustain)
                {
                    // sustain is on: the note turns off when sustain is turned off
                    activeNote.Sustain = true;
                    return false;
                }

                // turn off the note
                activeNote.Clear();
                return true;
            }
        }

        return false;
    }

    /// <summary>removeActiveNotes: unregisters the sustained, or the not sustained, notes of a channel.</summary>
    protected virtual void RemoveActiveNotes(byte outputChannel, bool sustainedNotes)
    {
        for (int i = 0; i < _maximumActiveNotes; ++i)
        {
            if (_activeNotes[i].Channel == outputChannel && _activeNotes[i].Sustain == sustainedNotes)
            {
                _activeNotes[i].Clear();
            }
        }
    }

    /// <summary>
    /// programChange: remembers the program and sends it, except on the rhythm channel, where
    /// patch changes do nothing on an MT-32. (No instrument remapping: MADE sets none.)
    /// </summary>
    protected virtual void ProgramChange(byte outputChannel, byte patchId, int source, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        // remember the patch for the channel
        controlData.Program = patchId;

        if (channelLockedByOtherSource)
        {
            return;
        }

        if (outputChannel == MidiRhythmChannel)
        {
            // patch changes on the rhythm channel do nothing on an MT-32
            return;
        }

        _driver.Send((uint)(MidiCommandProgramChange | outputChannel | (patchId << 8)));
    }

    /// <summary>channelAftertouch: remembers the pressure and sends it.</summary>
    protected virtual void ChannelAftertouch(byte outputChannel, byte pressure, int source, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        controlData.ChannelPressure = pressure;

        if (!channelLockedByOtherSource)
        {
            _driver.Send((byte)(MidiCommandChannelAftertouch | outputChannel), pressure, 0);
        }
    }

    /// <summary>pitchBend: remembers the pitch wheel and sends it.</summary>
    protected virtual void PitchBend(byte outputChannel, byte pitchBendLsb, byte pitchBendMsb, int source, MidiChannelControlData controlData, bool channelLockedByOtherSource = false)
    {
        controlData.PitchWheel = (ushort)((pitchBendMsb << 7) | pitchBendLsb);

        if (!channelLockedByOtherSource)
        {
            _driver.Send((byte)(MidiCommandPitchBend | outputChannel), pitchBendLsb, pitchBendMsb);
        }
    }

    /// <summary>
    /// sysEx: sends a SysEx message (without F0 and F7). ScummVM then waits the delay
    /// sysExNoDelay returns; that wait is left out, as it changes nothing with the emulator (see
    /// the class remarks).
    /// </summary>
    public void SysEx(ReadOnlySpan<byte> message) => SysExNoDelay(message);

    /// <summary>
    /// sysExNoDelay: sends a SysEx message and returns the milliseconds to wait before the next:
    /// the time to transmit it at MIDI speed plus 40 ms for the MT-32 rev00.
    /// </summary>
    public override ushort SysExNoDelay(ReadOnlySpan<byte> message)
    {
        // (MT-32 SysExes are skipped for GM devices; the output is an MT-32)
        _driver.SysEx(message);

        // the time it takes to send the SysEx data
        int delay = (message.Length + 2) * 1000 / 3125;

        // plus an extra delay for the MT-32 rev00
        if (_nativeMt32)
        {
            delay += 40;
        }

        return (ushort)delay;
    }

    /// <summary>
    /// sysExQueue: queues a SysEx message, sent from the timer once the device is ready for it.
    /// Use <see cref="IsReady"/> to see whether it has been sent.
    /// </summary>
    public void SysExQueue(ReadOnlySpan<byte> message, int source = -1) =>
        _sysExQueue.AddLast(new SysExData(message.ToArray(), source));

    /// <summary>
    /// sysExMT32: writes data to MT-32 memory with a Roland DT1 SysEx, adding the header,
    /// address and checksum.
    /// </summary>
    /// <param name="message">The data to write.</param>
    /// <param name="targetAddress">The start address in 8-bit-per-byte format (7-bit addresses must be converted, e.g. 10 00 00 is 04 00 00).</param>
    /// <param name="queue">Send it through the SysEx queue.</param>
    /// <param name="delay">Wait for the MT-32 to process the message (no effect when queued).</param>
    /// <param name="source">The source, for the queue.</param>
    /// <returns>The milliseconds before the next SysEx can be sent, when neither queued nor delayed; otherwise 0.</returns>
    public ushort SysExMt32(ReadOnlySpan<byte> message, uint targetAddress, bool queue = false, bool delay = true, int source = -1)
    {
        // (MT-32 SysExes have no effect on GM devices; the output is an MT-32)
        Span<byte> sysExMessage = stackalloc byte[270];
        sysExMessage.Clear();

        sysExMessage[0] = 0x41; // Roland
        sysExMessage[1] = 0x10;
        sysExMessage[2] = 0x16; // model MT-32
        sysExMessage[3] = 0x12; // command DT1

        ushort sysExChecksum = 0;

        sysExMessage[4] = (byte)((targetAddress >> 14) & 0x7F);
        sysExMessage[5] = (byte)((targetAddress >> 7) & 0x7F);
        sysExMessage[6] = (byte)(targetAddress & 0x7F);

        for (int targetAddressByte = 4; targetAddressByte < 7; targetAddressByte++)
        {
            sysExChecksum -= sysExMessage[targetAddressByte];
        }

        int sysExPos = 7;
        foreach (byte sysExByte in message)
        {
            sysExMessage[sysExPos++] = sysExByte;
            sysExChecksum -= sysExByte;
        }

        // the checksum
        sysExMessage[sysExPos++] = (byte)(sysExChecksum & 0x7F);

        if (queue)
        {
            SysExQueue(sysExMessage[..sysExPos], source);
        }
        else if (!delay)
        {
            return SysExNoDelay(sysExMessage[..sysExPos]);
        }
        else
        {
            SysEx(sysExMessage[..sysExPos]);
        }

        return 0;
    }

    /// <summary>
    /// metaEvent: End of Track deinitializes the source. (ScummVM passes the event on to the
    /// device, where MidiDriver_MT32 ignores it.)
    /// </summary>
    public override void MetaEvent(int source, byte type, ReadOnlySpan<byte> data)
    {
        if (type == MidiMetaEndOfTrack && source >= 0)
        {
            DeinitSource((byte)source);
        }
    }

    /// <summary>stopAllNotes(bool): "all notes off" (and "sustain off", if asked) on every used channel; clears the registration.</summary>
    public override void StopAllNotes(bool stopSustainedNotes = false)
    {
        for (int i = 0; i < MidiChannelCount; ++i)
        {
            if (!IsOutputChannelUsed(i))
            {
                continue;
            }

            if (stopSustainedNotes)
            {
                _driver.Send((byte)(MidiCommandControlChange | i), MidiControllerSustain, 0);
                _controlData[i].Sustain = false;
            }

            _driver.Send((byte)(MidiCommandControlChange | i), MidiControllerAllNotesOff, 0);
        }

        for (int i = 0; i < _maximumActiveNotes; ++i)
        {
            _activeNotes[i].Clear();
        }
    }

    /// <summary>isOutputChannelUsed: whether the device uses the channel.</summary>
    protected bool IsOutputChannelUsed(int outputChannel) =>
        outputChannel is >= 0 and < MidiChannelCount && (_outputChannelMask & (1 << outputChannel)) != 0;

    /// <summary>
    /// deinitSource: drops the source's queued SysExes, stops its notes, sets the sustain default
    /// (if configured) on its channels and frees them.
    /// </summary>
    public override void DeinitSource(byte source)
    {
        // remove any pending SysExes of this source from the queue
        var node = _sysExQueue.First;
        while (node is not null)
        {
            var next = node.Next;
            if (node.Value.Source == source)
            {
                _sysExQueue.Remove(node);
            }

            node = next;
        }

        base.DeinitSource(source);

        // free the channels used by this source
        for (int i = 0; i < MidiChannelCount; ++i)
        {
            if (!IsOutputChannelUsed(i))
            {
                continue;
            }

            if (_controlData[i].Source == source)
            {
                // set the sustain default if there is one (typically sustain off)
                if (_controllerDefaults.Sustain >= 0 && _controlData[i].Sustain != (_controllerDefaults.Sustain >= 0x40))
                {
                    ControlChange((byte)i, MidiControllerSustain, (byte)_controllerDefaults.Sustain, _controlData[i].Source, _controlData[i]);
                }

                _controlData[i].Source = -1;
            }
        }

        // (_availableChannels is only used by allocateSourceChannels)
        // reset the data to output channel mapping
        for (int i = 0; i < MidiChannelCount; ++i)
        {
            _channelMap[source, i] = i;
        }
    }

    /// <summary>applySourceVolume: resends the volume of the channels of a source (0xFF: all), which scales it anew.</summary>
    protected override void ApplySourceVolume(byte source)
    {
        for (int i = 0; i < MidiChannelCount; ++i)
        {
            if (!IsOutputChannelUsed(i))
            {
                continue;
            }

            if (source == 0xFF || _controlData[i].Source == source)
            {
                ControlChange((byte)i, MidiControllerVolume, _controlData[i].Volume, _controlData[i].Source, _controlData[i]);
            }
        }
    }

    /// <summary>
    /// stopAllNotes(uint8 source, uint8 channel): turns off the active notes of a source and/or
    /// channel (0xFF: all), by "sustain off" for the sustained ones and a Note Off for the others.
    /// </summary>
    public override void StopAllNotes(byte source, byte channel)
    {
        for (int i = 0; i < _maximumActiveNotes; ++i)
        {
            var activeNote = _activeNotes[i];
            if ((source == 0xFF || activeNote.Source == source) && (channel == 0xFF || activeNote.Channel == channel))
            {
                // ScummVM passes *_controlData[i], indexed by the note slot rather than the channel;
                // neither call below reads it for these events, so the channel's data is passed
                var controlData = _controlData[activeNote.Channel & 0x0F];
                if (activeNote.Sustain)
                {
                    // turn off sustain
                    ControlChange(activeNote.Channel, MidiControllerSustain, 0x00, activeNote.Source, controlData);
                }
                else
                {
                    // send Note Off
                    NoteOnOff(activeNote.Channel, MidiCommandNoteOff, activeNote.Note, 0x00, activeNote.Source, controlData);
                }
            }
        }
    }

    /// <summary>
    /// onTimer: the timer callback (MidiDriver_Multisource::onTimer), then the next queued SysEx
    /// once the delay of the previous one has passed.
    /// </summary>
    protected override void OnTimer()
    {
        base.OnTimer();

        _sysExDelay -= _sysExDelay > _timerRate ? _timerRate : _sysExDelay;

        if (_sysExQueue.Count != 0 && _sysExDelay == 0)
        {
            // ready to send the next SysEx message to the device
            var sysEx = _sysExQueue.First!.Value;
            _sysExDelay = SysExNoDelay(sysEx.Data) * 1000u;
            _sysExQueue.RemoveFirst();
        }
    }

    /// <summary>
    /// MidiChannelControlData: the controller values of a MIDI channel, also kept while a channel
    /// is locked so they can be restored when it is unlocked.
    /// </summary>
    protected class MidiChannelControlData
    {
        // the source that last sent an event to this channel
        public int Source = -1;

        // true if the source volume has been applied to this channel
        public bool SourceVolumeApplied;

        public ushort PitchWheel = MidiPitchBendDefault;
        public byte Program;

        // the Roland GS instrument bank
        public byte InstrumentBank;
        public byte ChannelPressure;

        public byte Modulation;

        // the volume in the MIDI data
        public byte Volume;

        // the volume set on the device, scaled by the source and user volumes
        public byte ScaledVolume;
        public byte PanPosition = MidiPanningDefault;
        public byte Expression = MidiExpressionDefault;
        public bool Sustain;

        // the selected Registered Parameter Number
        public ushort Rpn = MidiRpnNull;
        public byte PitchBendSensitivity;

        /// <summary>The struct assignment of the original: copies every value.</summary>
        protected void CopyFrom(MidiChannelControlData other)
        {
            Source = other.Source;
            SourceVolumeApplied = other.SourceVolumeApplied;
            PitchWheel = other.PitchWheel;
            Program = other.Program;
            InstrumentBank = other.InstrumentBank;
            ChannelPressure = other.ChannelPressure;
            Modulation = other.Modulation;
            Volume = other.Volume;
            ScaledVolume = other.ScaledVolume;
            PanPosition = other.PanPosition;
            Expression = other.Expression;
            Sustain = other.Sustain;
            Rpn = other.Rpn;
            PitchBendSensitivity = other.PitchBendSensitivity;
        }
    }

    /// <summary>ActiveNote: a note playing on the device.</summary>
    protected struct ActiveNote
    {
        public int Source;
        public byte Channel;
        public byte Note;

        // the note is sustained: it turns off when the channel's sustain is turned off
        public bool Sustain;

        public void Clear()
        {
            Source = 0x7F;
            Channel = 0xFF;
            Note = 0xFF;
            Sustain = false;
        }
    }

    /// <summary>SysExData: a queued SysEx message, without F0 and F7.</summary>
    private readonly record struct SysExData(byte[] Data, int Source);
}
