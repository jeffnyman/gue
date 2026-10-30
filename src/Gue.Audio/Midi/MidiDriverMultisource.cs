namespace Gue.Audio.Midi;

/// <summary>
/// The base of MIDI drivers that play several streams (sources) of MIDI data at once: a port of
/// MidiDriver_Multisource in ScummVM's audio/mididrv_ms.cpp. Each source has a volume, scaled
/// against its neutral volume, and a type (music or sound effects) that picks the user volume
/// applied when <see cref="UserVolumeScaling"/> is on.
/// </summary>
/// <remarks>
/// Left out, as MADE uses none of it: volume fades (startFade, abortFade, updateFading; with no
/// fade, deinitSource's abortFade and onTimer's updateFading do nothing), setSourceType,
/// resetSourceVolume, the setters of the controller defaults (so every default stays -1, "none")
/// and instrument remapping. The user mute settings are not here either: GUE's hosts mute the
/// whole mix, so nothing is ever muted at the driver.
/// </remarks>
internal abstract class MidiDriverMultisource : MidiDriver
{
    /// <summary>MAXIMUM_SOURCES.</summary>
    public const int MaximumSources = 10;

    /// <summary>DEFAULT_SOURCE_NEUTRAL_VOLUME.</summary>
    public const ushort DefaultSourceNeutralVolume = 255;

    protected readonly MidiSource[] _sources = new MidiSource[MaximumSources];

    protected readonly ControllerDefaults _controllerDefaults = new();

    // _userMusicVolume / _userSfxVolume: 192 until syncSoundSettings reads the settings
    protected int _userMusicVolume = 192;
    protected int _userSfxVolume = 192;

    /// <summary>The number of microseconds between timer callbacks.</summary>
    protected uint _timerRate;

    protected MidiDriverMultisource()
    {
        for (int i = 0; i < MaximumSources; ++i)
        {
            // default source type: 0 = music, 1+ = SFX
            _sources[i] = new MidiSource { Type = i == 0 ? SourceType.Music : SourceType.Sfx };
        }
    }

    /// <summary>The type of audio a source produces.</summary>
    public enum SourceType
    {
        /// <summary>Not specified (treated as music).</summary>
        Undefined,
        Music,
        Sfx,
    }

    /// <summary>
    /// PROP_USER_VOLUME_SCALING: whether MIDI channel volumes are scaled by the user volume
    /// settings. MADE turns it on.
    /// </summary>
    public bool UserVolumeScaling { get; set; }

    /// <summary>
    /// The user music volume, 0 to 256; setting it is syncSoundSettings with that music_volume
    /// (the effects volume is left as it is: GUE's MIDI sources are all music).
    /// </summary>
    public int MusicVolume
    {
        get => _userMusicVolume;
        set => SyncSoundSettings(value);
    }

    /// <summary>
    /// MidiDriver::setTimerCallback: called on every timer tick (every <see cref="MidiDriver.BaseTempo"/>
    /// µs of audio).
    /// </summary>
    public Action? TimerCallback { get; set; }

    /// <summary>send(uint32): an event without a source.</summary>
    public override void Send(uint b) => Send(-1, b);

    /// <summary>send(int8 source, uint32 b): an event of a source (-1 for none).</summary>
    public abstract override void Send(int source, uint b);

    /// <summary>MidiDriver_BASE::send(int8 source, byte status, byte firstOp, byte secondOp).</summary>
    public void Send(int source, byte status, byte firstOp, byte secondOp) =>
        Send(source, status | ((uint)firstOp << 8) | ((uint)secondOp << 16));

    /// <summary>deinitSource: aborts the source's fade (there are none) and stops its notes.</summary>
    public virtual void DeinitSource(byte source) => StopAllNotes(source, 0xFF);

    /// <summary>setSourceVolume(uint16): the volume of every source.</summary>
    public void SetSourceVolume(ushort volume)
    {
        for (int i = 0; i < MaximumSources; ++i)
        {
            SetSourceVolume((byte)i, volume);
        }
    }

    /// <summary>setSourceVolume(uint8, uint16): MIDI volumes of the source are scaled by volume / neutral volume.</summary>
    public void SetSourceVolume(byte source, ushort volume)
    {
        _sources[source].Volume = volume;

        // set the volume for active notes and/or MIDI channels of this source
        ApplySourceVolume(source);
    }

    /// <summary>setSourceNeutralVolume(uint16): the neutral volume of every source.</summary>
    public void SetSourceNeutralVolume(ushort volume)
    {
        for (int i = 0; i < MaximumSources; ++i)
        {
            SetSourceNeutralVolume((byte)i, volume);
        }
    }

    /// <summary>setSourceNeutralVolume(uint8, uint16): the source volume at which MIDI volumes are not changed.</summary>
    public void SetSourceNeutralVolume(byte source, ushort volume) => _sources[source].NeutralVolume = volume;

    /// <summary>
    /// syncSoundSettings: takes the user music volume (ScummVM reads music_volume from its
    /// settings) and applies it to the channels.
    /// </summary>
    public void SyncSoundSettings(int musicVolume)
    {
        _userMusicVolume = Math.Clamp(musicVolume, 0, 256);

        // applySourceVolume applies the user volume
        ApplySourceVolume(0xFF);
    }

    /// <summary>
    /// stopAllNotes(uint8 source, uint8 channel): stops the active notes, sustained ones too, of a
    /// source and/or MIDI channel; 0xFF for all.
    /// </summary>
    public abstract void StopAllNotes(byte source, byte channel);

    /// <summary>applySourceVolume: sets the source volume on the active notes and/or channels of a source, 0xFF for all.</summary>
    protected abstract void ApplySourceVolume(byte source);

    /// <summary>onTimer: updates fades (none here), then calls the timer callback.</summary>
    protected virtual void OnTimer() => TimerCallback?.Invoke();

    /// <summary>MidiSource: the data of a source of MIDI data.</summary>
    protected sealed class MidiSource
    {
        public SourceType Type = SourceType.Undefined;

        // relative volume for this source as defined by the game; default the neutral 255
        public ushort Volume = DefaultSourceNeutralVolume;

        // the source volume at which MIDI volumes are used as they are; minimum 1
        public ushort NeutralVolume = DefaultSourceNeutralVolume;
    }

    /// <summary>
    /// ControllerDefaults: the values to set on each controller when a source starts using a
    /// channel; -1 for none. MADE sets none.
    /// </summary>
    protected sealed class ControllerDefaults
    {
        public readonly sbyte[] Program = [-1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1];
        public readonly sbyte InstrumentBank = -1;
        public readonly sbyte Drumkit = -1;
        public readonly sbyte ChannelPressure = -1;
        public readonly short PitchBend = -1;
        public readonly sbyte Modulation = -1;
        public readonly sbyte Volume = -1;
        public readonly sbyte Panning = -1;
        public readonly sbyte Expression = -1;
        public readonly sbyte Sustain = -1;
        public readonly sbyte Reverb = -1;
        public readonly sbyte Chorus = -1;
        public readonly short Rpn = -1;
        public readonly sbyte PitchBendSensitivity = -1;
    }
}
