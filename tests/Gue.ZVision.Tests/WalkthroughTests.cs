using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;
using Gue.ZVision.Scripting.Controls;
using Gue.ZVision.Scripting.Effects;

namespace Gue.ZVision.Tests;

/// <summary>
/// Plays the games headless as a player would, from the title screen: walking from place to
/// place by clicking the exits the scripts give, turning with the arrow keys until each is in
/// view, picking things up, using the menus, saving and restoring. A regression test for the
/// whole engine. Skipped without the game data.
/// </summary>
public class WalkthroughTests
{
    /// <summary>A game played through the host's input a tick at a time.</summary>
    private sealed class Walker
    {
        private const int TickLimit = 60 * 30;

        public Walker(string path, string gameId)
        {
            var (container, game) = new EngineRegistry().Add(new ZVisionEngineProvider()).DetectAt(path)
                .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
                .Single(f => f.Game.GameId == gameId);
            Host = new HeadlessHost(Log);
            Engine = new ZVisionEngine(Host, container, game)
            {
                LocationTrace = location => Route.Add(location.ToString()),
            };
            Engine.Initialize();
        }

        public HeadlessHost Host { get; }

        public ScriptTests.ListLog Log { get; } = new();

        public ZVisionEngine Engine { get; }

        public ScriptManager Scripts => Engine.ScriptManager;

        /// <summary>Every location reached, in order.</summary>
        public List<string> Route { get; } = [];

        public string Location => Scripts.CurrentLocation.ToString();

        public int Ticks { get; private set; }

