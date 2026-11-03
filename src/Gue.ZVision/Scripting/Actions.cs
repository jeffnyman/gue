using Gue.Core.Hosting;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;
using Gue.ZVision.Graphics.Effects;
using Gue.ZVision.Scripting.Controls;
using Gue.ZVision.Scripting.Effects;
using Gue.ZVision.Text;

namespace Gue.ZVision.Scripting;

/// <summary>
/// Something a puzzle does when its criteria are met, port of ScummVM's <c>ResultAction</c>
/// (<c>zvision/scripting/actions.cpp</c>). Each kind parses its argument text as ScummVM does,
/// with the C formats it uses, and keeps ScummVM's script workarounds. <see cref="Dispose"/> is the
/// C++ destructor: the actions that started an effect stop it when their scope is cleaned up.
/// </summary>
internal abstract class ResultAction(ZVisionEngine engine, int slotKey, string name, string arguments) : IDisposable
{
    protected ZVisionEngine Engine { get; } = engine;

    protected ScriptManager ScriptManager { get; } = engine.ScriptManager;

    /// <summary>The slot the result writes to; 11 (<see cref="StateKey.NotSet"/>) when none was given.</summary>
    public int SlotKey { get; } = slotKey;

    /// <summary>The action's word in the script, e.g. "assign".</summary>
    public string Name { get; } = name;

    /// <summary>The text between the brackets.</summary>
    public string Arguments { get; } = arguments;

    /// <summary>Runs the action: false when the script system should stop testing puzzles until the next cycle.</summary>
    public abstract bool Execute();

    /// <summary>Runs the action, waiting on frames where ScummVM's blocks (turning to a view, a video).</summary>
    public virtual ValueTask<bool> ExecuteAsync() => new(Execute());

    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
    }

    public override string ToString() => SlotKey == StateKey.NotSet ? $"{Name}({Arguments})" : $"{Name}:{SlotKey}({Arguments})";

    protected void Malformed() => Engine.Log.Debug("zvision.script", $"Malformed {Name} line: {Arguments}");
}

internal sealed class ActionAdd : ResultAction
{
    private readonly uint _key;
    private readonly ValueSlot? _value;

    public ActionAdd(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "add", line)
    {
        if (CFormat.Scan(line, "%u,%s") is not { Count: 2 } scan)
        {
            Malformed();
            return;
        }

        _key = scan.UInt(0);
        _value = new ValueSlot(ScriptManager, scan.String(1));
    }

    public override bool Execute()
    {
        ScriptManager.SetStateValue(_key, ScriptManager.GetStateValue(_key) + _value!.GetValue());
        return true;
    }
}

internal sealed class ActionAssign : ResultAction
{
    private readonly uint _key;
    private readonly ValueSlot? _value;

    public ActionAssign(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "assign", line)
    {
        if (CFormat.Scan(line, "%u, %s") is not { Count: 2 } scan)
        {
            Malformed();
            return;
        }

        _key = scan.UInt(0);
        _value = new ValueSlot(ScriptManager, scan.String(1));
    }

    public override bool Execute()
    {
        ScriptManager.SetStateValue(_key, _value!.GetValue());
        return true;
    }
}

internal sealed class ActionAttenuate : ResultAction
{
    private readonly uint _key;
    private readonly int _attenuation;

    public ActionAttenuate(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "attenuate", line)
    {
        var scan = CFormat.Scan(line, "%u, %d");
        if (scan.Count != 2)
        {
            Malformed();
        }

        _key = scan.Count > 0 ? scan.UInt(0) : 0;
        _attenuation = scan.Count > 1 ? scan.Int(1) : 0;
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX(_key) is MusicEffectBase { Type: ScriptingEffectType.Audio } music)
        {
            music.SetVolume((10000 - Math.Abs(_attenuation)) / 100);
        }

        return true;
    }
}

internal sealed class ActionChangeLocation : ResultAction
{
    private readonly Location _location = Location.Start;

    public ActionChangeLocation(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "change_location", line)
    {
        var scan = CFormat.Scan(line, "%c, %c, %c%c, %u");
        if (scan.Count != 5)
        {
            Malformed();
        }

        // what was read before a mismatch replaces the default, as sscanf leaves it
        _location = new Location(
            scan.Count > 0 ? scan.Char(0) : 'g',
            scan.Count > 1 ? scan.Char(1) : 'a',
            scan.Count > 2 ? scan.Char(2) : 'r',
            scan.Count > 3 ? scan.Char(3) : 'y',
            scan.Count > 4 ? scan.UInt(4) : 0);
    }

    public Location Location => _location;

    public override bool Execute()
    {
        // not ChangeLocationReal, which would clear the puzzles being checked
        ScriptManager.ChangeLocation(_location);
        return true;
    }
}

