using Gue.ZVision.Graphics;

namespace Gue.ZVision.Scripting.Effects;

/// <summary>
/// RegionNode (<c>zvision/scripting/effects/region_effect.cpp</c>): keeps a graphics effect (waves,
/// light, fog) over part of the view going, moving it on a step every <c>delay</c> milliseconds,
/// until killed; then the effect goes from the render manager with it.
/// </summary>
internal sealed class RegionEffect(ZVisionEngine engine, uint key, GraphicsEffect? effect, uint delay)
    : ScriptingEffect(engine, key, ScriptingEffectType.Region)
{
    private int _timeLeft;

    /// <summary>The graphics effect it moves on.</summary>
    public GraphicsEffect? Effect { get; } = effect;

    /// <summary>Milliseconds between steps.</summary>
    public uint Delay { get; } = delay;

    /// <summary>RegionNode::process: the timer counts down; at zero the effect takes a step and it starts again. Never over.</summary>
    public override bool Process(uint deltaTimeInMillis)
    {
        _timeLeft -= (int)deltaTimeInMillis;
        if (_timeLeft <= 0)
        {
            _timeLeft = (int)Delay;
            Effect?.Update();
        }

        return false;
    }

    /// <summary>The destructor: the render manager deletes the effect drawn under this key.</summary>
    public override void Dispose()
    {
        Engine.RenderManager.DeleteEffect(Key);
        base.Dispose();
    }
}
