using Gue.Core.Hosting;

namespace Gue.Audio.Midi;

/// <summary>
/// XMIDI music played on a synthesiser and rendered for the mixer: what ScummVM's MADE
/// DOSMusicPlayer does with whichever MIDI driver it opened.
/// </summary>
internal interface IXmidiPlayer : IAudioSource
{
    /// <summary>MidiParser::isPlaying: a track is loaded, not finished and not stopped.</summary>
    bool IsPlaying { get; }

    /// <summary>The driver's user music volume, 0 to 256.</summary>
    int MusicVolume { get; set; }

    /// <summary>Unloads any current music, then loads (and so starts) this.</summary>
    void Play(byte[] xmidi);

    void Stop();

    void Pause();

    void Resume();
}
