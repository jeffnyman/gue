namespace Gue.ZVision.Scripting.Effects;

// Until the renderer, sound and video are ported (stages Z2 to Z5), the effects that would show or
// play something keep only their effect on the scripts' state, behaving as ScummVM's do when the
// file they name gives nothing to play: a sound that cannot be loaded ends at once, an animation
// is a video with no frames, and text has nothing to type. Each later stage replaces these with
// the real effect.

/// <summary>
/// AnimationEffect (<c>animation_effect.cpp</c>) without the video: each play node starts (its
/// slot set to 1), reaches the end of its zero-length video on the next cycle, and loops or ends
/// (its slot set to 2) as the real one does. A loop count of 0 loops for ever.
/// </summary>
public sealed class AnimationEffect(ZVisionEngine engine, uint controlKey, string fileName, int mask, int frameRate, bool disposeAfterUse = true)
    : ScriptingEffect(engine, controlKey, ScriptingEffectType.Anim)
{
    private readonly List<PlayNode> _playList = [];

    public string FileName { get; } = fileName;

    public int Mask { get; } = mask;

    public int FrameRate { get; } = frameRate;

    public void AddPlayNode(int slot, int x, int y, int x2, int y2, int startFrame, int endFrame, int loops)
        => _playList.Add(new PlayNode { Slot = slot, Loop = loops, Start = startFrame, Stop = endFrame, CurrentFrame = -1, X = x, Y = y, X2 = x2, Y2 = y2 });

    public override bool Process(uint deltaTimeInMillis)
    {
        if (_playList.Count == 0)
        {
            return false;
        }

        var node = _playList[0];
        if (node.CurrentFrame == -1)
        {
            // the node is just beginning playback
            node.CurrentFrame = node.Start;
            if (node.Slot != 0)
            {
                ScriptManager.SetStateValue((uint)node.Slot, 1);
            }
        }
        else
        {
            // the end of the video: loop, or finish
            node.Loop--;
            if (node.Loop == 0)
            {
                if (node.Slot >= 0)
                {
                    ScriptManager.SetStateValue((uint)node.Slot, 2);
                }

                _playList.RemoveAt(0);
                return disposeAfterUse;
            }

            node.CurrentFrame = node.Start;
        }

        return false;
    }

    public override bool Stop()
    {
        if (_playList.Count > 0)
        {
            ScriptManager.SetStateValue((uint)_playList[0].Slot, 2);
        }

        _playList.Clear();

        // not removed: it may be played again
        return false;
    }

    public override void Dispose()
    {
        ScriptManager.SetStateValue(Key, 2);
        if (_playList.Count > 0)
        {
            ScriptManager.SetStateValue((uint)_playList[0].Slot, 2);
        }

        _playList.Clear();
        base.Dispose();
    }

    private sealed class PlayNode
    {
        public int Slot { get; init; }

        public int Loop { get; set; }

        public int Start { get; init; }

        public int Stop { get; init; }

        public int CurrentFrame { get; set; }

        public int X { get; init; }

        public int Y { get; init; }

        public int X2 { get; init; }

        public int Y2 { get; init; }
    }
}

/// <summary>MusicNodeBASE: an audio effect whose volume the attenuate and crossfade actions change.</summary>
public abstract class MusicEffectBase(ZVisionEngine engine, uint key) : ScriptingEffect(engine, key, ScriptingEffectType.Audio)
{
    public virtual void SetVolume(int volume)
    {
    }

    public virtual void SetFade(int time, int target)
    {
    }
}

/// <summary>
/// MusicNode (<c>music_effect.cpp</c>) as it is when its sound cannot be loaded: it never sets
/// its key to 1, stops on its first cycle and sets its key to 2 when removed.
/// </summary>
public class MusicEffect(ZVisionEngine engine, uint key, string fileName, bool loop, int volume) : MusicEffectBase(engine, key)
{
    public string FileName { get; } = fileName;

    public bool Loop { get; } = loop;

    public int Volume { get; private set; } = volume;

    public override void SetVolume(int volume) => Volume = volume;

