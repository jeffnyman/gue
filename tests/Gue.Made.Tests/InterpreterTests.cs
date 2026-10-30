using System.Buffers.Binary;
using System.Text;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Database;
using Gue.Made.Detection;
using Gue.Made.Resources;
using Gue.Made.Script;

namespace Gue.Made.Tests;

/// <summary>Runs hand-assembled scripts in a database built for the purpose.</summary>
public class InterpreterTests
{
    // opcodes
    private const byte Add = 8, Push = 6, Mul = 10, LoadConstant = 19, Set = 23, Return = 31, Call = 32, Arg = 40, Extend = 52;
    private const byte SfAllocTimer = 33;

    /// <summary>Builds an ADVSYS version 209 database whose objects are byte arrays holding the given code.</summary>
    internal static byte[] BuildDatabase(int gameStateWords, params byte[][] codeObjects)
    {
        const int headerSize = 56;
        var objects = new MemoryStream();
        var offsets = new List<int>();
        Span<byte> header = stackalloc byte[6];
        foreach (var code in codeObjects)
        {
            offsets.Add((int)objects.Position | 1); // odd: a constant object
            BinaryPrimitives.WriteUInt16LittleEndian(header, 0);
            BinaryPrimitives.WriteUInt16LittleEndian(header[2..], MadeObject.ByteArrayClass);
            BinaryPrimitives.WriteUInt16LittleEndian(header[4..], (ushort)code.Length);
            objects.Write(header);
            objects.Write(code);

            // objects start on even offsets: the low bit of an index entry marks a constant
            if (objects.Position % 2 != 0)
            {
                objects.WriteByte(0);
            }
        }

        int objectIndexOffs = headerSize;
        int gameStateOffs = objectIndexOffs + offsets.Count * 4;
        int objectsOffs = gameStateOffs + gameStateWords * 2;
        var file = new byte[objectsOffs + objects.Length];
        var span = file.AsSpan();

        Encoding.ASCII.GetBytes("ADVSYS").CopyTo(span);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], 209);
        Encoding.ASCII.GetBytes("test").CopyTo(span[10..]);
        BinaryPrimitives.WriteUInt16LittleEndian(span[28..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[30..], (uint)objectIndexOffs);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], (ushort)offsets.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(span[36..], (uint)gameStateOffs);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)(gameStateWords * 2));
        BinaryPrimitives.WriteUInt32LittleEndian(span[44..], (uint)objectsOffs);
        BinaryPrimitives.WriteUInt32LittleEndian(span[48..], (uint)objects.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(span[52..], 1); // the main code is object 1

        for (int i = 0; i < offsets.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[(objectIndexOffs + i * 4)..], (uint)offsets[i]);
        }

        objects.ToArray().CopyTo(span[objectsOffs..]);
        return file;
    }

    private static MadeEngine Run(byte[] database)
    {
        var prj = new byte[0x1A]; // a resource archive with no index entries
        var game = new MemoryGameContainer("test").Add("rtzcd.dat", database).Add("rtzcd.prj", prj);
        var description = MadeDetectionTables.Games.First(g => g.Features == MadeFeatures.Cd);
        var engine = new MadeEngine(new HeadlessHost(), game, new MadeDetectedGame(description, "test"));
        engine.Initialize();
        engine.Start();
        return engine;
    }

    [Fact]
    public void ArithmeticCallsAndKernelFunctionsRun()
    {
        byte[] main =
        [
            Push, LoadConstant, 7, 0, Push, LoadConstant, 6, 0, Mul, Set, 0, 0, // var 0 = 7 * 6
            LoadConstant, 2, 0, Push, LoadConstant, 5, 0, Call, 1, Set, 1, 0,   // var 1 = object 2 called with 5
            Extend, SfAllocTimer, 0, Set, 2, 0,                                 // var 2 = sfAllocTimer()
            Return,
        ];
        byte[] addThree = [Push, Arg, 0, Push, LoadConstant, 3, 0, Add, Return];

        using var engine = Run(BuildDatabase(4, main, addThree));

        Assert.Equal(42, engine.Database.GetVar(0));
        Assert.Equal(8, engine.Database.GetVar(1));
        Assert.Equal(1, engine.Database.GetVar(2));
        Assert.True(engine.ShouldQuit);
    }

    [Fact]
    public void KernelCallsAreTracedWithTheirArguments()
    {
        byte[] main = [Push, LoadConstant, 3, 0, Push, LoadConstant, 9, 0, Extend, 31, 2, Return]; // sfSetTimer(3, 9)
        var prj = new byte[0x1A];
        var game = new MemoryGameContainer("test").Add("rtzcd.dat", BuildDatabase(1, main)).Add("rtzcd.prj", prj);
        var description = MadeDetectionTables.Games.First(g => g.Features == MadeFeatures.Cd);
        using var engine = new MadeEngine(new HeadlessHost(), game, new MadeDetectedGame(description, "test"));
        engine.Initialize();

        var calls = new List<string>();
        engine.Script.Functions.Trace = (name, argv) => calls.Add($"{name}({argv[1]}, {argv[0]})");
        engine.Start();

        Assert.Equal(["sfSetTimer(3, 9)"], calls);
    }

    [Theory]
    [InlineData("%d points", new short[] { 42 }, "42 points")]
    [InlineData("%02d:%02d", new short[] { 5, 7 }, "05:07")]
    [InlineData("%-3d|", new short[] { 1 }, "1  |")]
    [InlineData("%u %x %X", new short[] { -1, 255, 255 }, "65535 ff FF")]
    [InlineData("100%%", new short[] { }, "100%")]
    [InlineData("%c!", new short[] { 65 }, "A!")]
    public void PrintfFormatsSixteenBitArguments(string format, short[] args, string expected)
    {
        Assert.Equal(expected, Printf.Format(format, args));
    }
}

