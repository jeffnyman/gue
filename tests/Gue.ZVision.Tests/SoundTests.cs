using System.Text.RegularExpressions;
using Gue.ZVision.Detection;
using Gue.ZVision.Scripting;
using Gue.ZVision.Scripting.Effects;
using Gue.ZVision.Sound;

namespace Gue.ZVision.Tests;

/// <summary>The games' sound format, the volume curves, and the sound effects in the real games. The real-data tests skip without the data.</summary>
public partial class SoundTests
{
    [Fact]
    public void AdpcmScalesEachBitByTheStepAndAdaptsIt()
    {
        var decoder = new RawChunkDecoder(stereo: false);
        var samples = new short[4];

        // 0x40 is the whole step (7 at index 0) and moves the index on 4; then 0x7F adds the step
        // at index 4 (11) and its six halvings and moves it on 12; then 0xC0 takes off the step at
        // index 16 (0x22); then 0x00 adds nothing
        decoder.Decode([0x40, 0x7F, 0xC0, 0x00], samples);
        int step4 = 11;
        int all = step4 + (step4 >> 1) + (step4 >> 2) + (step4 >> 3) + (step4 >> 4) + (step4 >> 5) + (step4 >> 6);
        Assert.Equal(7, samples[0]);
        Assert.Equal(7 + all, samples[1]);

        Assert.Equal(7 + all - 0x22, samples[2]);
        Assert.Equal(samples[2], samples[3]);
    }

    [Fact]
    public void AdpcmStereoKeepsAStateForEachChannelAndClips()
    {
        var decoder = new RawChunkDecoder(stereo: true);
        var samples = new short[6];
        decoder.Decode([0x40, 0xC0, 0x40, 0xC0, 0x40, 0xC0], samples);
        Assert.Equal(new short[] { 7, -7, 7 + 11, -7 - 11, 7 + 11 + 0x10, -7 - 11 - 0x10 }, samples);

        // the largest steps pile up to the limit and stay there
        var loud = new RawChunkDecoder(stereo: false);
        var clipped = new short[64];
        loud.Decode(Enumerable.Repeat((byte)0x7F, 64).ToArray(), clipped);
        Assert.Equal(short.MaxValue, clipped[^1]);
    }

    [Fact]
    public void TheLetterInTheNameGivesTheFormat()
    {
        // Nemesis reads the seventh letter, Grand Inquisitor the eighth
        Assert.Equal(new ZorkRaw.SoundParams('a', 22050, false, false, true), ZorkRaw.GetSoundParams("mq00h2aa.ifp", ZVisionGameId.Nemesis));
        Assert.Equal(new ZorkRaw.SoundParams('p', 22050, false, true, true), ZorkRaw.GetSoundParams("pe5ed05p.raw", ZVisionGameId.GrandInquisitor));
        Assert.Null(ZorkRaw.GetSoundParams("x.raw", ZVisionGameId.GrandInquisitor));
        Assert.Null(ZorkRaw.GetSoundParams("abcdefi.raw", ZVisionGameId.Nemesis));

        // unpacked: 16-bit little-endian, or signed 8-bit
        Assert.Equal(new short[] { 0x1234, -2 }, ZorkRaw.Decode([0x34, 0x12, 0xFE, 0xFF, 0x00], new('2', 8000, false, false, true)));
        Assert.Equal(new short[] { 0x7F00, -0x8000 }, ZorkRaw.Decode([0x7F, 0x80], new('0', 8000, false, false, false)));
    }

    [Fact]
    public void VolumesFollowTheGamesCurvesAndDropBehind()
    {
        Assert.Equal(255, VolumeManager.Convert(100, VolumeScaling.PowerLaw));
        Assert.Equal(255, VolumeManager.Convert(250, VolumeScaling.PowerLaw));
        Assert.Equal(127, VolumeManager.Convert(50, VolumeScaling.Linear));
        Assert.Equal(90, VolumeManager.Convert(50, VolumeScaling.PowerLaw));
        Assert.Equal(8, VolumeManager.Convert(50, VolumeScaling.LogAmplitude));
        Assert.Equal(0, VolumeManager.Convert(0, VolumeScaling.LogAmplitude));

        // ahead and to the side the same; from behind, 5 dB down; a sound with no direction, none
        var volumes = new VolumeManager(VolumeScaling.Linear);
        Assert.Equal(255, volumes.Convert(100, 0f));
        Assert.Equal(255, volumes.Convert(100, -90f));
        Assert.Equal(81, volumes.Convert(100, 180f));
        Assert.Equal(81, volumes.Convert(100, -540f));
        Assert.Equal(255, volumes.Convert(100, 180f, directionality: 0));
    }

    [GeneratedRegex(@"(?:music|universe_music|syncsound):\d+\(([^)]*)\)", RegexOptions.IgnoreCase)]
    private static partial Regex SoundAction();

    [Theory]
    [InlineData("zork-nemesis", "znemesis", "")]
    [InlineData("ZGI_DVD.iso", "zgi", "me00h62p.raw: no samples")]
    public void EverySoundTheScriptsNameHasAFormatAndOpens(string library, string gameId, string missing)
    {
        if (GameLibrary.Path(library) is not { } path)
        {
            return;
        }

        var game = new Game(path, gameId);
        var files = game.Engine.Files;
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (script, _) in files.EnumerateFiles().Where(f => f.Name.EndsWith(".scr", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = files.OpenFile(script)!;
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            foreach (Match match in SoundAction().Matches(reader.ReadToEnd()))
            {
                // the MIDI notes (kind 4) name no file; ScummVM reads the scripts in lower case
                if (match.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, var name, ..] && name.Contains('.'))
                {
                    names.Add(name.ToLowerInvariant());
                }
            }
        }

        Assert.True(names.Count > 500);
        var problems = new List<string>();
        foreach (var name in names)
        {
            if (ZorkRaw.GetSoundParams(name, game.Engine.GameId) is null)
            {
                problems.Add($"{name}: no format");
            }
            else if (ZorkRaw.Open(game.Engine, name, loop: false) is not { } sound || sound.Read(new short[64]) == 0)
            {
                problems.Add($"{name}: no samples");
            }
        }

        // Grand Inquisitor's gjnj names a sound its data does not have
        Assert.Equal(missing, string.Join("; ", problems));
    }