    public override bool Process(uint deltaTimeInMillis) => Stop();

    public override void Dispose()
    {
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        base.Dispose();
    }
}

/// <summary>SyncSoundNode: a sound that ends when the animation it goes with does.</summary>
public sealed class SyncSoundEffect(ZVisionEngine engine, uint key, string fileName, int syncTo)
    : MusicEffect(engine, key, fileName, false, 255)
{
    public override bool Process(uint deltaTimeInMillis)
        => ScriptManager.GetSideFX((uint)syncTo) is null ? Stop() : base.Process(deltaTimeInMillis);
}

/// <summary>MusicMidiNode: a held MIDI note (Nemesis's flute and piano), 1 while it lasts.</summary>
public sealed class MusicMidiEffect : MusicEffectBase
{
    public MusicMidiEffect(ZVisionEngine engine, uint key, int program, int note, int volume)
        : base(engine, key)
    {
        Program = program;
        Note = note;
        Volume = volume;
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 1);
        }
    }

    public int Program { get; }

    public int Note { get; }

    public int Volume { get; private set; }

    public override void SetVolume(int volume) => Volume = volume;

    public override void Dispose()
    {
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        base.Dispose();
    }
}

/// <summary>PanTrackNode: keeps a sound's direction in step with the view; 1 while it lasts.</summary>
public sealed class PanTrackEffect : ScriptingEffect
{
    private readonly bool _resetMixerOnDelete;

    public PanTrackEffect(ZVisionEngine engine, uint key, uint slot, int pos, int mag, bool resetMixerOnDelete, bool staticScreen)
        : base(engine, key, ScriptingEffectType.PanTrack)
    {
        Slot = slot;
        Position = pos;
        Magnitude = mag;
        StaticScreen = staticScreen;
        _resetMixerOnDelete = resetMixerOnDelete;
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 1);
        }
    }

    public uint Slot { get; }

    public int Position { get; }

    public int Magnitude { get; }

    public bool StaticScreen { get; }

    public override void Dispose()
    {
        bool resetsSound = ScriptManager.GetSideFX(Slot) is { Type: ScriptingEffectType.Audio } && _resetMixerOnDelete;
        if (!resetsSound && Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        base.Dispose();
    }
}

/// <summary>DistortNode: the Sanitarium's warping view (Nemesis aj30); 1 while it lasts.</summary>
public sealed class DistortEffect : ScriptingEffect
{
    public DistortEffect(ZVisionEngine engine, uint key, int speed, float startAngle, float endAngle, float startLineScale, float endLineScale)
        : base(engine, key, ScriptingEffectType.Distort)
    {
        Speed = speed;
        (StartAngle, EndAngle, StartLineScale, EndLineScale) = (startAngle, endAngle, startLineScale, endLineScale);
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 1);
        }
    }

    public int Speed { get; }

    public float StartAngle { get; }

    public float EndAngle { get; }

    public float StartLineScale { get; }

    public float EndLineScale { get; }
}

/// <summary>RegionNode: a graphics effect (waves, light, fog) over part of the view, until killed.</summary>
public sealed class RegionEffect(ZVisionEngine engine, uint key, string art, string custom, int type, int delay)
    : ScriptingEffect(engine, key, ScriptingEffectType.Region)
{
    public string Art { get; } = art;

    public string Custom { get; } = custom;

    public int EffectType { get; } = type;

    public int Delay { get; } = delay;
}

/// <summary>ttyTextNode: text typed out a character at a time; 1 while it types, here with nothing to type.</summary>
public sealed class TtyTextEffect : ScriptingEffect
{
    public TtyTextEffect(ZVisionEngine engine, uint key, string fileName, int delay)
        : base(engine, key, ScriptingEffectType.TtyText)
    {
        FileName = fileName;
        Delay = delay;
        ScriptManager.SetStateValue(Key, 1);
    }

    public string FileName { get; }

    public int Delay { get; }

    public override bool Process(uint deltaTimeInMillis) => true;

    public override void Dispose()
    {
        ScriptManager.SetStateValue(Key, 2);
        base.Dispose();
    }
}
