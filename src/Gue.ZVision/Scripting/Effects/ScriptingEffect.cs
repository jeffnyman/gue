namespace Gue.ZVision.Scripting.Effects;

/// <summary>ScriptingEffect::ScriptingEffectType: bits, so the kill action can name several.</summary>
[Flags]
internal enum ScriptingEffectType
{
    Anim = 1,
    Audio = 2,
    Distort = 4,
    PanTrack = 8,
    Region = 16,
    Timer = 32,
    TtyText = 64,
    Unknown = 128,
    All = 255,
}

/// <summary>
/// Something a script started that goes on over the following cycles (a timer, a sound, an
/// animation): ScummVM's <c>ScriptingEffect</c> (<c>zvision/scripting/scripting_effect.h</c>).
/// The script manager runs <see cref="Process"/> every cycle and removes the effect when it
/// returns true; <see cref="Dispose"/> is the C++ destructor, which is where most effects set
/// their state key to 2, "finished".
/// </summary>
internal abstract class ScriptingEffect(ZVisionEngine engine, uint key, ScriptingEffectType type) : IDisposable
{
    protected ZVisionEngine Engine { get; } = engine;

    protected ScriptManager ScriptManager => Engine.ScriptManager;

    public uint Key { get; } = key;

    public ScriptingEffectType Type { get; } = type;

    /// <summary>Advances the effect; true when it is over and should be removed.</summary>
    public virtual bool Process(uint deltaTimeInMillis) => false;

    /// <summary>Asked to stop: true when it should then be removed.</summary>
    public virtual bool Stop() => true;

    /// <summary>Killed: removed whatever it is doing.</summary>
    public virtual void Kill()
    {
    }

    /// <summary>The destructor.</summary>
    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
    }
}