internal sealed class ActionCrossfade : ResultAction
{
    private readonly int[] _values = new int[7];

    public ActionCrossfade(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "crossfade", line)
    {
        var scan = CFormat.Scan(line, "%u %u %d %d %d %d %d");
        if (scan.Count != 7)
        {
            Malformed();
        }

        for (int i = 0; i < Math.Max(scan.Count, 0); i++)
        {
            _values[i] = scan.Int(i);
        }
    }

    public override bool Execute()
    {
        // keyOne, keyTwo, oneStartVolume, twoStartVolume, oneEndVolume, twoEndVolume, timeInMillis
        Fade((uint)_values[0], _values[2], _values[4]);
        Fade((uint)_values[1], _values[3], _values[5]);
        return true;
    }

    private void Fade(uint key, int startVolume, int endVolume)
    {
        if (key != 0 && ScriptManager.GetSideFX(key) is MusicEffectBase { Type: ScriptingEffectType.Audio } music)
        {
            if (startVolume >= 0)
            {
                music.SetVolume(startVolume);
            }

            music.SetFade(_values[6], endVolume);
        }
    }
}

internal sealed class ActionCursor : ResultAction
{
    private readonly int _action;

    public ActionCursor(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "cursor", line)
    {
        _action = line.Length == 0 ? 0 : char.ToUpperInvariant(line[0]) switch
        {
            'B' => 2,
            'I' => 3,
            'H' => 1,
            _ => 0,
        };
    }

    public override bool Execute()
    {
        Engine.MouseVisible = _action != 1;
        return true;
    }
}

internal sealed class ActionDelayRender : ResultAction
{
    private readonly uint _framesToDelay;

    public ActionDelayRender(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "delay_render", line)
    {
        var scan = CFormat.Scan(line, "%u");
        if (scan.Count != 1)
        {
            Malformed();
        }

        // at most 10 frames: Grand Inquisitor's px10 asks for 100 (ScummVM bug #6791)
        _framesToDelay = Math.Min(scan.Count == 1 ? scan.UInt(0) : 0, 10u);
    }

    public override bool Execute()
    {
        Engine.SetRenderDelay(_framesToDelay);
        return true;
    }
}

internal sealed class ActionDisableControl : ResultAction
{
    private readonly uint _key;

    public ActionDisableControl(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "disable_control", line)
    {
        if (CFormat.Scan(line, "%u") is { Count: 1 } scan)
        {
            _key = scan.UInt(0);
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        ScriptManager.SetStateFlag(_key, PuzzleFlags.Disabled);
        return true;
    }
}

internal sealed class ActionDisplayMessage : ResultAction
{
    private readonly short _control;
    private readonly short _messageId;

    public ActionDisplayMessage(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "display_message", line)
    {
        var scan = CFormat.Scan(line, "%hd %hd");
        if (scan.Count != 2)
        {
            Malformed();
        }

        _control = scan.Count > 0 ? scan.Short(0) : (short)0;
        _messageId = scan.Count > 1 ? scan.Short(1) : (short)0;
    }

    public override bool Execute()
    {
        if (ScriptManager.GetControl((uint)_control) is TitlerControl titler)
        {
            titler.SetString(_messageId);
        }

        return true;
    }
}

/// <summary>ActionDissolve: ScummVM leaves the original's dissolve out, and so does GUE.</summary>
internal sealed class ActionDissolve(ZVisionEngine engine) : ResultAction(engine, 0, "dissolve", string.Empty)
{
    public override bool Execute() => true;
}

internal sealed class ActionDistort : ResultAction
{
    private readonly short _distSlot;
    private readonly short _speed;
    private readonly float _startAngle = 60.0f;
    private readonly float _endAngle = 60.0f;
    private readonly float _startLineScale = 1.0f;
    private readonly float _endLineScale = 1.0f;

    public ActionDistort(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "distort", line)
    {
        var scan = CFormat.Scan(line, "%hd %hd %f %f %f %f");
        if (scan.Count != 6)
        {
            Malformed();
        }

        // what was read before a mismatch replaces the default, as sscanf leaves it
        int n = Math.Max(scan.Count, 0);
        _distSlot = n > 0 ? scan.Short(0) : _distSlot;
        _speed = n > 1 ? scan.Short(1) : _speed;
        _startAngle = n > 2 ? scan.Float(2) : _startAngle;
        _endAngle = n > 3 ? scan.Float(3) : _endAngle;
        _startLineScale = n > 4 ? scan.Float(4) : _startLineScale;
        _endLineScale = n > 5 ? scan.Float(5) : _endLineScale;
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX((uint)_distSlot) is null)
        {
            ScriptManager.AddSideFX(new DistortEffect(Engine, (uint)_distSlot, _speed, _startAngle, _endAngle, _startLineScale, _endLineScale));
        }