        public void Play(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Assert.True(Engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60)).Continue, $"The game stopped at {Location}.");
                Ticks++;
            }
        }

        /// <summary>Plays, skipping videos with Space, until the condition holds.</summary>
        public void PlayUntil(Func<bool> condition, string what)
        {
            for (int i = 0; i < TickLimit && !condition(); i++)
            {
                if (Engine.VideoIsPlaying && i % 10 == 0)
                {
                    Key(Gue.Core.Input.Key.Space);
                }

                Play(1);
            }

            Assert.True(condition(), $"{what} did not happen; at {Location}.");
        }

        /// <summary>
        /// The exit to the location clicked, and the move to it waited for; to
        /// <paramref name="arrival"/> when the location sends the player straight on.
        /// </summary>
        public void Go(string target, string? arrival = null)
        {
            var toggle = ExitTo(target);
            Use(toggle.Key);
            arrival ??= target;
            PlayUntil(() => Location == arrival, $"Going from {Location} to {arrival}");
            Play(10);
        }

        /// <summary>Plays until the scripts enable the control.</summary>
        public void WaitForEnabled(uint control)
            => PlayUntil(() => Scripts.GetControl(control) is not null && (Scripts.GetStateFlag(control) & PuzzleFlags.Disabled) == 0, $"Control {control} enabled at {Location}");

        /// <summary>
        /// A push toggle clicked: the view turned with the arrow keys until its hotspot is in
        /// view, the mouse moved onto it (where the cursor shows it can be clicked), and the
        /// button pressed and let go.
        /// </summary>
        public void Use(uint control)
        {
            var toggle = Assert.IsType<PushToggleControl>(Scripts.GetControl(control));
            var hotspot = toggle.Hotspots[0];
            var point = PointOn(hotspot, toggle);
            if (point is null)
            {
                point = Turn(hotspot, toggle);
            }

            Mouse(InputEvent.MouseMove(point.Value.X, point.Value.Y));
            Assert.True(CursorIndex.Idle != Engine.CursorManager.CurrentCursorId, $"The cursor did not change over control {control} at {Location}, {point}.");
            Mouse(InputEvent.MouseDown(MouseButton.Left, point.Value.X, point.Value.Y));
            Mouse(InputEvent.MouseUp(MouseButton.Left, point.Value.X, point.Value.Y));
            Play(5);
        }

        public void Key(Key key, KeyModifiers modifiers = KeyModifiers.None, char ascii = default)
        {
            Host.Input.Push(InputEvent.KeyDown(key, modifiers, ascii));
            Host.Input.Push(InputEvent.KeyUp(key, modifiers, ascii));
            Play(2);
        }

        public void Type(string text)
        {
            foreach (char c in text)
            {
                Key(c == ' ' ? Gue.Core.Input.Key.Space : Gue.Core.Input.Key.A + (char.ToUpperInvariant(c) - 'A'), ascii: c);
            }
        }

        public void Mouse(InputEvent e)
        {
            Host.Input.Push(e);
            Play(1);
        }

        /// <summary>Clicks a point of the screen, the mouse moved there first.</summary>
        public void Click(int x, int y)
        {
            Mouse(InputEvent.MouseMove(x, y));
            Mouse(InputEvent.MouseDown(MouseButton.Left, x, y));
            Mouse(InputEvent.MouseUp(MouseButton.Left, x, y));
            Play(5);
        }

        /// <summary>
        /// A lever dragged to the frame and let go: pressed on its hotspot, then, frame by frame
        /// along the lever's own paths (the shortest way to the frame), the mouse moved the way
        /// and as far as each path goes from where the lever is held, as a hand dragging it would.
        /// </summary>
        public void DragLever(uint control, int frame)
        {
            var lever = Assert.IsType<LeverControl>(Scripts.GetControl(control));
            var area = Engine.RenderManager.WorkingArea;
            var start = lever.Hotspot(lever.CurrentFrame);
            var grip = (X: start.Width / 2, Y: start.Height / 2);
            (int X, int Y) Held(int f) => (area.Left + lever.Hotspot(f).Left + grip.X, area.Top + lever.Hotspot(f).Top + grip.Y);
            var (x, y) = Held(lever.CurrentFrame);
            Mouse(InputEvent.MouseMove(x, y));
            Assert.NotEqual(CursorIndex.Idle, Engine.CursorManager.CurrentCursorId);
            Mouse(InputEvent.MouseDown(MouseButton.Left, x, y));
            Play(2);

            // the frames on the way, by the lever's paths
            var previous = new Dictionary<int, int> { [lever.CurrentFrame] = -1 };
            var queue = new Queue<int>([lever.CurrentFrame]);
            while (queue.Count > 0 && !previous.ContainsKey(frame))
            {
                int f = queue.Dequeue();
                foreach (var path in lever.Paths(f).Where(p => p.ToFrame >= 0 && p.ToFrame < lever.FrameCount && !previous.ContainsKey(p.ToFrame)))
                {
                    previous[path.ToFrame] = f;
                    queue.Enqueue(path.ToFrame);
                }
            }

            Assert.True(previous.ContainsKey(frame), $"Lever {control} has no way to frame {frame}.");
            var way = new List<int>();
            for (int f = frame; f != lever.CurrentFrame; f = previous[f])
            {
                way.Insert(0, f);
            }

            foreach (int next in way)
            {
                var path = lever.Paths(lever.CurrentFrame).First(p => p.ToFrame == next);
                var held = Held(lever.CurrentFrame);
                float length = Math.Max(path.Distance, 2);
                (x, y) = (held.X + (int)MathF.Round(path.DirectionX * length), held.Y + (int)MathF.Round(path.DirectionY * length));
                Mouse(InputEvent.MouseMove(x, y));
                Assert.True(lever.CurrentFrame == next, $"Lever {control} did not go to frame {next} (at {lever.CurrentFrame}).");
            }

            Mouse(InputEvent.MouseUp(MouseButton.Left, x, y));
            Play(5);
        }

        /// <summary>A fist's finger clicked, where it is now, up or down.</summary>
        public void ClickFinger(uint control, int finger)
        {
            var fist = Assert.IsType<FistControl>(Scripts.GetControl(control));
            var box = fist.FingerHotspots(finger)[0];
            var area = Engine.RenderManager.WorkingArea;
            uint before = fist.Status;
            Click(area.Left + (box.Left + box.Right) / 2, area.Top + (box.Top + box.Bottom) / 2);
            Assert.True(fist.Status == (before ^ (1u << finger)), $"Finger {finger} of fist {control} did not move (status {fist.Status}).");
            Play(60);
        }

        /// <summary>The push toggle whose puzzle goes to the location, with the puzzle's other criteria met now.</summary>
        private PushToggleControl ExitTo(string target)
        {
            foreach (var puzzle in Scripts.AllPuzzles)
            {
                if (!puzzle.ResultActions.OfType<ActionChangeLocation>().Any(a => a.Location.Is(target)))
                {
                    continue;
                }

                foreach (var criteria in puzzle.CriteriaList)
                {
                    var toggles = criteria.Select(e => Scripts.GetControl(e.Key)).OfType<PushToggleControl>().ToList();
                    if (toggles.Count == 1 && criteria.Where(e => e.Key != toggles[0].Key).All(Holds) && (Scripts.GetStateFlag(toggles[0].Key) & PuzzleFlags.Disabled) == 0)
                    {
                        return toggles[0];
                    }
                }
            }

            var candidates = Scripts.AllPuzzles.Where(p => p.ResultActions.OfType<ActionChangeLocation>().Any(a => a.Location.Is(target)))
                .SelectMany(p => p.CriteriaList.SelectMany(c => c))
                .Select(e => $"[{e.Key}]={Scripts.GetStateValue(e.Key)} flags {Scripts.GetStateFlag(e.Key)} {Scripts.GetControl(e.Key)?.GetType().Name} {e.Operator} {e.Argument}");
            var exits = Scripts.AllPuzzles.SelectMany(p => p.ResultActions.OfType<ActionChangeLocation>()).Select(a => a.Location.ToString()).Distinct();
            throw new Xunit.Sdk.XunitException($"No exit from {Location} to {target}: {string.Join("; ", candidates)}; the exits: {string.Join(", ", exits)}");
        }

        private bool Holds(CriteriaEntry e)
        {
            int value = Scripts.GetStateValue(e.Key);
            int argument = e.ArgumentIsAKey ? Scripts.GetStateValue(e.Argument) : (int)e.Argument;
            return e.Operator switch
            {
                CriteriaOperator.EqualTo => value == argument,
                CriteriaOperator.NotEqualTo => value != argument,
                CriteriaOperator.GreaterThan => value > argument,
                CriteriaOperator.LessThan => value < argument,
                _ => false,
            };
        }

        /// <summary>
        /// A point of the working window, away from the edges that turn the view, that shows the
        /// hotspot and none of the other push toggles' enabled ones; the one nearest its middle.
        /// </summary>
        private (int X, int Y)? PointOn(ZRect hotspot, PushToggleControl? toggle = null)
        {
            var others = Scripts.ActiveControls.OfType<PushToggleControl>()
                .Where(c => c != toggle && (Scripts.GetStateFlag(c.Key) & PuzzleFlags.Disabled) == 0)
                .SelectMany(c => c.Hotspots).ToList();
            var area = Engine.RenderManager.WorkingArea;
            var state = Engine.RenderManager.RenderTable.State;
            int marginX = state == RenderState.Panorama ? 64 : 2, marginY = state == RenderState.Tilt ? 64 : 2;
            (int X, int Y)? best = null;
            long bestDistance = long.MaxValue;
            int cx = (hotspot.Left + hotspot.Right) / 2, cy = (hotspot.Top + hotspot.Bottom) / 2;
            for (int y = area.Top + marginY; y < area.Bottom - marginY; y += 4)
            {
                for (int x = area.Left + marginX; x < area.Right - marginX; x += 4)
                {
                    var (ix, iy) = Engine.RenderManager.ScreenSpaceToImageSpace(x, y);
                    if (hotspot.Contains(ix, iy) && !others.Any(o => o.Contains(ix, iy)))
                    {
                        long distance = (long)(ix - cx) * (ix - cx) + (long)(iy - cy) * (iy - cy);
                        if (distance < bestDistance)
                        {
                            (best, bestDistance) = ((x, y), distance);
                        }
                    }
                }
            }

            return best;
        }

        /// <summary>Holds an arrow key until the hotspot is in view: right in a panorama, up or down in a tilt.</summary>
        private (int X, int Y) Turn(ZRect hotspot, PushToggleControl toggle)
        {
            var state = Engine.RenderManager.RenderTable.State;
            Assert.True(state is RenderState.Panorama or RenderState.Tilt, $"The hotspot {hotspot} is not in view at {Location}, and the view does not turn.");
            Key key = Gue.Core.Input.Key.Right;
            if (state == RenderState.Tilt)
            {
                var area = Engine.RenderManager.WorkingArea;
                int middle = Engine.RenderManager.ScreenSpaceToImageSpace((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2).Y;
                key = (hotspot.Top + hotspot.Bottom) / 2 > middle ? Gue.Core.Input.Key.Down : Gue.Core.Input.Key.Up;
            }

            Host.Input.Push(InputEvent.KeyDown(key));
            (int X, int Y)? point = null;
            for (int i = 0; i < TickLimit && point is null; i++)
            {
                Play(1);
                point = PointOn(hotspot, toggle);
            }

            Host.Input.Push(InputEvent.KeyUp(key));
            Play(2);
            point = PointOn(hotspot, toggle);
            Assert.True(point is not null, $"The hotspot {hotspot} did not come into view at {Location}.");
            return point.Value;
        }
    }

    /// <summary>Saves on the game's save screen in the first empty slot, and waits to be back.</summary>
    private static void Save(Walker walker, string name)
    {
        string from = walker.Location;
        var slot = walker.Scripts.ActiveControls.OfType<InputControl>().First(i => i.Text.Length == 0);
        var rect = slot.TextRectangle;
        var area = walker.Engine.RenderManager.WorkingArea;
        walker.Click(area.Left + rect.Left + 4, area.Top + rect.Top + 4);
        walker.Type(name);
        walker.Key(Key.Return);
        Assert.Equal(walker.Engine.StringManager.GetTextLine(Text.StringManager.Saved), walker.Engine.SubtitleManager.ShownText);
        walker.PlayUntil(() => !walker.Location.StartsWith("gj", StringComparison.Ordinal), $"Leaving the save screen {from}");
        walker.Play(10);
    }

    /// <summary>Ctrl+R, then the save of that name clicked on the restore screen.</summary>
    private static void Restore(Walker walker, string name)
    {
        walker.Key(Key.R, KeyModifiers.Ctrl);
        walker.PlayUntil(() => walker.Scripts.ActiveControls.OfType<SaveControl>().Any(), "The restore screen");
        walker.Play(5);
        var slot = Assert.Single(walker.Scripts.ActiveControls.OfType<InputControl>(), i => i.Text == name);
        var rect = slot.TextRectangle;
        var area = walker.Engine.RenderManager.WorkingArea;
        walker.Click(area.Left + rect.Left + 4, area.Top + rect.Top + 4);
        walker.PlayUntil(() => !walker.Location.StartsWith("gj", StringComparison.Ordinal), "Restoring");
        walker.Play(20);
    }

    [Fact]
    public void NemesisRoundTheTempleAndItsCorridors()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // the title video, then New Game, its video skipped: the Temple of Agrippa
        var walker = new Walker(path, "znemesis");
        walker.PlayUntil(() => walker.Scripts.GetControl(23167) is not null && !walker.Engine.VideoIsPlaying, "The title screen");
        walker.Play(10);
        walker.Use(23167);
        walker.PlayUntil(() => walker.Location == "ta30", "New Game");
        walker.Play(10);

        // the altar close up: clicked, it plays its animation and sound and is done with, and back
        walker.Go("ta3e");
        walker.Use(375);
        walker.PlayUntil(() => (walker.Scripts.GetStateFlag(375) & PuzzleFlags.Disabled) != 0, "The altar's puzzle");
        walker.Play(60 * 8);
        walker.Go("ta30");

        // round the temple and along the corridors
        foreach (string place in new[] { "ta20", "ta70", "tc10", "tc20", "tc30", "tb10" })
        {
            walker.Go(place);
        }

        // saved from the menu bar's Save button
        walker.Mouse(InputEvent.MouseMove(320, 1));
        walker.Play(40);
        Assert.Equal(2, walker.Scripts.GetStateValue(StateKey.MenuState));
        walker.Click(64 + 60, 16);
        walker.PlayUntil(() => walker.Scripts.ActiveControls.OfType<SaveControl>().Any(), "The save screen");
        walker.Play(5);
        Save(walker, "Corridor");
        Assert.Equal("tb10", walker.Location);

        // the mural room: clicked, it plays a video and opens the way on
        walker.Go("tb2f");
        walker.Use(443);
        walker.PlayUntil(() => walker.Engine.VideosPlayed.Contains("tb2fa11c.avi") && !walker.Engine.VideoIsPlaying, "The mural's video");
        Assert.Equal(1, walker.Scripts.GetStateValue(444));
        walker.Play(10);
        foreach (string place in new[] { "tb2g", "tb2h", "tb2g", "tb2f" })
        {
            walker.Go(place);
        }

        // restored: back in the corridor, before the video
        Restore(walker, "Corridor");
        Assert.Equal("tb10", walker.Location);
        Assert.Equal(0, walker.Scripts.GetStateValue(444));

        // on to the sun room and its tilting view
        foreach (string place in new[] { "tc30", "tc40", "tc50", "te10", "te70", "te20", "te2f" })
        {
            walker.Go(place);
        }

        Assert.Equal(RenderState.Tilt, walker.Engine.RenderManager.RenderTable.State);
        walker.Go("te20");

        // the door's knocker, lifted to the top and let go: the door opens, in a video, onto te30
        walker.Go("te2e");
        walker.DragLever(624, 10);
        walker.PlayUntil(() => walker.Engine.VideosPlayed.Contains("te2aa11c.avi"), "The knock");
        walker.PlayUntil(() => walker.Location == "te30", "Through the door");
        walker.Play(10);
        Assert.Equal(1, walker.Scripts.GetStateValue(629));

        // on to the monastery's map table, whose four maps are turned so that the way through
        // them opens: the first map to its first position, the second and third to their
        // second, the fourth to its first, each turn an animation
        foreach (string place in new[] { "te40", "tm30", "tm4a" })
        {
            walker.Go(place);
        }

        void TurnTheMaps()
        {
            foreach (var (turn, next) in new (uint, uint)[] { (1415, 1432), (1432, 1447), (1447, 1458), (1458, 1473) })
            {
                walker.WaitForEnabled(turn);
                walker.Use(turn);
                walker.WaitForEnabled(next);
            }
        }

        TurnTheMaps();

        foreach (string place in new[] { "tm50", "tm70", "tm7e" })
        {
            walker.Go(place);
        }

        walker.DragLever(1544, 44);
        walker.PlayUntil(() => walker.Engine.VideosPlayed.Contains("tm7ea21c.avi") && !walker.Engine.VideoIsPlaying, "The mandala");
        Assert.Equal(1, walker.Scripts.GetStateValue(1550));
        walker.Go("tp1a");
        walker.Go("tp20");

        // the vault's sundial wants its blade: back round the monastery and the forest to tq4e,
        // where it is taken, and back
        foreach (string place in new[] { "tp1c", "tm70", "tm50", "tm4c", "tm30", "tm20", "tm10", "tf20", "tf30", "tq10", "tq40", "tq4e" })
        {
            walker.Go(place);
        }

        walker.WaitForEnabled(1653);
        walker.Use(1653);
        walker.Play(10);
        Assert.Equal(1, walker.Scripts.GetStateValue(StateKey.InventoryItem));
        foreach (string place in new[] { "tq40", "tq10", "tf30", "tf20", "tm10", "tm20", "tm30", "tm4a" })
        {
            walker.Go(place);
        }

        // the map table has set itself back, so is solved again
        TurnTheMaps();
        foreach (string place in new[] { "tm50", "tm70", "tp1a", "tp20", "tp2e" })
        {
            walker.Go(place);
        }

        // the blade put in the sundial, which is turned to the fire symbol: a video, and the way
        // on opens
        walker.Use(1590);
        walker.WaitForEnabled(1580);
        walker.DragLever(1580, 11);
        walker.PlayUntil(() => walker.Engine.VideosPlayed.Contains("tp2eav1c.avi") && !walker.Engine.VideoIsPlaying, "The sundial");
        walker.Play(10);
        foreach (string place in new[] { "tp6a", "tr10" })
        {
            walker.Go(place);
        }

        // something to take at tr10, the first thing in the hand since the blade
        walker.Use(1676);
        walker.Play(10);
        Assert.Equal(4, walker.Scripts.GetStateValue(StateKey.InventoryItem));

        // round to the dome, where two stone fists each have a finger lowered: the left's first,
        // the right's second; a video, and the way on opens
        foreach (string place in new[] { "tp6c", "tp20", "tp1c", "tm70", "tm50", "tm4c", "tm30", "te40", "te50", "tf10", "tf70", "tf40", "tg10", "th10", "th20", "thb0", "thk0", "td10", "td60", "td90", "td9e" })
        {
            walker.Go(place);
        }

        walker.ClickFinger(563, 0);
        walker.ClickFinger(564, 1);
        walker.PlayUntil(() => walker.Engine.VideosPlayed.Contains("td9eaz1c.avi") && !walker.Engine.VideoIsPlaying, "The fists");
        walker.Play(10);
        walker.Go("tv30");
        Assert.DoesNotContain(walker.Log.Lines, l => l.StartsWith("Warning", StringComparison.Ordinal) || l.StartsWith("Error", StringComparison.Ordinal));
        Assert.Equal(
            ["gary", "gjg0", "ta30", "ta3e", "ta30", "ta20", "ta70", "tc10", "tc20", "tc30", "tb10"],
            walker.Route.Take(11));
        Assert.Equal(["tc30", "tc40", "tc50", "te10", "te70", "te20", "te2f", "te20", "te2e"], walker.Route.SkipWhile(l => l != "tc30").Skip(1).SkipWhile(l => l != "tc30").Take(9));
        Assert.Equal(
            ["te2e", "te30", "te40", "tm30", "tm4a", "tm50", "tm70", "tm7e", "tp1a", "tp20", "tp1c", "tm70", "tm50", "tm4c", "tm30", "tm20", "tm10", "tf20", "tf30", "tq10",
             "tq40", "tq4e", "tq40", "tq10", "tf30", "tf20", "tm10", "tm20", "tm30", "tm4a", "tm50", "tm70", "tp1a", "tp20", "tp2e", "tp6a", "tr10",
             "tp6c", "tp20", "tp1c", "tm70", "tm50", "tm4c", "tm30", "te40", "te50", "tf10", "tf70", "tf40", "tg10", "th10", "th20", "thb0", "thk0", "td10", "td60", "td90",
             "td9e", "tv30"],
            walker.Route.SkipWhile(l => l != "te2e"));
    }

    [Fact]
    public void GrandInquisitorRoundPortFoozle()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } path)
        {
            return;
        }

        // the logo, then New Game: the opening video, skipped, and Port Foozle
        var walker = new Walker(path, "zgi");
        walker.PlayUntil(() => walker.Scripts.GetControl(5815) is not null && !walker.Engine.VideoIsPlaying, "The title screen");
        walker.Play(10);
        walker.Use(5815);
        walker.PlayUntil(() => walker.Location == "ps10", "New Game");
        walker.Play(10);

        // to the shore and the speaker on the pole: a button changes the picture and plays a sound
        walker.Go("pe10");
        walker.Go("pe2j");
        walker.Use(19627);
        Assert.Contains(walker.Engine.RenderManager.PartialImages, p => p.FileName == "pe2jv221.tga");
        walker.Play(30);
        walker.Go("pe10");

        // the inventory bar slides out from the left, and back
        walker.Mouse(InputEvent.MouseMove(5, 5));
        walker.Play(40);
        Assert.True(walker.Engine.Menu.InMenu);
        walker.Mouse(InputEvent.MouseMove(320, 240));
        walker.Play(30);
        Assert.False(walker.Engine.Menu.InMenu);

        // saved with Ctrl+S
        walker.Key(Key.S, KeyModifiers.Ctrl);
        walker.PlayUntil(() => walker.Scripts.ActiveControls.OfType<SaveControl>().Any(), "The save screen");
        walker.Play(5);
        Save(walker, "Shore");
        Assert.Equal("pe10", walker.Location);

        // the store's door: knocked on, the knock's sound plays out and the door is answered
        walker.Go("pe1e");
        walker.Use(10441);
        walker.PlayUntil(() => walker.Location == "pe1h", "The door being answered");
        walker.PlayUntil(() => walker.Location == "pe1e", "Back at the door");
        walker.Go("pe10");

        // along the shore to the crane, somewhere new since the save, and across the square to the steps
        walker.Go("pe20");
        uint beenThere = Assert.Single(walker.Scripts.NodePuzzles, p => p.CriteriaList.Count == 0 && p.ResultActions.Count == 0).Key;
        Assert.Equal(1, walker.Scripts.GetStateValue(beenThere));
        foreach (string place in new[] { "pe10", "ps10", "ps20", "pc10" })
        {
            walker.Go(place);
        }

        // restored: back on the shore, never having been along it
        Restore(walker, "Shore");
        Assert.Equal("pe10", walker.Location);
        Assert.Equal(0, walker.Scripts.GetStateValue(beenThere));

        // the fish lady's stall, with the speaker turned up: while the radio plays she does not
        // see the mead and the rings taken
        walker.Go("pe2h");
        walker.PlayUntil(() => walker.Scripts.GetStateValue(10262) == 1 && walker.Scripts.GetStateValue(1013) != 5, "The radio");
        walker.Use(10551);
        walker.PlayUntil(() => walker.Scripts.GetStateValue(10419) == 1 || walker.Location == "gjde", "Taking the rings");
        Assert.Equal("pe2h", walker.Location);
        var inventory = Enumerable.Range(1, walker.Scripts.GetStateValue(StateKey.InvCntSlot)).Select(i => walker.Scripts.GetStateValue(StateKey.InvCntSlot + (uint)i)).ToList();
        Assert.Contains(3, inventory);
        Assert.Equal(3, walker.Scripts.GetStateValue(StateKey.InventoryItem));

        // the rings on the crane's hook, and the crane worked: up comes a crate
        foreach (string place in new[] { "pe10", "pe20", "pe2e" })
        {
            walker.Go(place);
        }

        walker.Use(15153);
        Assert.Equal(3, walker.Scripts.GetStateValue(15150));
        walker.Use(15147);
        walker.PlayUntil(() => walker.Scripts.GetStateValue(10421) == 1, "The crate found");
        walker.PlayUntil(() => !walker.Engine.VideoIsPlaying && walker.Location != "pe2e", "Leaving the crane");
        Assert.Equal("pe2f", walker.Location);
        Assert.Contains("pe2em061.avi", walker.Engine.VideosPlayed);

        // the lantern out of the crate, and back up the shore
        walker.Play(30);
        walker.Use(15187);
        walker.Play(10);
        Assert.Equal(4, walker.Scripts.GetStateValue(StateKey.InventoryItem));
        walker.Go("pe20");
        walker.Go("pe10");

        // Antharia Jack's door knocked on with the lantern in hand: he takes it and lets the
        // player into his shop
        walker.Go("pe1e");
        walker.Use(10441);
        walker.PlayUntil(() => walker.Location == "pp1f", "Let into the shop");
        walker.Play(30);

        // a cigar out of the box in the back room, which lights itself; Jack shows the player out
        walker.Go("pp1g");
        walker.WaitForEnabled(18186);
        walker.Use(18186);
        walker.PlayUntil(() => walker.Scripts.GetStateValue(StateKey.InventoryItem) == 1, "The cigar lit");
        walker.PlayUntil(() => walker.Location == "pe10", "Shown out");
        walker.Play(10);

        // the lit cigar used on the Inquisitor's doll by the well: it burns, the siren goes, and
        // the player, having said they want to go, is taken away from it
        foreach (string place in new[] { "pe30", "pe40", "pe50", "pe5e" })
        {
            walker.Go(place);
        }

        walker.Use(10726);
        walker.PlayUntil(() => walker.Scripts.GetStateValue(10277) == 1, "The doll alight");
        walker.Use(10730);
        Assert.Equal(1, walker.Scripts.GetStateValue(19737));
        walker.PlayUntil(() => walker.Location == "pe50", "Out when the siren starts");
        walker.Play(10);

        // down the well before the guards come: they take Jack instead
        walker.Go("pe5f");
        walker.Use(17179);
        walker.PlayUntil(() => walker.Scripts.GetStateValue(10789) == 1, "Jack arrested");
        walker.PlayUntil(() => walker.Location == "pe6e", "The bottom of the well");
        walker.Play(10);

        // with Jack gone, his magic lantern off the shop's table
        foreach (string place in new[] { "pe50", "pe40", "pe30", "pe10", "pe1e", "pp10", "pp1f" })
        {
            walker.Go(place);
        }

        walker.WaitForEnabled(10822);
        walker.Use(10822);
        walker.PlayUntil(() => walker.Scripts.GetStateValue(5221) == 1 && walker.Location == "gjiv", "The lantern close up");
        walker.Play(30);
        walker.Go("0000", "pp1f");
        foreach (string place in new[] { "pp10", "pe10" })
        {
            walker.Go(place);
        }

        // the noose off the gallows past the square's gate
        walker.Go("ps10");
        walker.Go("ps2e", "px10");
        walker.Go("px1h");
        walker.WaitForEnabled(10973);
        walker.Use(10973);
        walker.Play(10);
        Assert.Equal(83, walker.Scripts.GetStateValue(StateKey.InventoryItem));

        // back to the steps by the sign, where the noose is tied and climbed down, by the
        // lantern's light: a video, and underground
        walker.Go("px10");
        walker.Go("px1e", "ps10");
        foreach (string place in new[] { "ps20", "pc10", "pc1e" })
        {
            walker.Go(place);
        }

        walker.Use(10314);
        Assert.Equal(1, walker.Scripts.GetStateValue(10304));
        walker.WaitForEnabled(10313);
        walker.Use(10313);
        walker.PlayUntil(() => walker.Location == "uw1x", "Climbing down");
        Assert.Contains("pc1ea021.avi", walker.Engine.VideosPlayed);
        walker.PlayUntil(() => walker.Location == "uw10", "The cave");

        // the Dungeon Master speaks, Y'Gael appears (uw1h) and gives the spell book (gjiz), and
        // the cave's ways open
        walker.PlayUntil(() => walker.Scripts.GetStateValue(5222) == 1 && walker.Location == "uw10", "Y'Gael's visit");
        walker.WaitForEnabled(13928);
        walker.Play(10);

        // down the cave's side passage, where something lies to be picked up
        walker.Go("uw1k");
        walker.WaitForEnabled(13971);
        walker.Use(13971);
        walker.Play(30);
        Assert.Equal(20, walker.Scripts.GetStateValue(StateKey.InventoryItem));
        walker.Go("uw10");

        // the door at the cave's end, opened by a spell: the item put away, the spell book slid
        // out from the right of the menu bar, the fifth spell clicked (in the hand as item
        // 0xE4), and cast on the door
        walker.WaitForEnabled(13911);
        walker.Go("uw1f");
        Assert.Equal(1, walker.Scripts.GetStateValue(StateKey.Spell1 + 4));
        walker.Mouse(InputEvent.MouseMove(5, 5));
        walker.Play(40);
        int slots = walker.Scripts.GetStateValue(StateKey.InvTotalSlots) is var total and > 0 ? Math.Min(total, 50) : 20;
        int empty = Enumerable.Range(0, slots).First(i => walker.Scripts.GetStateValue(StateKey.InvStartSlot + (uint)i) == 0);
        walker.Click((600 - 28) / slots * empty + 14, 16);
        Assert.Equal(0, walker.Scripts.GetStateValue(StateKey.InventoryItem));
        Assert.Equal(20, walker.Scripts.GetStateValue(StateKey.InvStartSlot + (uint)empty));
        walker.Mouse(InputEvent.MouseMove(320, 200));
        walker.Play(40);
        walker.Mouse(InputEvent.MouseMove(630, 5));
        walker.Play(40);
        walker.Click(68 + 47 * 4 + 14, 16);
        walker.Mouse(InputEvent.MouseMove(320, 200));
        walker.Play(40);
        Assert.Equal(0xE4, walker.Scripts.GetStateValue(StateKey.InventoryItem));
        walker.Use(13914);
        walker.PlayUntil(() => walker.Scripts.GetStateValue(13929) == 1, "The door opened");
        walker.WaitForEnabled(13916);
        walker.Go("uc10");

        Assert.DoesNotContain(walker.Log.Lines, l => l.StartsWith("Warning", StringComparison.Ordinal) || l.StartsWith("Error", StringComparison.Ordinal));

        Assert.Equal(["gary", "ps10", "pe10", "pe2j", "pe10"], walker.Route.Take(5));
        Assert.Equal(["pe1e", "pe1h", "pe1e", "pe10", "pe20", "pe10", "ps10", "ps20", "pc10"], walker.Route.SkipWhile(l => l != "pe1e").Take(9));
        Assert.Equal(
            ["pe2h", "pe10", "pe20", "pe2e", "pe2f", "pe20", "pe10", "pe1e", "pe1h", "pp1f", "pp1g", "pp1h", "pe10", "pe30", "pe40", "pe50", "pe5e",
             "pe50", "pe5f", "pebu", "pe5f", "pe5x", "pe6e", "pe50", "pe40", "pe30", "pe10", "pe1e", "pp10", "pp1f", "gjiv"],
            walker.Route.SkipWhile(l => l != "pe2h").Take(31));
        Assert.Equal(
            ["ps10", "ps2e", "px10", "px1h", "px10", "px1e", "ps10", "ps20", "pc10", "pc1e", "gjbu", "pc1e", "uw1x", "uw10"],
            walker.Route.SkipWhile(l => l != "ps2e").Prepend("ps10").Take(14));
        Assert.Equal(["uw10", "uw1k", "uw10", "uw1f", "uc10"], walker.Route.TakeLast(5));
    }
}
