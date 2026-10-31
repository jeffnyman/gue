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
            Assert.NotEqual(CursorIndex.Idle, Engine.CursorManager.CurrentCursorId);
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
        /// A lever dragged to the frame and let go: pressed on its hotspot, then the mouse moved a
        /// step at a time towards where that frame's hotspot is, as a hand dragging it would.
        /// </summary>
        public void DragLever(uint control, int frame)
        {
            var lever = Assert.IsType<LeverControl>(Scripts.GetControl(control));
            var area = Engine.RenderManager.WorkingArea;
            var start = lever.Hotspot(lever.CurrentFrame);
            var grip = (X: start.Width / 2, Y: start.Height / 2);
            var (x, y) = (area.Left + start.Left + grip.X, area.Top + start.Top + grip.Y);
            Mouse(InputEvent.MouseMove(x, y));
            Assert.NotEqual(CursorIndex.Idle, Engine.CursorManager.CurrentCursorId);
            Mouse(InputEvent.MouseDown(MouseButton.Left, x, y));
            Play(2);
            var target = lever.Hotspot(frame);
            var (tx, ty) = (area.Left + target.Left + grip.X, area.Top + target.Top + grip.Y);
            for (int step = 1; step <= 40 && lever.CurrentFrame != frame; step++)
            {
                (x, y) = (x + (tx - x) * step / 40, y + (ty - y) * step / 40);
                Mouse(InputEvent.MouseMove(x, y));
            }

            for (int i = 0; i < 20 && lever.CurrentFrame != frame; i++)
            {
                Mouse(InputEvent.MouseMove(tx, ty));
            }

            Assert.Equal(frame, lever.CurrentFrame);
            Mouse(InputEvent.MouseUp(MouseButton.Left, tx, ty));
            Play(5);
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

        foreach (var (turn, next) in new (uint, uint)[] { (1415, 1432), (1432, 1447), (1447, 1458), (1458, 1473) })
        {
            walker.WaitForEnabled(turn);
            walker.Use(turn);
            walker.WaitForEnabled(next);
        }

        foreach (string place in new[] { "tm50", "tm70" })
        {
            walker.Go(place);
        }
        Assert.DoesNotContain(walker.Log.Lines, l => l.StartsWith("Warning", StringComparison.Ordinal) || l.StartsWith("Error", StringComparison.Ordinal));
        Assert.Equal(
            ["gary", "gjg0", "ta30", "ta3e", "ta30", "ta20", "ta70", "tc10", "tc20", "tc30", "tb10"],
            walker.Route.Take(11));
        Assert.Equal(["tc30", "tc40", "tc50", "te10", "te70", "te20", "te2f", "te20", "te2e", "te30", "te40", "tm30", "tm4a", "tm50", "tm70"], walker.Route.TakeLast(15));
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

        // the noose off the gallows past the square's gate
        walker.Go("ps10");
        walker.Go("ps2e", "px10");
        walker.Go("px1h");
        walker.WaitForEnabled(10973);
        walker.Use(10973);
        walker.Play(10);
        Assert.Equal(83, walker.Scripts.GetStateValue(StateKey.InventoryItem));

        // back to the steps by the sign, where the noose is tied and climbed down, with the
        // lantern: a video, and underground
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
        walker.PlayUntil(() => walker.Location == "uw10", "Climbing down");
        Assert.Contains("pc1ea041.avi", walker.Engine.VideosPlayed);

        // the lantern taken was the crate's, not the one that lights the way (that one is on
        // Antharia Jack's table), so in the dark the grue comes, and the death screen types out
        // how it happened
        walker.PlayUntil(() => walker.Location == "gjde", "The grue");
        walker.PlayUntil(() => walker.Scripts.SideEffects.OfType<TtyTextEffect>().Any(), "The death screen's text");
        var tty = walker.Scripts.SideEffects.OfType<TtyTextEffect>().First();
        walker.PlayUntil(() => tty.Position > 20, "Typing");

        Assert.DoesNotContain(walker.Log.Lines, l => l.StartsWith("Warning", StringComparison.Ordinal) || l.StartsWith("Error", StringComparison.Ordinal));

        Assert.Equal(["gary", "ps10", "pe10", "pe2j", "pe10"], walker.Route.Take(5));
        Assert.Equal(["pe1e", "pe1h", "pe1e", "pe10", "pe20", "pe10", "ps10", "ps20", "pc10"], walker.Route.SkipWhile(l => l != "pe1e").Take(9));
        Assert.Equal(
            ["pe10", "pe2h", "pe10", "pe20", "pe2e", "pe2f", "pe20", "pe10", "ps10", "ps2e", "px10", "px1h", "px10", "px1e", "ps10", "ps20", "pc10", "pc1e", "gjbu", "pc1e", "uw10", "uw1z", "gjde"],
            walker.Route.SkipWhile(l => l != "pe2h").Prepend("pe10"));
    }
}