        return true;
    }

    public override void Dispose()
    {
        ScriptManager.KillSideFx((uint)_distSlot);
        base.Dispose();
    }
}

internal sealed class ActionEnableControl : ResultAction
{
    private readonly uint _key;

    public ActionEnableControl(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "enable_control", line)
    {
        if (CFormat.Scan(line, "%u") is { Count: 1 } scan)
        {
            _key = scan.UInt(0);
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        ScriptManager.UnsetStateFlag(_key, PuzzleFlags.Disabled);
        return true;
    }
}

internal sealed class ActionFlushMouseEvents(ZVisionEngine engine, int slotKey) : ResultAction(engine, slotKey, "flush_mouse_events", string.Empty)
{
    public override bool Execute()
    {
        ScriptManager.FlushMouseEvents();
        return true;
    }
}

internal sealed class ActionInventory : ResultAction
{
    private readonly int _type = -1;
    private readonly int _key;

    public ActionInventory(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "inventory", line)
    {
        if (CFormat.Scan(line, "%24s %d") is not { Count: 2 } scan)
        {
            Malformed();
            return;
        }

        _key = scan.Int(1);
        _type = scan.String(0) switch
        {
            "add" => 0,
            "addi" => 1,
            "drop" => 2,
            "dropi" => 3,
            "cycle" => 4,
            _ => -1,
        };
    }

    public override bool Execute()
    {
        switch (_type)
        {
            case 0:
                ScriptManager.InventoryAdd((short)_key);
                break;
            case 1:
                ScriptManager.InventoryAdd((short)ScriptManager.GetStateValue((uint)_key));
                break;
            case 2:
                ScriptManager.InventoryDrop((short)(_key >= 0 ? _key : ScriptManager.GetStateValue(StateKey.InventoryItem)));
                break;
            case 3:
                ScriptManager.InventoryDrop((short)ScriptManager.GetStateValue((uint)_key));
                break;
            case 4:
                ScriptManager.InventoryCycle();
                break;
        }

        return true;
    }
}

/// <summary>ActionKill (Grand Inquisitor only): ends an effect, or every effect of a kind.</summary>
internal sealed class ActionKill : ResultAction
{
    private readonly uint _key;
    private readonly ScriptingEffectType _type;

    public ActionKill(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "kill", line)
    {
        if (CFormat.Scan(line, "%24s") is not { Count: 1 } scan)
        {
            Malformed();
            return;
        }

        string keyType = scan.String(0);
        if (keyType.StartsWith('"'))
        {
            _type = keyType.ToUpperInvariant() switch
            {
                "\"ANIM\"" => ScriptingEffectType.Anim,
                "\"AUDIO\"" => ScriptingEffectType.Audio,
                "\"DISTORT\"" => ScriptingEffectType.Distort,
                "\"PANTRACK\"" => ScriptingEffectType.PanTrack,
                "\"REGION\"" => ScriptingEffectType.Region,
                "\"TIMER\"" => ScriptingEffectType.Timer,
                "\"TTYTEXT\"" => ScriptingEffectType.TtyText,
                "\"ALL\"" => ScriptingEffectType.All,
                _ => 0,
            };
        }
        else
        {
            _key = (uint)CFormat.Atoi(keyType);
        }
    }

    public override bool Execute()
    {
        if (_type != 0)
        {
            ScriptManager.KillSideFxType(_type);
        }
        else
        {
            ScriptManager.KillSideFx(_key);
        }

        return true;
    }
}

internal sealed class ActionMenuBarEnable : ResultAction
{
    private readonly ushort _menus = 0xFFFF;

    public ActionMenuBarEnable(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "menu_bar_enable", line)
    {
        if (CFormat.Scan(line, "%hu") is { Count: 1 } scan)
        {
            _menus = scan.UShort(0);
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        Engine.MenuBarEnabled = _menus;
        return true;
    }
}

/// <summary>ActionMusic: a sound file, or for type 4 a MIDI note; "universe_music" keeps playing across locations.</summary>
internal sealed class ActionMusic : ResultAction
{
    private readonly string _fileName = string.Empty;
    private readonly bool _loop;
    private readonly ValueSlot _volume;
    private readonly bool _universe;
    private readonly bool _midi;
    private readonly int _note;
    private readonly int _program;

