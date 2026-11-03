using Gue.Audio.Midi;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Resources;

namespace Gue.Made.Sound;

/// <summary>What sfGetSynthType tells the scripts, ScummVM's <c>SynthType</c>.</summary>
internal enum SynthType
{
    Default = 0,
    PCSpeaker = 1,
    AdLib = 2,
    AdLibGold = 3,
    MT32 = 4,
}

/// <summary>
/// Return to Zork's music, port of ScummVM's <c>DOSMusicPlayer</c> (<c>made/music.cpp</c>): XMIDI
/// resources played through the Miles drivers, on an MT-32 when the engine has its ROMs (ScummVM
/// prefers the MT-32 for this game) and otherwise on the AdLib with the game's instrument bank.
/// With neither the game gets no music device, as ScummVM's null driver.
/// </summary>
internal sealed class MusicPlayer
{
    private readonly MadeEngine _vm;
    private readonly IXmidiPlayer? _player;

    public MusicPlayer(MadeEngine vm)
    {
        _vm = vm;
        if (vm.Mt32Roms is { } roms)
        {
            _player = new XmidiMt32Player(vm.Mixer.SampleRate, roms, vm.Host.Log);
            SynthType = SynthType.MT32;
        }
        else if (LoadInstrumentBank() is { } bank)
        {
            _player = new XmidiAdLibPlayer(vm.Mixer.SampleRate, bank);
            SynthType = SynthType.AdLib;
        }
        else
        {
            vm.Host.Log.Warning("made.music", "No AdLib instrument bank (SAMPLE.AD in rtzcd.red, or SAMPLE.AD beside the game): playing without music.");
            return;
        }

        vm.Mixer.Add(_player);
    }

    public SynthType SynthType { get; }

    public bool IsPlaying => _player?.IsPlaying ?? false;

    /// <summary>Whether the music exists, which is all the original's preload amounts to.</summary>
    public bool Load(short musicNum) => _vm.Resources.GetXmidi(musicNum) is not null;

    public void Play(short musicNum)
    {
        if (musicNum > 0 && _vm.Resources.GetXmidi(musicNum) is { } xmidi)
        {
            _player?.Play(xmidi.Data);
        }
    }

    public void Stop() => _player?.Stop();

    /// <summary>DOSMusicPlayer::close: stops the music, and Return to Zork bids farewell on the MT-32's display.</summary>
    public void Close()
    {
        _player?.Stop();
        (_player as XmidiMt32Player)?.ShowLcdMessage(XmidiMt32Player.ReturnToZorkGoodbyeMessage);
    }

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
