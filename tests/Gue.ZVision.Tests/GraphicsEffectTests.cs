using System.Buffers.Binary;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;
using Gue.ZVision.Graphics.Effects;
using Gue.ZVision.Scripting;
using Gue.ZVision.Scripting.Effects;

namespace Gue.ZVision.Tests;

/// <summary>
/// The region action's graphics effects (waves, light, fog) on small made-up pictures, the action
/// building them in a tiny game, and every region action of Nemesis building its effect on the
/// real data (skipped without it).
/// </summary>
public class GraphicsEffectTests
{
    /// <summary>A Nemesis game of empty scripts and the given files, in an archive.</summary>
    private static ZVisionEngine Game(params (string Name, byte[] Data)[] extra)
    {
        var zix = "000000\n----------\nDIR: .\nDIR: .\\scripts.zfs\n----------\n1 scripts.zfs\n";
        var scripts = new[] { "universe.scr", "g.scr", "ga.scr", "gary.scr" }
            .Select(name => (name, System.Text.Encoding.Latin1.GetBytes("# empty\n")));
        var tree = new MemoryGameContainer("game")
            .Add("game/nemesis.zix", System.Text.Encoding.Latin1.GetBytes(zix))
            .Add("game/scripts.zfs", ZfsArchiveTests.Build([0, 0, 0, 0], [.. scripts, .. extra]));
        var description = new ZVisionGameDescription("znemesis", string.Empty, [], "en", "dos", ZVisionFeatures.None, ZVisionGameId.Nemesis);
        var engine = new ZVisionEngine(new HeadlessHost(), new SubfolderGameContainer(tree, "game"), new ZVisionDetectedGame(description, "test"));
        engine.Initialize();
        engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60));
        return engine;
    }

    /// <summary>An uncompressed 16-bit TGA, top row first.</summary>
    private static byte[] Tga(int width, int height, Func<int, int, ushort> pixel)
    {
        var data = new byte[18 + width * height * 2];
        data[2] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)height);
        data[16] = 16;
        data[17] = 0x20;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(18 + (y * width + x) * 2), pixel(x, y));
            }
        }

        return data;
    }

    private static Surface555 Picture(int width, int height, Func<int, int, ushort> pixel)
    {
        var surface = new Surface555(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                surface[x, y] = pixel(x, y);
            }
        }

        return surface;
    }

    private static ushort[] Pixels(Surface555 surface)
    {
        var pixels = new ushort[surface.Width * surface.Height];
        for (int y = 0; y < surface.Height; y++)
        {
            surface.Row(y).CopyTo(pixels.AsSpan(y * surface.Width));
        }

        return pixels;
    }

    [Fact]
    public void LightRaisesThePixelsInItsMapByItsStepAndLeavesTheRest()
    {
        // a 4 by 2 region: the 3rd to 5th pixels in the map
        List<EffectMapUnit> map = [new(2, false), new(3, true), new(3, false)];
        var light = new LightEffect(null!, 1, ZRect.FromSize(4, 2), false, map, 2, -2, 2);
        var source = Picture(4, 2, (x, y) => Surface555.FromRgb(80, 80, 80));
        ushort grey = source[0, 0];

        // at rest it changes nothing
        Assert.All(Pixels(light.Draw(source)), p => Assert.Equal(grey, p));

        // a step up: one in each 5-bit component
        light.Update();
        var lit = Pixels(light.Draw(source));
        bool[] inMap = [false, false, true, true, true, false, false, false];
        for (int i = 0; i < lit.Length; i++)
        {
            Assert.Equal(inMap[i] ? (ushort)(grey + 0x0421) : grey, lit[i]);
        }

        // the source is not touched
        Assert.All(Pixels(source), p => Assert.Equal(grey, p));

        // up to the limit, round, and down below zero, where the step is taken away
        var positions = new List<int> { light.Position };
        for (int i = 0; i < 6; i++)
        {
            light.Update();
            positions.Add(light.Position);
        }

        Assert.Equal([1, 2, 1, 0, -1, -2, -1], positions);
        Assert.Equal((ushort)(grey - 0x0421), light.Draw(source)[2, 0]);
        Assert.Equal(grey, light.Draw(source)[1, 0]);
    }

    [Fact]
    public void LightLimitsAreTheMapsWithinItsDelta()
    {
        var light = new LightEffect(null!, 1, ZRect.FromSize(2, 2), false, [new(4, true)], 5, -1, 9);
        var positions = new List<int>();
        for (int i = 0; i < 12; i++)
        {
            light.Update();
            positions.Add(light.Position);
        }

        Assert.Equal([1, 2, 3, 4, 5, 4, 3, 2, 1, 0, -1, 0], positions);
    }

    [Fact]
    public void LightCarriesAComponentThatOverflowsIntoTheNext()
    {
        // blue at 31 plus one overflows into green, as the 16-bit addition does in ScummVM
        var light = new LightEffect(null!, 1, ZRect.FromSize(1, 1), false, [new(1, true)], 1);
        light.Update();
        Assert.Equal((ushort)(0x001F + 0x0421), light.Draw(Picture(1, 1, (_, _) => 0x001F))[0, 0]);
    }

    [Fact]
    public void WavesMoveEachPixelByTheSameAmountAcrossAndDownAndRepeat()
    {
        const int size = 16;
        var source = Picture(size, size, (x, y) => (ushort)(x + y * size));
        var wave = new WaveEffect(null!, 1, ZRect.FromSize(size, size), false, 4, 3, 3, 3.0f, 0.5f, 1.5f);

        // with no amplitude the picture is copied
        var still = new WaveEffect(null!, 1, ZRect.FromSize(size, size), false, 4, 3, 3, 0f, 0.5f, 1.5f);
        Assert.Equal(Pixels(source), Pixels(still.Draw(source)));

        var frames = new List<ushort[]>();
        for (int frame = 0; frame < 5; frame++)
        {
            var drawn = wave.Draw(source);
            frames.Add(Pixels(drawn));
            bool moved = false;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int from = drawn[x, y];
                    int dx = from % size - x, dy = from / size - y;

                    // the same offset both ways, unless one was clamped at the edge
                    if (from % size is > 0 and < size - 1 && from / size is > 0 and < size - 1)
                    {
                        Assert.Equal(dx, dy);
                    }

                    moved |= dx != 0;
                }
            }

            Assert.True(moved);
            wave.Update();
        }

        // each frame differs from the next, and after four it comes round again
        Assert.NotEqual(frames[0], frames[1]);
        Assert.Equal(frames[0], frames[4]);
    }

    [Fact]
    public void WavesDrawEachQuarterWithTheSameOffsets()
    {
        const int size = 8;
        var source = Picture(size, size, (x, y) => (ushort)(x + y * size));
        var wave = new WaveEffect(null!, 1, ZRect.FromSize(size, size), false, 1, 1, 1, 2.0f, 1f, 0f);
        var drawn = wave.Draw(source);

        // a point in the top-left quarter and the same point in the others move alike, clamped to the region
        int half = size / 2;
        int checkedPoints = 0;
        for (int y = 0; y < half; y++)
        {
            for (int x = 0; x < half; x++)
            {
                int sx = drawn[x, y] % size, sy = drawn[x, y] / size;
                if (sx - x != sy - y || sx is 0 or size - 1 || sy is 0 or size - 1)
                {
                    // clamped: the offset cannot be read back
                    continue;
                }

                int amount = sx - x;
                checkedPoints++;
                Assert.Equal(source[Math.Clamp(x + amount + half, 0, size - 1), Math.Clamp(y + amount + half, 0, size - 1)], drawn[x + half, y + half]);
                Assert.Equal(source[Math.Clamp(x + amount + half, 0, size - 1), Math.Clamp(y + amount, 0, size - 1)], drawn[x + half, y]);
                Assert.Equal(source[Math.Clamp(x + amount, 0, size - 1), Math.Clamp(y + amount + half, 0, size - 1)], drawn[x, y + half]);
            }
        }

        Assert.True(checkedPoints > 4);
    }

    [Fact]
    public void RegionActionBuildsAFogThatColoursOnlyTheMaskedPixels()
    {
        // a 4 by 2 mask with its right half in the effect, and a cloud of intensity 30 on top, 0 below
        var engine = Game(
            ("mask.tga", Tga(4, 2, (x, _) => x >= 2 ? (ushort)0x7FFF : (ushort)0)),
            ("fog.tga", Tga(4, 2, (_, y) => y == 0 ? (ushort)30 : (ushort)0)));
        var scripts = engine.ScriptManager;
        var action = new ActionRegion(engine, 3647, "mask.tga 10 20 100 200 30 9 0 0 0,1,fog.tga");
        Assert.True(action.Execute());

        // the rectangle is the mask's size
        Assert.Equal(new ZRect(10, 20, 14, 22), action.Rect);
        var region = Assert.IsType<RegionEffect>(scripts.GetSideFX(3647));
        var fog = Assert.IsType<FogEffect>(region.Effect);
        Assert.Same(fog, Assert.Single(engine.RenderManager.Effects));
        Assert.Equal(action.Rect, fog.Region);

        // run again it adds nothing
        action.Execute();
        Assert.Single(engine.RenderManager.Effects);

        // red, still: one step towards it, and the cloud's top row up to 31
        scripts.SetStateValue(StateKey.Ef9R, 31);
        fog.Update();
        Assert.Equal(((byte)1, (byte)0, (byte)0), fog.Color);
        Assert.Equal((ushort)31, fog.Clouds[0, 0]);
        Assert.Equal((ushort)1, fog.Clouds[0, 1]);

        var source = Picture(4, 2, (_, _) => Surface555.FromRgb(64, 64, 64));
        ushort grey = source[0, 0];
        var drawn = fog.Draw(source);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                // the full shade adds 8 to red; the faint ones are black at this strength
                ushort expected = x >= 2 && y == 0 ? Surface555.FromRgb(64 + 8, 64, 64) : grey;
                Assert.Equal(expected, drawn[x, y]);
            }
        }

        // the cloud's intensities turn round at 31
        fog.Update();
        Assert.Equal((ushort)30, fog.Clouds[0, 0]);

        // scrolling by the speed key, round the cloud's width
        scripts.SetStateValue(StateKey.Ef9Speed, 3);
        fog.Update();
        fog.Update();
        Assert.Equal(2, fog.Position);

        // the action cleaned up kills the region, which takes its effect from the view
        action.Dispose();
        Assert.Null(scripts.GetSideFX(3647));
        Assert.Empty(engine.RenderManager.Effects);
    }

    [Fact]
    public void RegionActionBuildsALightFromTheBackgroundAndStepsItAtItsDelay()
    {
        // a background with a 2 by 2 bright patch; the light's point in it
        ushort bright = Surface555.FromRgb(160, 160, 160);
        var engine = Game(("bg.tga", Tga(6, 6, (x, y) => x is 2 or 3 && y is 2 or 3 ? bright : (ushort)0x0842)));
        engine.RenderManager.SetBackgroundImage("bg.tga");
        var scripts = engine.ScriptManager;

        var action = new ActionRegion(engine, 7446, "useart[2,2,4] 1 1 4 4 50 1 0 0 3");
        Assert.Equal(new ZRect(1, 1, 5, 5), action.Rect);
        action.Execute();
        var region = Assert.IsType<RegionEffect>(scripts.GetSideFX(7446));
        var light = Assert.IsType<LightEffect>(region.Effect);
        Assert.Equal(3, light.Delta);
        Assert.False(light.IsPort);

        // the first cycle steps it, then every 50 ms
        region.Process(16);
        Assert.Equal(1, light.Position);
        region.Process(16);
        region.Process(16);
        Assert.Equal(1, light.Position);
        region.Process(18);
        Assert.Equal(2, light.Position);

        // only the patch brightens
        var drawn = light.Draw(engine.RenderManager.BackgroundImageSurface.SubArea(action.Rect));
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                bool inPatch = x + 1 is 2 or 3 && y + 1 is 2 or 3;
                Assert.Equal(inPatch ? (ushort)(bright + 2 * 0x0421) : (ushort)0x0842, drawn[x, y]);
            }
        }

        scripts.KillSideFx(7446);
        Assert.Empty(engine.RenderManager.Effects);
    }

    [Fact]
    public void RegionActionBuildsWavesFromItsSettings()
    {
        var engine = Game();
        var action = new ActionRegion(engine, 12585, "useart[0,0,0] 0 0 511 319 1000 0 1 0 80,1,3,5,0.5,2,none");
        action.Execute();
        var wave = Assert.IsType<WaveEffect>(Assert.IsType<RegionEffect>(engine.ScriptManager.GetSideFX(12585)).Effect);
        Assert.Equal(new ZRect(0, 0, 512, 320), wave.Region);
        Assert.True(wave.IsPort);
        Assert.Equal((uint)1000, ((RegionEffect)engine.ScriptManager.GetSideFX(12585)!).Delay);
    }

    [Fact]
    public void RegionActionOfAnUnknownKindOrMalformedAddsNothing()
    {
        var engine = Game();
        new ActionRegion(engine, 1, "useart[0,0,0] 0 0 9 9 100 5 0 0 1").Execute();
        new ActionRegion(engine, 2, "useart[0,0,0] 0 0 9 9 100 0 0 0 nonsense").Execute();
        new ActionRegion(engine, 3, "useart[0,0,0] 0 0 9").Execute();
        Assert.Empty(engine.RenderManager.Effects);
        Assert.Null(engine.ScriptManager.GetSideFX(1));
    }

    /// <summary>Every region action in Nemesis's scripts, in its location, builds its effect and draws.</summary>
    [Fact]
    public void NemesisRegionActionsBuildTheirEffects()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var (container, game) = new EngineRegistry().Add(new ZVisionEngineProvider()).DetectAt(path)
            .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
            .Single(f => f.Game.GameId == "znemesis");
        var engine = new ZVisionEngine(new HeadlessHost(), container, game);
        engine.Initialize();

        // the region lines, with the location whose script has them (the world and room ones in cm70)
        var regex = new System.Text.RegularExpressions.Regex(@"background:region:(\d+)\((.*)\)");
        var found = new List<(string Location, int Slot, string Arguments)>();
        foreach (var name in engine.Files.EnumerateFiles().Select(f => f.Name).Where(n => n.EndsWith(".scr", StringComparison.OrdinalIgnoreCase)).Distinct())
        {
            var text = System.Text.Encoding.Latin1.GetString(engine.Files.ReadAllBytes(name));
            foreach (System.Text.RegularExpressions.Match match in regex.Matches(text))
            {
                var location = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
                found.Add((location.Length == 4 ? location : "cm70", int.Parse(match.Groups[1].Value), match.Groups[2].Value));
            }
        }

        Assert.True(found.Count >= 30, $"{found.Count} region actions");
        var kinds = new HashSet<Type>();
        foreach (var group in found.GroupBy(f => f.Location))
        {
            var l = group.Key;
            engine.ScriptManager.ChangeLocation(new Location(l[0], l[1], l[2], l[3]));
            for (int i = 0; i < 3; i++)
            {
                engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60));
            }

            foreach (var (_, slot, arguments) in group)
            {
                var action = new ActionRegion(engine, slot, arguments);
                action.Execute();
                var effect = Assert.IsType<RegionEffect>(engine.ScriptManager.GetSideFX((uint)slot)).Effect;
                Assert.NotNull(effect);
                kinds.Add(effect.GetType());

                // each light's point is in its background, a panorama's read the other way round
                Assert.True(effect is not LightEffect light || light.HasMap, $"{l} {slot}: {arguments}");
                var source = effect.IsPort
                    ? engine.RenderManager.BackgroundImageSurface.SubArea(effect.Region)
                    : new Surface555(effect.Region.Width, effect.Region.Height);
                for (int i = 0; i < 3; i++)
                {
                    effect.Update();
                    effect.Draw(source);
                }
            }

            // and through the view
            engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60));
            foreach (var (_, slot, _) in group)
            {
                engine.ScriptManager.KillSideFx((uint)slot);
            }
        }

        Assert.Equal([typeof(FogEffect), typeof(LightEffect), typeof(WaveEffect)], kinds.OrderBy(t => t.Name));
    }
}