    public ActionMusic(ZVisionEngine engine, int slotKey, string line, bool universe)
        : base(engine, slotKey, universe ? "universe_music" : "music", line)
    {
        _universe = universe;

        // the volume is optional; without it, full volume
        string volume = "100";
        var scan = CFormat.Scan(line, "%u %24s %u %14s");
        if (scan.Count < 3)
        {
            Malformed();
            _volume = new ValueSlot(ScriptManager, volume);
            return;
        }

        if (scan.Count == 4)
        {
            volume = scan.String(3);
        }

        if (scan.UInt(0) == 4)
        {
            // MIDI notes: Nemesis's flute and piano puzzles (tj4e, ve6f, vr)
            _midi = true;
            var midi = CFormat.Scan(line, "%u %d %d %14s");
            if (midi.Count >= 4)
            {
                volume = midi.String(3);
            }

            if (midi.Count != 4)
            {
                Malformed();
            }
            else
            {
                _program = midi.Int(1);
                _note = midi.Int(2);
            }
        }
        else
        {
            _fileName = scan.String(1);
            _loop = scan.UInt(2) == 1;
        }

        if (!volume.StartsWith('[') && CFormat.Atoi(volume) > 100)
        {
            volume = "100";
        }

        _volume = new ValueSlot(ScriptManager, volume);

        // WORKAROUND for Nemesis mq70/mq80: leaving the grue's room quickly without a torch (ScummVM bug #6794)
        if (engine.GameId == ZVisionGameId.Nemesis && SlotKey == 14822 && ScriptManager.GetStateValue((uint)SlotKey) == 2)
        {
            ScriptManager.SetStateValue((uint)SlotKey, 0);
        }

        // music that was playing when the game was saved is started again, or some scripts lock up
        if (ScriptManager.GetStateValue((uint)SlotKey) == 1 && ScriptManager.GetSideFX((uint)SlotKey) is null)
        {
            Execute();
        }
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX((uint)SlotKey) is not null)
        {
            ScriptManager.KillSideFx((uint)SlotKey);
            ScriptManager.SetStateValue((uint)SlotKey, 2);
        }

        int volume = (byte)_volume.GetValue();
        ScriptManager.AddSideFX(_midi
            ? new MusicMidiEffect(Engine, (uint)SlotKey, _program, _note, volume)
            : new MusicEffect(Engine, (uint)SlotKey, _fileName, _loop, volume));
        return true;
    }

    public override void Dispose()
    {
        if (!_universe)
        {
            ScriptManager.KillSideFx((uint)SlotKey);
        }

        base.Dispose();
    }
}

internal sealed class ActionPanTrack : ResultAction
{
    private readonly uint _musicSlot;
    private readonly int _pos;
    private readonly int _mag = 255;
    private readonly bool _resetMixerOnDelete;
    private readonly bool _staticScreen;

    public ActionPanTrack(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "pan_track", line)
    {
        // the original scripts give only the first two; the others are for ScummVM's extra scripts
        var scan = CFormat.Scan(line, "%u %d %u %u %u %u");
        if (scan.Count < 2)
        {
            Malformed();
        }

        int n = Math.Max(scan.Count, 0);
        _musicSlot = n > 0 ? scan.UInt(0) : 0;
        _pos = n > 1 ? scan.Int(1) : 0;
        _mag = n > 2 ? (byte)scan.UInt(2) : 255;
        bool resetMusicNode = n <= 3 || scan.UInt(3) > 0;
        _resetMixerOnDelete = n > 4 && scan.UInt(4) > 0;
        _staticScreen = n > 5 && scan.UInt(5) > 0;

        // not every original pan_track works unless its music slot is 2
        if (resetMusicNode && ScriptManager.GetStateValue(_musicSlot) != 2)
        {
            ScriptManager.SetStateValue(_musicSlot, 2);
        }
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX((uint)SlotKey) is null)
        {
            ScriptManager.AddSideFX(new PanTrackEffect(Engine, (uint)SlotKey, _musicSlot, _pos, _mag, _resetMixerOnDelete, _staticScreen));
        }

        return true;
    }

    public override void Dispose()
    {
        ScriptManager.KillSideFx((uint)SlotKey);
        base.Dispose();
    }
}

internal sealed class ActionPreferences : ResultAction
{
    private readonly bool _save;

    public ActionPreferences(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "preferences", line)
    {
        _save = line.Equals("save", StringComparison.OrdinalIgnoreCase);
    }

    public override bool Execute()
    {
        if (_save)
        {
            Engine.SaveSettings();
        }
        else
        {
            Engine.LoadSettings();
        }

        return true;
    }
}

internal sealed class ActionPreloadAnimation : ResultAction
{
    private readonly string _fileName = string.Empty;
    private readonly int _mask;
    private readonly int _frameRate;

    public ActionPreloadAnimation(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "animpreload", line)
    {
        // the two %*u are usually 0 and seem to have no use
        if (CFormat.Scan(line, "%24s %*u %*u %d %d") is not { Count: 3 } scan)
        {
            Malformed();
            return;
        }

        _fileName = scan.String(0);

        // mask 0 is "no transparency"; -1 keeps it apart from colour 0
        _mask = scan.Int(1) == 0 ? -1 : scan.Int(1);
        _frameRate = scan.Int(2);
    }

