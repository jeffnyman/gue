using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.ZVision.Detection;
using Gue.ZVision.Scripting.Controls;
using Gue.ZVision.Scripting.Effects;

namespace Gue.ZVision.Scripting;

/// <summary>
/// The game's logic, port of ScummVM's <c>ScriptManager</c> (<c>zvision/scripting/script_manager.cpp</c>):
/// the state table every script reads and writes, the puzzles of four scopes (the universe, the
/// world, the room, and the node and view), which puzzles a state change queues, the effects the
/// scripts started, and the move from one location to the next.
/// </summary>
internal sealed partial class ScriptManager(ZVisionEngine engine)
{
    // the extra cycles the scripts get when a location change is pending
    private const int ChangeLocationExtraCycles = 16;

    private readonly Dictionary<uint, int> _globalState = [];
    private readonly Dictionary<uint, uint> _globalStateFlags = [];
    private readonly Dictionary<uint, List<PuzzleRef>> _referenceTable = [];
    private readonly List<InputEvent> _controlEvents = [];
    private readonly List<ScriptingEffect> _activeSideFx = [];
    private readonly ScriptScope _universe = new("universe");
    private readonly ScriptScope _world = new("world");
    private readonly ScriptScope _room = new("room");
    private readonly ScriptScope _nodeView = new("nodeview");
    private List<Control>? _activeControls;
    private Location _currentLocation;
    private Location _nextLocation;
    private uint _currentlyFocusedControl;

    /// <summary>How far down a location change goes: ScriptManager::TransitionLevel.</summary>
    public enum TransitionLevel
    {
        None,
        View,
        Node,
        Room,
        World,
    }

    /// <summary>Called with each puzzle whose criteria are met, before its results run.</summary>
    public Action<Puzzle>? PuzzleTrace { get; set; }

    /// <summary>Called with each location once the move to it is complete.</summary>
    public Action<Location>? LocationTrace { get; set; }

    public Location CurrentLocation => _currentLocation;

    /// <summary>The effects running, in the order they were added.</summary>
    public IReadOnlyList<ScriptingEffect> SideEffects => _activeSideFx;

    /// <summary>The controls of the current node and view.</summary>
    public IReadOnlyList<Control> ActiveControls => (IReadOnlyList<Control>?)_activeControls ?? [];

    /// <summary>The state values that are not zero.</summary>
    public IReadOnlyDictionary<uint, int> State => _globalState;

    public bool ChangingLocation => !_currentLocation.SamePlace(_nextLocation);

    /// <summary>The puzzles of the node and view, the room, the world and the universe, for tests.</summary>
    internal IEnumerable<Puzzle> AllPuzzles => _nodeView.Puzzles.Concat(_room.Puzzles).Concat(_world.Puzzles).Concat(_universe.Puzzles);

    /// <summary>The node and view's puzzles alone, for tests.</summary>
    internal IReadOnlyList<Puzzle> NodePuzzles => _nodeView.Puzzles;

    /// <summary>initialize: the universe's script, and a move to the starting location.</summary>
    public void Initialize(bool restarted = false)
    {
        if (restarted)
        {
            _globalState.Clear();
            _globalStateFlags.Clear();
        }

        CleanScriptScope(_universe);
        CleanScriptScope(_world);
        CleanScriptScope(_room);
        CleanScriptScope(_nodeView);
        _currentLocation = Location.None;

        if (restarted)
        {
            foreach (var effect in _activeSideFx.ToList())
            {
                effect.Dispose();
            }

            _activeSideFx.Clear();
            _referenceTable.Clear();
            if (engine.GameId == ZVisionGameId.GrandInquisitor)
            {
                // bypass the logo video; let the screen redraw after it on the CD; bypass the DVD's other logo videos
                SetStateValue(16966, 1);
                SetStateValue(5813, 1);
                SetStateValue(19810, 1);
                SetStateValue(19848, 1);
            }
        }

        ParseScrFile("universe.scr", _universe);
        ChangeLocation(Location.Start);

        _controlEvents.Clear();
        if (restarted)
        {
            engine.LoadSettings();
        }
    }

