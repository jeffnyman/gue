using Gue.Audio.Midi;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Resources;

namespace Gue.Made.Sound;

/// <summary>What sfGetSynthType tells the scripts, ScummVM's <c>SynthType</c>.</summary>
public enum SynthType
{
    Default = 0,
    PCSpeaker = 1,
    AdLib = 2,
    AdLibGold = 3,
    MT32 = 4,
}

/// <summary>
/// Return to Zork's music, port of ScummVM's <c>DOSMusicPlayer</c> (<c>made/music.cpp</c>) with an
/// AdLib: XMIDI resources played through the Miles AdLib driver with the game's instrument bank.
/// Without a bank the game gets no music device, as ScummVM's null driver.
/// </summary>
public sealed class MusicPlayer
{
    private readonly MadeEngine _vm;
    private readonly XmidiAdLibPlayer? _adlib;

    public MusicPlayer(MadeEngine vm)
    {
        _vm = vm;
        if (LoadInstrumentBank() is { } bank)
        {
            _adlib = new XmidiAdLibPlayer(vm.Mixer.SampleRate, bank);
            vm.Mixer.Add(_adlib);
        }
        else
        {
            vm.Host.Log.Warning("made.music", "No AdLib instrument bank (SAMPLE.AD in rtzcd.red, or SAMPLE.AD beside the game): playing without music.");
        }
    }

    public SynthType SynthType => _adlib is null ? SynthType.Default : SynthType.AdLib;

    public bool IsPlaying => _adlib?.IsPlaying ?? false;

    /// <summary>Whether the music exists, which is all the original's preload amounts to.</summary>
    public bool Load(short musicNum) => _vm.Resources.GetXmidi(musicNum) is not null;

    public void Play(short musicNum)
    {
        if (musicNum > 0 && _vm.Resources.GetXmidi(musicNum) is { } xmidi)
        {
            _adlib?.Play(xmidi.Data);
        }
    }

    public void Stop() => _adlib?.Stop();

    /// <summary>
    /// Installing the game writes SAMPLE.AD and SAMPLE.OPL, which are the same; the CD's
    /// rtzcd.red holds SAMPLE.AD, which is where ScummVM takes it from when it can.
    /// </summary>
    private byte[]? LoadInstrumentBank()
    {
        var game = _vm.Game;
        if (game.Exists("rtzcd.red"))
        {
            using var red = game.Open("rtzcd.red");
            if (RedReader.Load(red, "SAMPLE.AD") is { } bank)
            {
                return bank;
            }
        }

        return game.FirstExisting("SAMPLE.AD", "SAMPLE.OPL") is { } file ? game.ReadAllBytes(file) : null;
    }
}