    public override bool Execute()
    {
        switch (ScriptManager.GetSideFX((uint)SlotKey))
        {
            case null:
                ScriptManager.AddSideFX(new AnimationEffect(Engine, (uint)SlotKey, _fileName, _mask, _frameRate, disposeAfterUse: false));
                break;
            case var effect:
                effect.Stop();
                break;
        }

        ScriptManager.SetStateValue((uint)SlotKey, 2);
        return true;
    }

    public override void Dispose()
    {
        ScriptManager.DeleteSideFx((uint)SlotKey);
        base.Dispose();
    }
}

/// <summary>ActionUnloadAnimation (Grand Inquisitor only: cd6e, cd6k, dg2f, dg4e, dv1j).</summary>
internal sealed class ActionUnloadAnimation : ResultAction
{
    private readonly uint _key;

    public ActionUnloadAnimation(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "animunload", line)
    {
        if (CFormat.Scan(line, "%u") is { Count: 1 } scan)
        {
            _key = scan.UInt(0);
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX(_key) is { Type: ScriptingEffectType.Anim })
        {
            ScriptManager.DeleteSideFx(_key);
        }

        return true;
    }
}

internal sealed class ActionPlayAnimation : ResultAction
{
    private readonly string _fileName = string.Empty;
    private readonly int[] _values = new int[7];
    private readonly int _mask;
    private readonly int _frameRate;

    public ActionPlayAnimation(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "animplay", line)
    {
        // the two %*u are always 0 and seem to have no use
        if (CFormat.Scan(line, "%24s %u %u %u %u %u %u %d %*u %*u %d %d") is not { Count: 10 } scan)
        {
            Malformed();
            return;
        }

        _fileName = scan.String(0);

        // x, y, x2, y2, start, end, loop count
        for (int i = 0; i < 7; i++)
        {
            _values[i] = scan.Int(i + 1);
        }

        _mask = scan.Int(8) == 0 ? -1 : scan.Int(8);
        _frameRate = scan.Int(9);

        // WORKAROUND for Grand Inquisitor's me1g "Alchemical debacle" video, two pixels short of double size (ScummVM bug #6769)
        if (_fileName == "me1ga011.avi" && _values[3] == 213)
        {
            _values[3] = 215;
        }
    }

    public override bool Execute()
    {
        var effect = ScriptManager.GetSideFX((uint)SlotKey);
        if (effect is null)
        {
            effect = new AnimationEffect(Engine, (uint)SlotKey, _fileName, _mask, _frameRate);
            ScriptManager.AddSideFX(effect);
        }
        else
        {
            effect.Stop();
        }

        (effect as AnimationEffect)?.AddPlayNode(SlotKey, _values[0], _values[1], _values[2], _values[3], _values[4], _values[5], _values[6]);
        return true;
    }

    public override void Dispose()
    {
        ScriptManager.DeleteSideFx((uint)SlotKey);
        base.Dispose();
    }
}

internal sealed class ActionPlayPreloadAnimation : ResultAction
{
    private readonly int[] _values = new int[8];

    public ActionPlayPreloadAnimation(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "playpreload", line)
    {
        var scan = CFormat.Scan(line, "%u %u %u %u %u %u %u %u");
        if (scan.Count != 8)
        {
            Malformed();
        }

        // control key, x1, y1, x2, y2, start frame, end frame, loop count
        for (int i = 0; i < Math.Max(scan.Count, 0); i++)
        {
            _values[i] = scan.Int(i);
        }

        // WORKAROUND for Nemesis tl9e, whose script gives the wrong place and frames
        if (engine.GameId == ZVisionGameId.Nemesis)
        {
            switch (SlotKey)
            {
                case 1282:
                    (_values[1], _values[2], _values[3], _values[4], _values[5], _values[6]) = (146, 142, 298, 236, 16, 31);
                    break;
                case 1289:
                    (_values[1], _values[2], _values[3], _values[4], _values[6]) = (146, 142, 298, 236, 15);
                    break;
            }
        }
    }

    public override bool Execute()
    {
        (ScriptManager.GetSideFX((uint)_values[0]) as AnimationEffect)?.AddPlayNode(SlotKey, _values[1], _values[2], _values[3], _values[4], _values[5], _values[6], _values[7]);
        return true;
    }
}

internal sealed class ActionQuit(ZVisionEngine engine, int slotKey) : ResultAction(engine, slotKey, "quit", string.Empty)
{
    public override bool Execute()
    {
        Engine.Quit();
        return true;
    }
}