    /// <summary>One game cycle of the scripts. It completes at once unless an action waits on frames (turning to a view).</summary>
    public async ValueTask ProcessAsync(uint deltaTimeMillis)
    {
        // when the location is changing, the script that changed it may have set off others, so
        // they all get some extra cycles (this fixes some missing scoring in Grand Inquisitor)
        for (int pass = 0; pass <= (ChangingLocation ? ChangeLocationExtraCycles : 0); pass++)
        {
            UpdateNodes(pass == 0 ? deltaTimeMillis : 0);
            if (!await ExecScopeAsync(_nodeView) || !await ExecScopeAsync(_room) || !await ExecScopeAsync(_world) || !await ExecScopeAsync(_universe))
            {
                break;
            }
        }

        await UpdateControlsAsync(deltaTimeMillis);
        if (ChangingLocation)
        {
            await ChangeLocationRealAsync(isLoading: false);
        }
    }

    /// <summary>onMouseMove: the controls under the mouse, from the last; true when one changed the cursor.</summary>
    public bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (_activeControls is null)
        {
            return false;
        }

        for (int i = _activeControls.Count - 1; i >= 0; i--)
        {
            if (_activeControls[i].OnMouseMove(screenSpacePos, backgroundImageSpacePos))
            {
                return true;
            }
        }

