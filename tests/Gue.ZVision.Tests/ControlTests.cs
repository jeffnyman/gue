using System.Buffers.Binary;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;
using Gue.ZVision.Scripting.Controls;
using Gue.ZVision.Video;

namespace Gue.ZVision.Tests;

/// <summary>The animations the controls play, and the controls in the real games. The real-data tests skip without the data.</summary>
public class ControlTests
{
    private uint _now;

    /// <summary>An RLF animation of 2x2 frames, each frame's type and data given, 67 ms a frame.</summary>
    private static byte[] Rlf(params (string Type, byte[] Data)[] frames)
    {
        var bytes = new List<byte>();
        void U32(uint value) => bytes.AddRange(BitConverter.GetBytes(value));
        void Tag(string tag) => bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(tag));

        Tag("FELR");
        bytes.AddRange(new byte[12]);
        U32((uint)frames.Length);
        bytes.AddRange(new byte[136]);
        U32(2);
        U32(2);
        bytes.AddRange(new byte[12]);
        U32(670);
        foreach (var (type, data) in frames)
        {
            Tag("MARF");
            U32((uint)(28 + data.Length));
            bytes.AddRange(new byte[8]);
            Tag(type);
            U32(28);
            bytes.AddRange(new byte[4]);
            bytes.AddRange(data);
        }