/// <summary>
/// ActionRegion (Nemesis only): a wave, light or fog effect over part of the view. The arguments
/// are the art (a picture, or for a light <c>useart[x,y,depth]</c>), the rectangle, the delay
/// between steps, the kind, whether it works on the background before the warp, an unused number,
/// and the kind's own settings.
/// </summary>
internal sealed class ActionRegion : ResultAction
{
    private readonly string _art = string.Empty;
    private readonly string _custom = string.Empty;
    private readonly ushort _delay;
    private readonly ushort _type;
    private readonly ushort _unk1;
    private readonly ushort _unk2;
    private ZRect _rect;

    public ActionRegion(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "region", line)
    {
        var scan = CFormat.Scan(line, "%s %d %d %d %d %hu %hu %hu %hu %s");

        // sscanf writes the numbers it reached straight into the members, even when the line is malformed
        int count = Math.Max(scan.Count, 0);
        _delay = count > 5 ? scan.UShort(5) : (ushort)0;
        _type = count > 6 ? scan.UShort(6) : (ushort)0;
        _unk1 = count > 7 ? scan.UShort(7) : (ushort)0;
        _unk2 = count > 8 ? scan.UShort(8) : (ushort)0;
        if (scan.Count != 10)
        {
            Malformed();
            return;
        }

        _art = scan.String(0);
        _custom = scan.String(9);
        _rect = new ZRect(scan.Int(1), scan.Int(2), scan.Int(3) + 1, scan.Int(4) + 1);
    }

    /// <summary>The rectangle the effect covers; a fog's becomes its mask's size when it runs.</summary>
    public ZRect Rect => _rect;

    /// <summary>The kind of effect: 0 waves, 1 light, 9 fog.</summary>
    public int EffectType => _type;

    /// <summary>The fourth number, which ScummVM reads and ignores.</summary>
    public int Unknown2 => _unk2;

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX((uint)SlotKey) is not null)
        {
            return true;
        }

        var renderManager = Engine.RenderManager;
        GraphicsEffect? effect = null;
        switch (_type)
        {
            case 0:
                {
                    var scan = CFormat.Scan(_custom, "%hu,%hu,%hu,%lf,%lf,%lf,");
                    if (scan.Count != 6)
                    {
                        MalformedCustom();
                        break;
                    }

                    // centre x, centre y and frames are uint16 passed as int16; the doubles as float
                    effect = new WaveEffect(Engine, (uint)SlotKey, _rect, _unk1 != 0, (short)scan.UShort(2), (short)scan.UShort(0), (short)scan.UShort(1),
                        (float)scan.Double(3), (float)scan.Double(4), (float)scan.Double(5));
                    break;
                }

            case 1:
                {
                    // a panorama's art is stored on its side: the point's coordinates come the other way round
                    var scan = CFormat.Scan(_art, "useart[%hu,%hu,%hu]");
                    if (scan.Count != 3)
                    {
                        Engine.Log.Debug("zvision.script", $"Malformed ActionRegion art string: {_art}");
                        break;
                    }

                    bool panorama = renderManager.RenderTable.State == RenderState.Panorama;
                    int aX = (short)scan.UShort(panorama ? 1 : 0);
                    int aY = (short)scan.UShort(panorama ? 0 : 1);
                    int aD = (short)scan.UShort(2);
                    var map = renderManager.MakeEffectMap(aX, aY, aD, _rect, out int minD, out int maxD);
                    effect = new LightEffect(Engine, (uint)SlotKey, _rect, _unk1 != 0, map, unchecked((sbyte)CFormat.Atoi(_custom)), unchecked((sbyte)minD), unchecked((sbyte)maxD));
                    break;
                }

            case 9:
                {
                    var scan = CFormat.Scan(_custom, "%hd,%d,%s");
                    if (scan.Count != 3)
                    {
                        MalformedCustom();
                        break;
                    }

                    // the art is the mask, and the rectangle becomes its size (for good: ScummVM changes the member)
                    var tempMask = renderManager.ReadImageToSurface(_art) ?? new Surface555(0, 0);
                    if (_rect.Width != tempMask.Width)
                    {
                        _rect = _rect.WithWidth(tempMask.Width);
                    }

                    if (_rect.Height != tempMask.Height)
                    {
                        _rect = _rect.WithHeight(tempMask.Height);
                    }

                    var map = RenderManager.MakeEffectMap(tempMask, 0);
                    effect = new FogEffect(Engine, (uint)SlotKey, _rect, _unk1 != 0, map, scan.String(2));
                    break;
                }
        }

        if (effect is not null)
        {
            ScriptManager.AddSideFX(new RegionEffect(Engine, (uint)SlotKey, effect, _delay));
            renderManager.AddEffect(effect);
        }

        return true;
    }

    private void MalformedCustom() => Engine.Log.Debug("zvision.script", $"Malformed ActionRegion custom string: {_custom}");

    public override void Dispose()
    {
        ScriptManager.KillSideFx((uint)SlotKey);
        base.Dispose();
    }
}