        return false;
    }

    public int GetStateValue(uint key) => _globalState.GetValueOrDefault(key);

    public void SetStateValue(uint key, int value)
    {
        SetStateValueSilent(key, value);
        QueuePuzzles(key);
    }

    public PuzzleFlags GetStateFlag(uint key) => (PuzzleFlags)_globalStateFlags.GetValueOrDefault(key);

    public void SetStateFlag(uint key, PuzzleFlags value)
    {
        QueuePuzzles(key);
        _globalStateFlags[key] = _globalStateFlags.GetValueOrDefault(key) | (uint)value;
    }

    public void UnsetStateFlag(uint key, PuzzleFlags value)
    {
        QueuePuzzles(key);
        if (_globalStateFlags.TryGetValue(key, out uint flags))
        {
            flags &= ~(uint)value;
            if (flags == 0)
            {
                _globalStateFlags.Remove(key);
            }
            else
            {
                _globalStateFlags[key] = flags;
            }
        }
    }

    /// <summary>queuePuzzles: every puzzle that reads the key is checked by its scope on the next pass.</summary>
    public void QueuePuzzles(uint key)
    {
        if (_referenceTable.TryGetValue(key, out var refs))
        {
            for (int i = refs.Count - 1; i >= 0; i--)
            {
                if (!refs[i].Puzzle.AddedBySetState)
                {
                    refs[i].Scope.ScopeQueue.Add(refs[i].Puzzle);
                    refs[i].Puzzle.AddedBySetState = true;
                }
            }
        }
    }

    public Control? GetControl(uint key) => _activeControls?.FirstOrDefault(c => c.Key == key);

    public void FocusControl(uint key)
    {
        if (_activeControls is null || _currentlyFocusedControl == key)
        {
            return;
        }

        foreach (var control in _activeControls)
        {
            if (control.Key == key)
            {
                control.Focus();
            }
            else if (control.Key == _currentlyFocusedControl)
            {
                control.Unfocus();
            }
        }

        _currentlyFocusedControl = key;
    }

    public void SetFocusControlKey(uint key) => _currentlyFocusedControl = key;

    public void AddSideFX(ScriptingEffect effect) => _activeSideFx.Add(effect);

    public ScriptingEffect? GetSideFX(uint key) => _activeSideFx.FirstOrDefault(e => e.Key == key);

    public void DeleteSideFx(uint key)
    {
        int index = _activeSideFx.FindIndex(e => e.Key == key);
        if (index >= 0)
        {
            var effect = _activeSideFx[index];
            _activeSideFx.RemoveAt(index);
            effect.Dispose();
        }
    }

    public void StopSideFx(uint key)
    {
        int index = _activeSideFx.FindIndex(e => e.Key == key);
        if (index >= 0 && _activeSideFx[index].Stop())
        {
            var effect = _activeSideFx[index];
            _activeSideFx.RemoveAt(index);
            effect.Dispose();
        }
    }

    public void KillSideFx(uint key)
    {
        int index = _activeSideFx.FindIndex(e => e.Key == key);
        if (index >= 0)
        {
            var effect = _activeSideFx[index];
            effect.Kill();
            _activeSideFx.RemoveAt(index);
            effect.Dispose();
        }
    }

    public void KillSideFxType(ScriptingEffectType type)
    {
        for (int i = 0; i < _activeSideFx.Count;)
        {
            var effect = _activeSideFx[i];
            if ((effect.Type & type) != 0)
            {
                effect.Kill();
                _activeSideFx.RemoveAt(i);
                effect.Dispose();
            }
            else
            {
                i++;
            }
        }
    }

    public void AddEvent(InputEvent inputEvent) => _controlEvents.Add(inputEvent);

    /// <summary>flushEvent for the left button's presses and releases.</summary>
    public void FlushMouseEvents()
        => _controlEvents.RemoveAll(e => e.Type is InputEventType.MouseDown or InputEventType.MouseUp && e.Button == MouseButton.Left);

    /// <summary>changeLocation: the move happens at the end of the cycle. "0000" goes back to where the player was.</summary>
    public void ChangeLocation(Location location)
    {
        _nextLocation = location;
        if (_nextLocation.Is("0000"))
        {
            _nextLocation = GetStateValue(StateKey.World) != 'g' || GetStateValue(StateKey.Room) != 'j' ? LastLocation : LastMenuLocation;
        }
    }

    public Location LastLocation => new(
        (char)GetStateValue(StateKey.LastWorld), (char)GetStateValue(StateKey.LastRoom),
        (char)GetStateValue(StateKey.LastNode), (char)GetStateValue(StateKey.LastView), (uint)GetStateValue(StateKey.LastViewPos));

    public Location LastMenuLocation => new(
        (char)GetStateValue(StateKey.MenuLastWorld), (char)GetStateValue(StateKey.MenuLastRoom),
        (char)GetStateValue(StateKey.MenuLastNode), (char)GetStateValue(StateKey.MenuLastView), (uint)GetStateValue(StateKey.MenuLastViewPos));

    private void SetStateValueSilent(uint key, int value)
    {
        if (value == 0)
        {
            _globalState.Remove(key);
        }
        else
        {
            _globalState[key] = value;
        }
    }

    private async ValueTask<bool> ExecScopeAsync(ScriptScope scope)
    {
        // swap the queues
        (scope.ExecQueue, scope.ScopeQueue) = (scope.ScopeQueue, scope.ExecQueue);
        scope.ScopeQueue.Clear();

        foreach (var puzzle in scope.Puzzles)
        {
            puzzle.AddedBySetState = false;
        }

        // Grand Inquisitor checks every puzzle on a scope's first two passes and then only those a
        // state change queued; Nemesis checks every puzzle every time. The queue is a snapshot, as
        // results may queue more puzzles while it is being worked through.
        bool everything = GetStateValue(StateKey.ExecScopeStyle) != 0 || scope.ProcCount < 2;
        var puzzles = everything ? scope.Puzzles : scope.ExecQueue;
        for (int i = 0; i < puzzles.Count; i++)
        {
            if (!await CheckPuzzleCriteriaAsync(puzzles[i], scope.ProcCount))
            {
                return false;
            }
        }

        if (scope.ProcCount < 2)
        {
            scope.ProcCount++;
        }

        return true;
    }

    private void ReferenceTableAddPuzzle(uint key, PuzzleRef reference)
    {
        if (!_referenceTable.TryGetValue(key, out var refs))
        {
            _referenceTable[key] = refs = [];
        }
        else if (refs.Any(r => r.Puzzle == reference.Puzzle))
        {
            return;
        }

        refs.Add(reference);
    }

    private void AddPuzzlesToReferenceTable(ScriptScope scope)
    {
        foreach (var puzzle in scope.Puzzles)
        {
            var reference = new PuzzleRef(puzzle, scope);
            ReferenceTableAddPuzzle(puzzle.Key, reference);
            foreach (var criteria in puzzle.CriteriaList)
            {
                foreach (var entry in criteria)
                {
                    ReferenceTableAddPuzzle(entry.Key, reference);
                }
            }
        }
    }

    /// <summary>updateNodes: each effect runs, and those that are done are removed.</summary>
    private void UpdateNodes(uint deltaTimeMillis)
    {
        for (int i = 0; i < _activeSideFx.Count;)
        {
            var effect = _activeSideFx[i];
            if (effect.Process(deltaTimeMillis))
            {
                // the effect may have removed others, or itself, while it ran
                int index = _activeSideFx.IndexOf(effect);
                if (index >= 0)
                {
                    _activeSideFx.RemoveAt(index);
                    effect.Dispose();
                    i = index;
                }
            }
            else
            {
                i++;
            }
        }
    }

    /// <summary>updateControls: one queued input event to the controls, then every control's cycle.</summary>
    private async ValueTask UpdateControlsAsync(uint deltaTimeMillis)
    {
        if (_activeControls is null)
        {
            return;
        }

        if (_controlEvents.Count > 0)
        {
            var e = _controlEvents[0];
            switch (e.Type)
            {
                case InputEventType.MouseDown:
                    OnMouseDown((e.X, e.Y), engine.RenderManager.ScreenSpaceToImageSpace(e.X, e.Y));
                    break;
                case InputEventType.MouseUp:
                    OnMouseUp((e.X, e.Y), engine.RenderManager.ScreenSpaceToImageSpace(e.X, e.Y));
                    break;
                case InputEventType.KeyDown:
                    OnKeyDown(e);
                    break;
                case InputEventType.KeyUp:
                    OnKeyUp(e);
                    break;
            }

            _controlEvents.RemoveAt(0);
        }

        foreach (var control in _activeControls.ToList())
        {
            if (await control.ProcessAsync(deltaTimeMillis))
            {
                break;
            }
        }
    }

    /// <summary>onMouseDown: the controls from the last, until one takes the press.</summary>
    private void OnMouseDown((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        engine.Log.Debug("zvision.mouse", $"Mouse screen coordinates: {screenSpacePos.X}, {screenSpacePos.Y}, background/script coordinates: {backgroundImageSpacePos.X}, {backgroundImageSpacePos.Y}");
        foreach (var control in Reversed(_activeControls!))
        {
            if (control.OnMouseDown(screenSpacePos, backgroundImageSpacePos))
            {
                return;
            }
        }
    }

    private void OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        foreach (var control in Reversed(_activeControls!))
        {
            if (control.OnMouseUp(screenSpacePos, backgroundImageSpacePos))
            {
                return;
            }
        }
    }

    /// <summary>onKeyDown: the controls from the first, until one takes the key.</summary>
    private void OnKeyDown(InputEvent keyState)
    {
        foreach (var control in _activeControls!.ToList())
        {
            if (control.OnKeyDown(keyState))
            {
                return;
            }
        }
    }

    private void OnKeyUp(InputEvent keyState)
    {
        foreach (var control in _activeControls!.ToList())
        {
            if (control.OnKeyUp(keyState))
            {
                return;
            }
        }
    }

    /// <summary>The controls from the last, on a copy, since a control may change the scripts' state.</summary>
    private static IEnumerable<Control> Reversed(List<Control> controls) => Enumerable.Reverse(controls.ToList());

    /// <summary>
    /// checkPuzzleCriteria: a puzzle that is not done (state 1) or disabled, and on a scope's first
    /// pass only one flagged DO_ME_NOW, fires when any of its criteria lists holds, or when it has
    /// none. False when a result asks for the rest of the cycle to be skipped.
    /// </summary>
    private async ValueTask<bool> CheckPuzzleCriteriaAsync(Puzzle puzzle, int counter)
    {
        if (GetStateValue(puzzle.Key) == 1 || (GetStateFlag(puzzle.Key) & PuzzleFlags.Disabled) != 0)
        {
            return true;
        }

        if (counter == 0 && (GetStateFlag(puzzle.Key) & PuzzleFlags.DoMeNow) == 0)
        {
            return true;
        }

        // WORKAROUND for Nemesis mc30 (Monastery Entry): the rumble should stop on going to me10
        // (Hall of Masks), but this puzzle started it again at once
        if (engine.GameId == ZVisionGameId.Nemesis && puzzle.Key == 16418 && ChangingLocation)
        {
            return true;
        }

        bool criteriaMet = false;
        foreach (var criteria in puzzle.CriteriaList)
        {
            criteriaMet = false;
            foreach (var entry in criteria)
            {
                int argumentValue = entry.ArgumentIsAKey ? GetStateValue(entry.Argument) : (int)entry.Argument;
                int value = GetStateValue(entry.Key);
                criteriaMet = entry.Operator switch
                {
                    CriteriaOperator.EqualTo => value == argumentValue,
                    CriteriaOperator.NotEqualTo => value != argumentValue,
                    CriteriaOperator.GreaterThan => value > argumentValue,
                    CriteriaOperator.LessThan => value < argumentValue,
                    _ => false,
                };

                if (!criteriaMet)
                {
                    break;
                }
            }

            if (criteriaMet)
            {
                break;
            }
        }

        if (puzzle.CriteriaList.Count == 0 || criteriaMet)
        {
            PuzzleTrace?.Invoke(puzzle);
            SetStateValue(puzzle.Key, 1);
            foreach (var result in puzzle.ResultActions.ToList())
            {
                if (!await result.ExecuteAsync())
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>cleanScriptScope: the scope's puzzles (and with them the effects their actions started) and controls go.</summary>
    private static void CleanScriptScope(ScriptScope scope)
    {
        scope.ScopeQueue.Clear();
        scope.ExecQueue.Clear();
        var puzzles = scope.Puzzles.ToList();
        scope.Puzzles.Clear();
        foreach (var puzzle in puzzles)
        {
            foreach (var action in puzzle.ResultActions)
            {
                action.Dispose();
            }
        }

        foreach (var control in scope.Controls)
        {
            control.Dispose();
        }

        scope.Controls.Clear();
        scope.ProcCount = 0;
    }

    /// <summary>
    /// ChangeLocationReal: records where the player was, sets the location keys, reads the
    /// scripts of whatever changed (world, room, node and view) and runs their first pass.
    /// </summary>
    /// <remarks>
    /// ScummVM by default swaps the game's save and restore screens for its own dialogs; GUE keeps
    /// the game's screens, as ScummVM's "original save/load" option does.
    /// </remarks>
    private async ValueTask ChangeLocationRealAsync(bool isLoading)
    {
        bool enteringMenu = _nextLocation.World == 'g' && _nextLocation.Room == 'j';
        bool leavingMenu = _currentLocation.World == 'g' && _currentLocation.Room == 'j';
        bool isSaveScreen = enteringMenu && _nextLocation.Node == 's' && _nextLocation.View == 'e';

        // necessary for a proper redraw in some places, the infinite corridor in Grand Inquisitor's th20 above all
        engine.SetRenderDelay(2);

        if (!leavingMenu)
        {
            if (!isLoading && !enteringMenu)
            {
                SetStateValue(StateKey.LastWorld, GetStateValue(StateKey.World));
                SetStateValue(StateKey.LastRoom, GetStateValue(StateKey.Room));
                SetStateValue(StateKey.LastNode, GetStateValue(StateKey.Node));
                SetStateValue(StateKey.LastView, GetStateValue(StateKey.View));
                SetStateValue(StateKey.LastViewPos, GetStateValue(StateKey.ViewPos));
            }
            else
            {
                SetStateValue(StateKey.MenuLastWorld, GetStateValue(StateKey.World));
                SetStateValue(StateKey.MenuLastRoom, GetStateValue(StateKey.Room));
                SetStateValue(StateKey.MenuLastNode, GetStateValue(StateKey.Node));
                SetStateValue(StateKey.MenuLastView, GetStateValue(StateKey.View));
                SetStateValue(StateKey.MenuLastViewPos, GetStateValue(StateKey.ViewPos));
            }
        }

        // what is saved is the state on the way into the save screen
        if (enteringMenu)
        {
            if (isSaveScreen && !leavingMenu)
            {
                engine.SaveManager.PrepareSaveBuffer();
            }
        }
        else if (leavingMenu)
        {
            engine.SaveManager.FlushSaveBuffer();
        }

        SetStateValue(StateKey.World, _nextLocation.World);
        SetStateValue(StateKey.Room, _nextLocation.Room);
        SetStateValue(StateKey.Node, _nextLocation.Node);
        SetStateValue(StateKey.View, _nextLocation.View);
        SetStateValue(StateKey.ViewPos, (int)_nextLocation.Offset);

        _referenceTable.Clear();
        AddPuzzlesToReferenceTable(_universe);

        engine.Menu.SetEnable(0xFFFF);

        var level = TransitionLevel.None;
        if (_nextLocation.World != _currentLocation.World)
        {
            level = TransitionLevel.World;
        }
        else if (_nextLocation.Room != _currentLocation.Room)
        {
            level = TransitionLevel.Room;
        }
        else if (_nextLocation.Node != _currentLocation.Node)
        {
            level = TransitionLevel.Node;
        }
        else if (_nextLocation.View != _currentLocation.View)
        {
            level = TransitionLevel.View;
        }

        var next = _nextLocation;
        if (level == TransitionLevel.World)
        {
            CleanScriptScope(_world);
            ParseScrFile($"{next.World}.scr", _world);
        }

        if (level is TransitionLevel.World or TransitionLevel.Room)
        {
            CleanScriptScope(_room);
            ParseScrFile($"{next.World}{next.Room}.scr", _room);
        }

        if (level != TransitionLevel.None)
        {
            CleanScriptScope(_nodeView);
            ParseScrFile($"{next.World}{next.Room}{next.Node}{next.View}.scr", _nodeView);
            AddPuzzlesToReferenceTable(_world);
            AddPuzzlesToReferenceTable(_room);
            AddPuzzlesToReferenceTable(_nodeView);
        }

        _activeControls = _nodeView.Controls;

        // back to the idle cursor, and the view where the new location starts
        engine.CursorManager.ChangeCursor(Graphics.CursorIndex.Idle);
        engine.RenderManager.SetBackgroundPosition((int)_nextLocation.Offset);

        if (_currentLocation.Is("0000"))
        {
            level = TransitionLevel.World;
        }

        if (level != TransitionLevel.None)
        {
            _currentLocation = _nextLocation;
        }

        if (level == TransitionLevel.World)
        {
            await ExecScopeAsync(_world);
        }

        if (level is TransitionLevel.World or TransitionLevel.Room)
        {
            await ExecScopeAsync(_room);
        }

        if (level != TransitionLevel.None)
        {
            await ExecScopeAsync(_nodeView);
        }

        engine.RenderManager.CheckBorders();

        // a pretend mouse move, for the cursor if the new location starts with it over a hotspot
        engine.OnMouseMove();
        LocationTrace?.Invoke(_currentLocation);
    }

    private sealed record PuzzleRef(Puzzle Puzzle, ScriptScope Scope);

    /// <summary>ScriptScope: a scope's puzzles and controls, and the two queues of puzzles to check.</summary>
    private sealed class ScriptScope(string name)
    {
        public string Name { get; } = name;

        public int ProcCount { get; set; }

        /// <summary>Where state changes add puzzles.</summary>
        public List<Puzzle> ScopeQueue { get; set; } = [];

        /// <summary>What a pass works through: last pass's scope queue.</summary>
        public List<Puzzle> ExecQueue { get; set; } = [];

        public List<Puzzle> Puzzles { get; } = [];

        public List<Control> Controls { get; } = [];
    }
}
