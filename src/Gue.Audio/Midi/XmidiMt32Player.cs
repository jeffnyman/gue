using System.Text;
using Gue.Audio.Mt32;
using Gue.Core.Hosting;

namespace Gue.Audio.Midi;

/// <summary>
/// Plays XMIDI through the Miles MT-32 driver into an MT-32; an IAudioSource the engine adds to
/// its Mixer. The MT-32 half of ScummVM's MADE DOSMusicPlayer (engines/made/music.cpp) with Miles
/// audio: MidiDriver_Miles_MIDI_create(MT_MT32, "") with PROP_USER_VOLUME_SCALING, opened on the
/// MT-32 emulator, and an XMIDI parser created with createParser_XMIDI(nullptr, nullptr, 0), the
/// driver's base tempo as its timer rate and mpSendSustainOffOnNotesOff set.
/// </summary>
/// <remarks>
/// As in ScummVM the parser's onTimer is the driver's timer callback, and the driver's timer is
/// the emulated synth's sample clock (MidiDriver_Emulated::readBuffer): every 4 ms of rendered
/// audio, between exactly those samples, so the tempo does not depend on how the host sizes its
/// buffers. <see cref="Read"/> runs on the host's audio thread and everything else on the engine
/// thread; one lock covers the parser, the driver and the synth.
/// </remarks>
internal sealed class XmidiMt32Player : IXmidiPlayer
{
    /// <summary>MT32_GOODBYE_MSG: what DOSMusicPlayer::close puts on the LCD for Return to Zork (DOS).</summary>
    public const string ReturnToZorkGoodbyeMessage = "Return To Zork Soon!";

    private readonly Lock _lock = new();
    private readonly IMidiDevice _device;
    private readonly MidiDriverEmulated _output;
    private readonly MilesMidiDriver _driver;
    private readonly MidiParserXmidi _parser;

    /// <summary>Plays on an MT-32 emulator opened with <paramref name="roms"/>.</summary>
    /// <param name="sampleRate">The mixer's output rate.</param>
    /// <param name="roms">The control and PCM ROMs.</param>
    /// <param name="log">Where the emulator's LCD messages and debug output go.</param>
    /// <exception cref="InvalidDataException">The emulator refuses the ROMs.</exception>
    public XmidiMt32Player(int sampleRate, Mt32RomSet roms, ILog? log = null)
        : this(sampleRate, new Mt32Emulator(roms, sampleRate, log))
    {
    }

    /// <param name="sampleRate">The mixer's output rate, which <paramref name="device"/> renders at.</param>
    /// <param name="device">A native MT-32 (or an emulator of one) to play on.</param>
    public XmidiMt32Player(int sampleRate, IMidiDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;

        // MidiDriver_Miles_MIDI_create(MT_MT32, "") on the softsynth; DOSMusicPlayer turns on
        // PROP_USER_VOLUME_SCALING, then open() initializes the MT-32
        _output = new MidiDriverEmulated(device, sampleRate);
        _driver = new MilesMidiDriver(_output) { UserVolumeScaling = true };
        _driver.Open(AudioVolume.Unity);

        // DOSMusicPlayer::playXMIDI's parser set-up
        _parser = new MidiParserXmidi(callbackProc: null, source: 0);
        _parser.SetMidiDriver(_driver);
        _parser.SetTimerRate(_driver.BaseTempo);
        _parser.Property(MidiParser.MpSendSustainOffOnNotesOff, 1);

        // DOSMusicPlayer: _driver->setTimerCallback(this, &timerCallback) -> _parser->onTimer()
        _driver.TimerCallback = OnTimer;
    }

    /// <summary>MidiParser::isPlaying: a track is loaded, not finished and not stopped.</summary>
    public bool IsPlaying
    {
        get
        {
            lock (_lock)
            {
                return _parser.IsPlaying;
            }
        }
    }

    /// <summary>
    /// The driver's user music volume, 0 to 256, applied to the channel volumes as ScummVM does
    /// with PROP_USER_VOLUME_SCALING. Defaults to <see cref="AudioVolume.Unity"/>; ScummVM's
    /// default music_volume is 192 (<see cref="AudioVolume.Default"/>).
    /// </summary>
    public int MusicVolume
    {
        get
        {
            lock (_lock)
            {
                return _driver.MusicVolume;
            }
        }
        set
        {
            lock (_lock)
            {
                _driver.MusicVolume = value;
            }
        }
    }

    /// <summary>The 20 characters on the MT-32's LCD; empty when the device is not the emulator.</summary>
    public string DisplayText
    {
        get
        {
            lock (_lock)
            {
                return _device is Mt32Emulator emulator ? emulator.DisplayText : string.Empty;
            }
        }
    }

    internal MilesMidiDriver Driver => _driver;

    internal MidiParserXmidi Parser => _parser;

    internal IMidiDevice Device => _device;

    /// <summary>DOSMusicPlayer::playXMIDI: unloads any current music, then loads (and so starts) this.</summary>
    public void Play(byte[] xmidi)
    {
        ArgumentNullException.ThrowIfNull(xmidi);
        lock (_lock)
        {
            _parser.UnloadMusic();
            _parser.LoadMusic(xmidi);
        }
    }

    /// <summary>DOSMusicPlayer::stop: unloadMusic, which turns off every note.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _parser.UnloadMusic();
        }
    }

    /// <summary>MidiParser::pausePlaying: stops parsing and turns the notes off.</summary>
    public void Pause()
    {
        lock (_lock)
        {
            _parser.PausePlaying();
        }
    }

    /// <summary>MidiParser::resumePlaying.</summary>
    public void Resume()
    {
        lock (_lock)
        {
            _parser.ResumePlaying();
        }
    }

    /// <summary>
    /// Writes a message to the MT-32's LCD, padded or cut to its 20 characters: what
    /// DOSMusicPlayer::close does for Return to Zork (DOS), after stopping the parser, with
    /// <see cref="ReturnToZorkGoodbyeMessage"/> (sysExMT32 to MT32_DISPLAY_MEMORY_ADDRESS, not
    /// queued and without the delay).
    /// </summary>
    public void ShowLcdMessage(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var message = Encoding.ASCII.GetBytes(text.PadRight(MidiDriverMt32Gm.Mt32DisplayNumChars)[..MidiDriverMt32Gm.Mt32DisplayNumChars]);
        for (int i = 0; i < message.Length; i++)
        {
            // SysEx data bytes are 7-bit (sysExMT32 asserts it)
            message[i] &= 0x7F;
        }

        lock (_lock)
        {
            _driver.SysExMt32(message, MidiDriverMt32Gm.Mt32DisplayMemoryAddress, queue: false, delay: false);
        }
    }

    /// <summary>Renders the synth at the mixer's rate, running the parser's timer from the samples rendered.</summary>
    public void Read(Span<short> interleavedStereo)
    {
        lock (_lock)
        {
            int even = interleavedStereo.Length & ~1;
            _output.Read(interleavedStereo[..even]);
            if (even < interleavedStereo.Length)
            {
                interleavedStereo[even..].Clear();
            }
        }
    }

    private void OnTimer()
    {
        try
        {
            _parser.OnTimer();
        }
        catch (IndexOutOfRangeException)
        {
            // an event runs past the end of the data, where ScummVM would read whatever follows
            // the resource: stop this music rather than the audio thread
            _parser.UnloadMusic();
        }
    }
}