internal sealed class ActionRandom : ResultAction
{
    private readonly ValueSlot? _max;

    public ActionRandom(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "random", line)
    {
        if (CFormat.Scan(line, "%s") is { Count: 1 } scan)
        {
            _max = new ValueSlot(ScriptManager, scan.String(0));
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        ScriptManager.SetStateValue((uint)SlotKey, Engine.GetRandomNumber(_max!.GetValue()));
        return true;
    }
}

/// <summary>ActionRestoreGame: Grand Inquisitor's death screen restarts the game; the file it names (r.svr) is not read, as in ScummVM.</summary>
internal sealed class ActionRestoreGame : ResultAction
{
    public ActionRestoreGame(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "restore_game", line)
    {
        if (CFormat.Scan(line, "%s") is { Count: 1 } scan)
        {
            FileName = scan.String(0);
        }
        else
        {
            Malformed();
        }
    }

    public string FileName { get; } = string.Empty;

    public override bool Execute()
    {
        Engine.SaveManager.RestartGame();
        return false;
    }
}

internal sealed class ActionRotateTo : ResultAction
{
    private readonly int _toPos;
    private readonly int _time;

    public ActionRotateTo(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "rotate_to", line)
    {
        var scan = CFormat.Scan(line, "%d, %d");
        if (scan.Count != 2)
        {
            Malformed();
        }

        _toPos = scan.Count > 0 ? scan.Int(0) : 0;
        _time = scan.Count > 1 ? scan.Int(1) : 0;
    }

    /// <summary>Turning waits on frames; scripts run it through <see cref="ExecuteAsync"/>.</summary>
    public override bool Execute() => throw new InvalidOperationException("rotate_to waits on frames: use ExecuteAsync.");

    public override async ValueTask<bool> ExecuteAsync()
    {
        await Engine.RenderManager.RotateToAsync(_toPos, _time);
        return true;
    }
}

internal sealed class ActionSetPartialScreen : ResultAction
{
    private readonly int _x;
    private readonly int _y;
    private readonly string _fileName = string.Empty;
    private readonly int _backgroundColor;

    public ActionSetPartialScreen(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "set_partial_screen", line)
    {
        if (CFormat.Scan(line, "%u %u %24s %*u %d") is not { Count: 4 } scan)
        {
            Malformed();
            return;
        }

        _x = scan.Int(0);
        _y = scan.Int(1);
        _fileName = scan.String(2);
        _backgroundColor = scan.Int(3);
        if (_backgroundColor > 65535)
        {
            engine.Log.Warning("zvision.script", "Background color for ActionSetPartialScreen is bigger than a uint16");
        }
    }

    public override bool Execute()
    {
        var renderManager = Engine.RenderManager;
        if (Engine.GameId == ZVisionGameId.Nemesis)
        {
            // Nemesis: any colour means the colour of the image's top-left pixel is see-through
            if (_backgroundColor != 0)
            {
                renderManager.RenderImageToBackground(_fileName, _x, _y, 0, 0);
            }
            else
            {
                renderManager.RenderImageToBackground(_fileName, _x, _y);
            }
        }
        else if (_backgroundColor >= 0)
        {
            renderManager.RenderImageToBackground(_fileName, _x, _y, (uint)_backgroundColor);
        }
        else if (_backgroundColor == -2)
        {
            renderManager.RenderImageToBackground(_fileName, _x, _y, 0, 0);
        }
        else
        {
            renderManager.RenderImageToBackground(_fileName, _x, _y);
        }

        return true;
    }
}

internal sealed class ActionSetScreen : ResultAction
{
    private readonly string _fileName = string.Empty;

    public ActionSetScreen(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "set_screen", line)
    {
        if (CFormat.Scan(line, "%24s") is { Count: 1 } scan)
        {
            _fileName = scan.String(0);
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        Engine.RenderManager.SetBackgroundImage(_fileName);
        return true;
    }
}

internal sealed class ActionStop : ResultAction
{
    private readonly uint _key;

    public ActionStop(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "stop", line)
    {
        if (CFormat.Scan(line, "%u") is { Count: 1 } scan)
        {
            _key = scan.UInt(0);
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        ScriptManager.StopSideFx(_key);
        return true;
    }
}

/// <summary>ActionStreamVideo: a video the scripts wait for, with the subtitles of the .sub file beside it.</summary>
internal sealed class ActionStreamVideo : ResultAction
{
    private readonly ZRect _destRect;

