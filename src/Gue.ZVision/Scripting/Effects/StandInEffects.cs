namespace Gue.ZVision.Scripting.Effects;

// Until sound and text are ported (stages Z4 and Z6), the effects that would play or show
// something keep only their effect on the scripts' state, behaving as ScummVM's do when the file
// they name gives nothing to play: a sound that cannot be loaded ends at once, and text has
// nothing to type. Each later stage replaces these with the real effect.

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
