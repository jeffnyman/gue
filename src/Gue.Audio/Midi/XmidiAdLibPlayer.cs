using Gue.Audio.Opl;
using Gue.Core.Hosting;

namespace Gue.Audio.Midi;

/// <summary>
/// Plays XMIDI through the Miles AdLib driver into an emulated OPL; an IAudioSource the engine
/// adds to its Mixer. The AdLib half of ScummVM's MADE DOSMusicPlayer (engines/made/music.cpp):
/// an XMIDI parser created with createParser_XMIDI(nullptr, nullptr, 0), the driver's base tempo
/// as its timer rate and mpSendSustainOffOnNotesOff set, feeding MidiDriver_Miles_AdLib.
/// </summary>
/// <remarks>
/// As in ScummVM the parser's onTimer is the driver's timer callback, and the driver's timer is
/// the OPL's sample clock (EmulatedChip::readBuffer): every 4 ms of rendered audio, between
/// exactly those samples, so the tempo does not depend on how the host sizes its buffers.
/// <see cref="Read"/> runs on the host's audio thread and everything else on the engine thread;
/// one lock covers the parser, the driver and the chip.
/// </remarks>
internal sealed class XmidiAdLibPlayer : IXmidiPlayer
{
    private readonly Lock _lock = new();
    private readonly MilesAdLibDriver _driver;
    private readonly MidiParserXmidi _parser;

    /// <param name="sampleRate">The mixer's output rate.</param>
    /// <param name="instrumentBank">The bytes of SAMPLE.AD (Miles AdLib "global timbre library" format).</param>
    public XmidiAdLibPlayer(int sampleRate, byte[] instrumentBank)
    {
        ArgumentNullException.ThrowIfNull(instrumentBank);

        // MidiDriver_Miles_AdLib_create + open(); with ScummVM's default emulator it is an OPL3
        _driver = new MilesAdLibDriver(sampleRate, MilesAdLibInstrumentBank.Load(instrumentBank), OplType.Opl3);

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
    /// The driver's user music volume, 0 to 256, applied to the operator levels as ScummVM does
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

    internal MilesAdLibDriver Driver => _driver;

    internal MidiParserXmidi Parser => _parser;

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

    /// <summary>Renders the OPL at the mixer's rate, running the parser's timer from the samples rendered.</summary>
    public void Read(Span<short> interleavedStereo)
    {
        lock (_lock)
        {
            int even = interleavedStereo.Length & ~1;
            _driver.Opl.Read(interleavedStereo[..even]);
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