        return [.. bytes];
    }

    // a whole frame of 0x1234; then one changing the second pixel to 0x5678; then a whole one of 0x0001
    private static readonly byte[] ThreeFrames = Rlf(("ELRH", [0x02, 0x34, 0x12]), ("ELHD", [0x00, 0xFF, 0x78, 0x56]), ("ELRH", [0x02, 0x01, 0x00]));

    [Fact]
    public void RlfFramesAreWholeOrChangesAndSeekFromTheNearestWholeOne()
    {
        var rlf = new RlfDecoder(() => _now);
        Assert.True(rlf.Load(ThreeFrames));
        Assert.Equal((2, 2, 3), (rlf.Width, rlf.Height, rlf.FrameCount));

        Assert.Equal(new ushort[] { 0x1234, 0x1234, 0x1234, 0x1234 }, rlf.DecodeNextFrame()!.Data);
        Assert.Equal(new ushort[] { 0x1234, 0x5678, 0x1234, 0x1234 }, rlf.DecodeNextFrame()!.Data);
        Assert.Equal(new ushort[] { 1, 1, 1, 1 }, rlf.DecodeNextFrame()!.Data);

        // back to the change frame: from the whole frame before it
        Assert.True(rlf.SeekToFrame(1));
        Assert.Equal(0, rlf.CurFrame);
        Assert.Equal(new ushort[] { 0x1234, 0x5678, 0x1234, 0x1234 }, rlf.DecodeNextFrame()!.Data);
        Assert.False(rlf.Load([.. "RIFF"u8]));
    }

    [Fact]
    public void FramesComeOnTimeAndPlayStopsAtTheEndFrame()
    {
        var rlf = new RlfDecoder(() => _now);
        rlf.Load(ThreeFrames);
        _now = 1000;
        rlf.Start();
        rlf.SeekToFrame(0);
        rlf.SetEndFrame(1);

        // the first frame at once, the next 67 ms later
        Assert.True(rlf.NeedsUpdate);
        rlf.DecodeNextFrame();
        _now += 66;
        Assert.False(rlf.NeedsUpdate);
        Assert.False(rlf.EndOfVideo);
        _now += 1;
        Assert.True(rlf.NeedsUpdate);
        rlf.DecodeNextFrame();

        // frame 1 is the end frame: the video is over though a frame is left
        Assert.True(rlf.EndOfVideo);
        Assert.False(rlf.NeedsUpdate);

        // stopped, the end frame no longer ends it
        rlf.Stop();
        Assert.False(rlf.EndOfVideo);
    }

    private sealed class Game
    {
        public Game(string path, string gameId)
        {
            var (container, game) = new EngineRegistry().Add(new ZVisionEngineProvider()).DetectAt(path)
                .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
                .Single(f => f.Game.GameId == gameId);
            Host = new HeadlessHost(Log);
            Engine = new ZVisionEngine(Host, container, game);
            Engine.Initialize();
        }

        public ScriptTests.ListLog Log { get; } = new();

        public HeadlessHost Host { get; }

        public ZVisionEngine Engine { get; }

        public ScriptManager Scripts => Engine.ScriptManager;

        public void Play(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Assert.True(Engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60)).Continue);
            }
        }

        public void GoTo(string location)
        {
            Play(30);
            Scripts.ChangeLocation(new Location(location[0], location[1], location[2], location[3]));
            Play(10);
            Assert.Equal(location, Scripts.CurrentLocation.ToString());
        }

        /// <summary>A point of a flat background image as a point on the screen.</summary>
        public (int X, int Y) Screen(int x, int y) => (Engine.RenderManager.WorkingArea.Left + x, Engine.RenderManager.WorkingArea.Top + y);

        public void Mouse(InputEventType type, (int X, int Y) point)
        {
            Host.Input.Push(type switch
            {
                InputEventType.MouseDown => InputEvent.MouseDown(MouseButton.Left, point.X, point.Y),
                InputEventType.MouseUp => InputEvent.MouseUp(MouseButton.Left, point.X, point.Y),
                _ => InputEvent.MouseMove(point.X, point.Y),
            });
            Play(1);
        }
    }

    [Fact]
    public void NemesisKnockerIsDraggedUpAndFallsBack()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // te2e's door knocker: a lever of 11 frames, each a hotspot a few pixels further up
        var game = new Game(path, "znemesis");
        game.GoTo("te2e");
        var knocker = Assert.IsType<LeverControl>(game.Scripts.GetControl(624));
        Assert.Equal(0, knocker.CurrentFrame);
        var hotspot = knocker.Hotspot(0);
        var grip = (X: (hotspot.Left + hotspot.Right) / 2, Y: (hotspot.Top + hotspot.Bottom) / 2);

        // over it, the hand; pressed and pulled up, a frame a move
        game.Mouse(InputEventType.MouseMove, game.Screen(grip.X, grip.Y));
        Assert.Equal(CursorManager.GetCursorId("handpt"), game.Engine.CursorManager.CurrentCursorId);
        game.Mouse(InputEventType.MouseDown, game.Screen(grip.X, grip.Y));
        for (int dy = 10; dy <= 40; dy += 10)
        {
            game.Mouse(InputEventType.MouseMove, game.Screen(grip.X, grip.Y - dy));
        }

        Assert.True(knocker.CurrentFrame >= 3);
        Assert.Equal(knocker.CurrentFrame, game.Scripts.GetStateValue(624));

        // let go, it runs back along its route a frame every 60 ms, to frame 0
        game.Mouse(InputEventType.MouseUp, game.Screen(grip.X, grip.Y - 40));
        game.Play(60);
        Assert.Equal(0, knocker.CurrentFrame);
        Assert.Equal(0, game.Scripts.GetStateValue(624));
    }

    [Fact]
    public void NemesisSafeDialTurnsToTheNumberClicked()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // ac4g's safe: 40 numbers round a ring from radius 36 to 53 about (250, 158)
        var game = new Game(path, "znemesis");
        game.GoTo("ac4g");
        Assert.IsType<SafeControl>(game.Scripts.GetControl(6643));
        game.Play(30);
        int start = game.Scripts.GetStateValue(6643);

        // a click on the ring above the centre turns the dial 30 numbers on (the number at the
        // top is 30 past the pointer's), and when its animation reaches the frame the key is the
        // new number
        var top = game.Screen(250, 158 - 45);
        game.Mouse(InputEventType.MouseMove, top);
        Assert.Equal(CursorIndex.Active, game.Engine.CursorManager.CurrentCursorId);
        game.Mouse(InputEventType.MouseDown, top);
        game.Mouse(InputEventType.MouseUp, top);
        Assert.Equal(start, game.Scripts.GetStateValue(6643));
        game.Play(240);
        Assert.Equal((start + 30) % 40, game.Scripts.GetStateValue(6643));

        // and again
        game.Mouse(InputEventType.MouseDown, top);
        game.Mouse(InputEventType.MouseUp, top);
        game.Play(240);
        Assert.Equal((start + 60) % 40, game.Scripts.GetStateValue(6643));

        // inside the inner radius is not the dial
        game.Mouse(InputEventType.MouseMove, game.Screen(250, 158));
        Assert.NotEqual(CursorIndex.Active, game.Engine.CursorManager.CurrentCursorId);
    }

    [Fact]
    public void AnRlfAnimationPlaysOntoTheBackgroundThenEnds()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // the knocker's 11 frames played once into the top left of te2e (a flat view)
        var game = new Game(path, "znemesis");
        game.GoTo("te2e");
        var corner = ZRect.At(0, 0, 144, 228);
        var before = game.Engine.RenderManager.BackgroundImageSurface.SubArea(corner).Clone();
        var animation = new Scripting.Effects.AnimationEffect(game.Engine, 900, "te2ea21c.rlf", -1, 0);
        animation.AddPlayNode(901, 0, 0, 143, 227, 0, 10, 1);
        game.Scripts.AddSideFX(animation);

        game.Play(2);
        Assert.Equal(1, game.Scripts.GetStateValue(901));
        Assert.NotEqual(before.Data, game.Engine.RenderManager.BackgroundImageSurface.SubArea(corner).Clone().Data);

        game.Play(300);
        Assert.Equal(2, game.Scripts.GetStateValue(901));
        Assert.DoesNotContain(animation, game.Scripts.SideEffects);
    }

    [Fact]
    public void GrandInquisitorInventoryBoxTakesAnItemAndGivesItBack()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } path)
        {
            return;
        }

        // gjib, the inventory boxes: slot 151 (54,21 to 117,84) takes items 67 to 71 and others
        var game = new Game(path, "zgi");
        game.GoTo("gjib");
        Assert.IsType<SlotControl>(game.Scripts.GetControl(151));
        game.Scripts.InventoryAdd(67);
        Assert.Equal(67, game.Scripts.GetStateValue(StateKey.InventoryItem));
        var slot = game.Screen(80, 50);
        var background = game.Engine.RenderManager.BackgroundImageSurface;
        var empty = background.SubArea(new ZRect(54, 21, 117, 84)).Clone();

        // clicked with the item (the hand cursor shown as the item's): it goes into the box, which shows its picture
        game.Mouse(InputEventType.MouseMove, slot);
        Assert.Equal(CursorIndex.ItemAct, game.Engine.CursorManager.CurrentCursorId);
        game.Mouse(InputEventType.MouseDown, slot);
        game.Mouse(InputEventType.MouseUp, slot);
        game.Play(2);
        Assert.Equal(67, game.Scripts.GetStateValue(151));
        Assert.Equal(0, game.Scripts.GetStateValue(StateKey.InventoryItem));
        Assert.NotEqual(empty.Data, background.SubArea(new ZRect(54, 21, 117, 84)).Clone().Data);

        // clicked with nothing: back in hand, and the box as it was
        game.Mouse(InputEventType.MouseDown, slot);
        game.Mouse(InputEventType.MouseUp, slot);
        game.Play(2);
        Assert.Equal(0, game.Scripts.GetStateValue(151));
        Assert.Equal(67, game.Scripts.GetStateValue(StateKey.InventoryItem));
        Assert.Equal(empty.Data, background.SubArea(new ZRect(54, 21, 117, 84)).Clone().Data);
    }

    [Fact]
    public void TheDistortEffectSwingsTheViewAndPutsItBack()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.GoTo("ta30");
        var table = game.Engine.RenderManager.RenderTable;
        var (angle, scale) = (table.Angle, table.Linscale);

        // speed 15: (5 - 2) frames out and back, a frame a 60th of a second
        var distort = new Scripting.Effects.DistortEffect(game.Engine, 950, 15, 20.0f, 40.0f, 0.5f, 0.8f);
        game.Scripts.AddSideFX(distort);
        Assert.Equal(1, game.Scripts.GetStateValue(950));
        var seen = new HashSet<float>();
        for (int i = 0; i < 12; i++)
        {
            game.Play(1);
            seen.Add(table.Angle);
        }

        Assert.InRange(seen.Min(), 20.0f, 40.0f);
        Assert.True(seen.Count > 2);

        // killed, the view is as it was
        game.Scripts.KillSideFx(950);
        game.Play(1);
        Assert.Equal(angle, table.Angle, 3);
        Assert.Equal(scale, table.Linscale);
    }

    [Fact]
    public void NemesisLeverAnimationsAreTheirFramesSize()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // the knocker's frames are a pixel larger each way than the rectangle the .lev puts them
        // in (200,88 to 343,315), which ScummVM scales them down to
        var game = new Game(path, "znemesis");
        var knocker = game.Engine.LoadAnimation("te2ea21c.rlf");
        Assert.IsType<RlfDecoder>(knocker);
        Assert.Equal((144, 228), (knocker.Width, knocker.Height));
        Assert.True(knocker.FrameCount >= 11);
        Assert.NotNull(knocker.DecodeNextFrame());

        // an AVI's frames are counted and timed, without pictures until stage Z5
        var safe = game.Engine.LoadAnimation("ac4ga11c.avi");
        Assert.IsType<AviDecoder>(safe);
        Assert.True(safe.FrameCount >= 40);
        Assert.Null(safe.DecodeNextFrame());
        Assert.Equal(0, safe.CurFrame);
    }
}