    [Fact]
    public void NemesisGrueSoundPlaysAndTurnsWithTheView()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // mq10, the dark room: its grue sound (slot 15114) starts when the grue's state is set,
        // and a pan track points it at x 0 of the panorama
        var game = new Game(path, "znemesis");
        game.GoTo("mq10");
        game.Scripts.SetStateValue(15111, 0);
        game.Scripts.SetStateValue(15113, 1);
        game.Play(5);
        var grue = Assert.IsType<MusicEffect>(game.Scripts.GetSideFX(15114));
        Assert.True(grue.IsLoaded);
        Assert.Equal(1, game.Scripts.GetStateValue(15114));
        Assert.True(grue.Channel!.IsPlaying);
        Assert.IsType<PanTrackEffect>(game.Scripts.GetSideFX(16015));

        // a quarter turn to the left of it: the sound is on the right, at full volume
        int width = game.Engine.RenderManager.BackgroundWidth;
        foreach (var (view, balance, volume) in new[] { (-width / 4, 127, 255), (width / 2, 0, 81), (0, 0, 255) })
        {
            game.Engine.RenderManager.SetBackgroundPosition((view + width) % width);
            game.Play(1);
            float azimuth = 360 * 0 / width - 360 * game.Scripts.GetStateValue(StateKey.ViewPos) / width;
            Assert.Equal((int)(127 * MathF.Sin(azimuth * (float)0.0174532925199433)), grue.Balance);
            Assert.Equal(balance, Math.Abs(grue.Balance), 1.0);
            Assert.Equal(volume, grue.VolumeOut, 3.0);
            Assert.Equal(grue.Balance, grue.Channel.Balance);
            Assert.Equal(grue.VolumeOut, grue.Channel.Volume);
        }

        // with QSound off, no direction
        game.Scripts.SetStateValue(StateKey.Qsound, 0);
        game.Engine.RenderManager.SetBackgroundPosition(width / 4);
        game.Play(1);
        Assert.Equal((0, 255), ((int)grue.Balance, (int)grue.VolumeOut));

        // the music action again replaces it; killed, its key is 2 and its channel stops
        game.Scripts.KillSideFx(15114);
        game.Play(1);
        Assert.Equal(2, game.Scripts.GetStateValue(15114));
        Assert.False(grue.Channel.IsPlaying);
    }

    [Fact]
    public void AMissingSoundEndsAtOnceWithItsKeyTwo()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.GoTo("mq10");
        var effect = new MusicEffect(game.Engine, 30000, "nothere0.raw", false, 100);
        Assert.False(effect.IsLoaded);
        Assert.NotEqual(1, game.Scripts.GetStateValue(30000));
        game.Scripts.AddSideFX(effect);
        game.Play(2);
        Assert.Null(game.Scripts.GetSideFX(30000));
        Assert.Equal(2, game.Scripts.GetStateValue(30000));
    }

    [Fact]
    public void ASoundFadesAStepEachCycle()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.GoTo("mq10");
        var effect = new MusicEffect(game.Engine, 30000, "mq00h2aa.ifp", true, 100);
        game.Scripts.AddSideFX(effect);
        effect.SetFade(1000, 0);
        game.Play(30);
        Assert.InRange(effect.Volume, 30, 70);
        game.Play(40);
        Assert.Equal(0, effect.Volume);
        Assert.Equal(0, effect.Channel!.Volume);

        // looped, it is still playing
        Assert.True(effect.Channel.IsPlaying);
        Assert.Equal(1, game.Scripts.GetStateValue(30000));
    
    }

    [Fact]
    public void NemesisMidiNotesPlayOnTheAdLibUntilRemoved()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // tj4e's flute: program 74, a note held while its effect lasts, each note on its own channel
        var game = new Game(path, "znemesis");
        game.GoTo("tj4e");
        game.Scripts.KillSideFxType(ScriptingEffectType.Audio);
        game.Play(1);
        static double Rms(short[] samples) => Math.Sqrt(samples.Average(x => (double)x * x));
        Assert.True(Rms(game.Host.Audio.Pull(4410)) < 5);

        var first = new MusicMidiEffect(game.Engine, 30001, 74, 69, 100);
        var second = new MusicMidiEffect(game.Engine, 30002, 74, 72, 100);
        game.Scripts.AddSideFX(first);
        game.Scripts.AddSideFX(second);
        Assert.Equal((0, 1), (first.Channel, second.Channel));
        Assert.Equal((1, 1), (game.Scripts.GetStateValue(30001), game.Scripts.GetStateValue(30002)));
        Assert.True(Rms(game.Host.Audio.Pull(4410)) > 300);

        game.Scripts.KillSideFx(30001);
        game.Scripts.KillSideFx(30002);
        Assert.Equal((2, 2), (game.Scripts.GetStateValue(30001), game.Scripts.GetStateValue(30002)));
        game.Host.Audio.Pull(44100);
        Assert.True(Rms(game.Host.Audio.Pull(4410)) < 5);
        Assert.Equal(0, game.Engine.MidiManager.GetFreeChannel());
    }
}