/// <summary>Runs Return to Zork's own scripts headless. Skipped without the game data.</summary>
public class GameTests
{
    private static (MadeEngine Engine, HeadlessHost Host)? Start(ISaveStore? saves = null)
    {
        var root = GameLibrary.Folder("return-to-zork");
        if (root is null || new EngineRegistry().Add(new MadeEngineProvider()).DetectInDirectory(root) is not var (container, games))
        {
            return null;
        }

        var host = new HeadlessHost(saves: saves ?? new MemorySaveStore());
        var engine = (MadeEngine)new MadeEngineProvider().Create(host, container, games[0]);
        engine.Initialize();
        return (engine, host);
    }

    [Fact]
    public void TheDatabaseHoldsTheGame()
    {
        if (Start() is not var (engine, _))
        {
            return;
        }

        using (engine)
        {
            Assert.Equal("rtz", engine.Database.Name);
            Assert.Equal(11044, engine.Database.ObjectCount);
            Assert.True(engine.Database.GetObject(engine.Database.MainCodeObjectIndex) is { Class: MadeObject.ByteArrayClass });
        }
    }

    /// <summary>Seven seconds in, the screen is the INFOCOM logo, picture 1319, exactly.</summary>
    [Fact]
    public void TheOpeningShowsTheInfocomLogo()
    {
        if (Start() is not var (engine, host))
        {
            return;
        }

        using (engine)
        {
            host.Continue(engine, 1);
            for (int tick = 1; tick < 420; tick++)
            {
                Assert.True(engine.Tick(host.TickInterval).Continue);
            }

            var logo = engine.Resources.GetPicture(1319)!;
            Assert.Equal(logo.Picture.Pixels, host.Graphics.LastFrame!.Pixels);
            Assert.Equal(logo.Palette, host.Graphics.Colors[..logo.Palette.Length].ToArray());
        }
    }

    [Fact]
    public void SavesRoundTripInScummVmsFormat()
    {
        var saves = new MemorySaveStore();
        if (Start(saves) is not var (engine, _))
        {
            return;
        }

        using (engine)
        {
            var dat = engine.Database;
            dat.SetVar(10, 1234);
            Assert.Equal(0, dat.SaveGame(saves, "rtz.001", "At the vulture", 0));

            dat.SetVar(10, -1);
            Assert.Equal(1, dat.LoadGame(saves, "rtz.001", version: 7));
            Assert.Equal(-1, dat.GetVar(10));

            Assert.Equal(0, dat.LoadGame(saves, "rtz.001", 0));
            Assert.Equal(1234, dat.GetVar(10));
            Assert.Equal("At the vulture", dat.GetSavegameDescription(saves, "rtz.001", 0));

            using var stream = saves.OpenRead("rtz.001")!;
            Assert.Equal(4 + 4 + 2 + 64 + dat.GameStateSize, stream.Length);
        }
    }
}
