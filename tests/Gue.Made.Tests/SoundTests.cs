using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Detection;
using Gue.Made.Sound;

namespace Gue.Made.Tests;

public class SoundDecoderTests
{
    [Fact]
    public void SilentChunksAreTheMidpoint()
    {
        var dest = new byte[4];
        var energy = new List<SoundEnergyItem>();

        SoundDecoder.Decompress([0x00], dest, chunkSize: 4, chunkCount: 1, energy);

        Assert.All(dest, b => Assert.Equal(0x80, b));
        Assert.Equal([new SoundEnergyItem(4, 0)], energy);
    }

    [Fact]
    public void RawChunksAreCopied()
    {
        var dest = new byte[4];
        var energy = new List<SoundEnergyItem>();

        SoundDecoder.Decompress([0x05, 1, 2, 3, 4], dest, 4, 1, energy);

        Assert.Equal([1, 2, 3, 4], dest);
        Assert.Equal(4, energy[0].Energy);
    }

    [Fact]
    public void TwoStepDeltasClimbAndFall()
    {
        // type 2: two deltas (bytes 64 -> 0 and 80 -> +32), then a bit per sample, low bit first
        var dest = new byte[8];

        SoundDecoder.Decompress([0x02, 64, 80, 0b0000_0111], dest, 8, 1);

        Assert.Equal([160, 192, 224, 224, 224, 224, 224, 224], dest);
    }

    [Fact]
    public void HalfLengthChunksAreStretched()
    {
        // delta type 1: two raw samples stand for four, the gaps filled with averages
        var dest = new byte[4];

        SoundDecoder.Decompress([0x45, 100, 200], dest, 4, 1);

        Assert.Equal([100, 150, 200, 200], dest);
    }
}

/// <summary>Sound in the engine, through scripts.</summary>
public class EngineSoundTests
{
    private const byte Push = 6, LoadConstant = 19, Set = 23, Return = 31, Extend = 52;
    private const byte SfPlayCd = 52, SfGetCdStatus = 54;

    [Fact]
    public void ACdTrackPlaysFromItsFile()
    {
        var folder = GameLibrary.Folder(Path.Combine("return-to-zork", "scummvm"));
        if (folder is null)
        {
            return;
        }

        // sfPlayCd(3) plays track 2; var 0 = what it returned, var 1 = sfGetCdStatus()
        byte[] main = [Push, LoadConstant, 3, 0, Extend, SfPlayCd, 1, Set, 0, 0, Extend, SfGetCdStatus, 0, Set, 1, 0, Return];
        var game = new MemoryGameContainer("test")
            .Add("rtzcd.dat", InterpreterTests.BuildDatabase(2, main))
            .Add("rtzcd.prj", new byte[0x1A])
            .Add("Track02.flac", File.ReadAllBytes(Path.Combine(folder, "Track02.flac")));
        var description = MadeDetectionTables.Games.First(g => g.Features == MadeFeatures.Cd);
        var host = new HeadlessHost();
        using var engine = new MadeEngine(host, game, new MadeDetectedGame(description, "test"));
        engine.Initialize();
        engine.Start();

        Assert.Equal(1, engine.Database.GetVar(0));
        Assert.Equal(1, engine.Database.GetVar(1));

        var output = new short[44100];
        host.Audio.Source!.Read(output);
        Assert.Contains(output, s => Math.Abs(s) > 1000);
    }

    /// <summary>Five and a half seconds in, the INFOCOM logo's sound (607) is playing.</summary>
    [Fact]
    public void TheLogoPlaysItsSound()
    {
        var root = GameLibrary.Folder("return-to-zork");
        if (root is null || new EngineRegistry().Add(new MadeEngineProvider()).DetectInDirectory(root) is not var (container, games))
        {
            return;
        }

        var host = new HeadlessHost();
        using var engine = (MadeEngine)new MadeEngineProvider().Create(host, container, games[0]);
        host.Run(engine, 330);

        var output = new short[8820];
        host.Audio.Source!.Read(output);
        double rms = Math.Sqrt(output.Average(s => (double)s * s));
        Assert.True(rms > 1000, $"RMS {rms:F0}: the logo should be sounding.");
    }
}