    public ActionStreamVideo(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "streamvideo", line)
    {
        // the last two, flags and a skip-line setting, are not used
        if (CFormat.Scan(line, "%24s %u %u %u %u %u %u") is { Count: 7 } scan)
        {
            FileName = scan.String(0);
            _destRect = new ZRect(scan.Int(1), scan.Int(2), scan.Int(3) + 1, scan.Int(4) + 1);
        }
        else
        {
            Malformed();
        }
    }

    public string FileName { get; } = string.Empty;

    /// <summary>Playing waits on frames; scripts run it through <see cref="ExecuteAsync"/>.</summary>
    public override bool Execute() => throw new InvalidOperationException("streamvideo waits on frames: use ExecuteAsync.");

    public override async ValueTask<bool> ExecuteAsync()
    {
        // a video that is not there is skipped; the DVD's high-resolution MPEG-2 videos are not played
        if (!Engine.Files.Exists(FileName))
        {
            return true;
        }

        var decoder = Engine.LoadAnimation(FileName);
        string subName = SubtitleManager.SubtitleFileName(FileName);
        ushort sub = Engine.Files.Exists(subName) ? Engine.SubtitleManager.Create(subName) : (ushort)0;
        Engine.VideosPlayed.Add(FileName);
        Engine.MouseVisible = false;

        // WORKAROUND for a script bug: riding with Charon one way, the scripts stop the Hades
        // music, the other way not, so ScummVM pauses all the sound for the ride
        bool pauseBackgroundMusic = Engine.GameId == ZVisionGameId.GrandInquisitor && FileName is "hp3ea021.avi" or "hp4ea051.avi";
        if (pauseBackgroundMusic)
        {
            Engine.Mixer.PauseAll(true);
        }

        await Engine.PlayVideoAsync(decoder, _destRect, skippable: true, sub, ZRect.Empty);

        if (pauseBackgroundMusic)
        {
            Engine.Mixer.PauseAll(false);
        }

        Engine.MouseVisible = true;
        Engine.SubtitleManager.Destroy(sub);

        // two frames' delay keeps the previous scene from showing between videos and before a location change
        Engine.SetRenderDelay(2);
        return true;
    }
}

internal sealed class ActionSyncSound : ResultAction
{
    private readonly int _syncTo;
    private readonly string _fileName = string.Empty;

    public ActionSyncSound(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "syncsound", line)
    {
        if (CFormat.Scan(line, "%d %d %24s") is not { Count: 3 } scan)
        {
            Malformed();
            return;
        }

        _syncTo = scan.Int(0);
        _fileName = scan.String(2);
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX((uint)_syncTo) is { } effect && (effect.Type & ScriptingEffectType.Anim) != 0)
        {
            ScriptManager.AddSideFX(new SyncSoundEffect(Engine, (uint)SlotKey, _fileName, _syncTo));
        }

        return true;
    }
}

internal sealed class ActionTimer : ResultAction
{
    private readonly ValueSlot? _time;

    public ActionTimer(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "timer", line)
    {
        if (CFormat.Scan(line, "%s") is { Count: 1 } scan)
        {
            _time = new ValueSlot(ScriptManager, scan.String(0));
        }
        else
        {
            Malformed();
        }
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX((uint)SlotKey) is null)
        {
            ScriptManager.AddSideFX(new TimerEffect(Engine, (uint)SlotKey, _time!.GetValue()));
        }

        return true;
    }

    public override void Dispose()
    {
        ScriptManager.KillSideFx((uint)SlotKey);
        base.Dispose();
    }
}

/// <summary>ActionTtyText: text typed out into a rectangle of the background, a character at a time.</summary>
internal sealed class ActionTtyText : ResultAction
{
    private readonly string _fileName = string.Empty;
    private readonly ZRect _rect;
    private readonly int _delay;

    public ActionTtyText(ZVisionEngine engine, int slotKey, string line)
        : base(engine, slotKey, "ttytext", line)
    {
        if (CFormat.Scan(line, "%d %d %d %d %63s %u") is not { Count: 6 } scan)
        {
            Malformed();
            return;
        }

        _rect = new ZRect(scan.Int(0), scan.Int(1), scan.Int(2), scan.Int(3));
        _fileName = scan.String(4);
        _delay = scan.Int(5);
    }

    public override bool Execute()
    {
        if (ScriptManager.GetSideFX((uint)SlotKey) is null)
        {
            ScriptManager.AddSideFX(new TtyTextEffect(Engine, (uint)SlotKey, _fileName, _rect, _delay));
        }

        return true;
    }

    public override void Dispose()
    {
        ScriptManager.KillSideFx((uint)SlotKey);
        base.Dispose();
    }
}
