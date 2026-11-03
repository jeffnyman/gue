using Gue.ZVision.Detection;

namespace Gue.ZVision.Scripting.Effects;

/// <summary>
/// A countdown, port of ScummVM's <c>TimerNode</c> (<c>zvision/scripting/effects/timer_effect.cpp</c>):
/// its key is 1 while it runs and 2 when it is done. Nemesis counts in seconds, Grand Inquisitor
/// in hundredths. A timer stopped early leaves the time it had left in its key.
/// </summary>
internal sealed class TimerEffect : ScriptingEffect
{
    private int _timeLeft;

    public TimerEffect(ZVisionEngine engine, uint key, int time)
        : base(engine, key, ScriptingEffectType.Timer)
    {
        _timeLeft = engine.GameId switch
        {
            ZVisionGameId.Nemesis => time * 1000,
            ZVisionGameId.GrandInquisitor => time * 100,
            _ => 0,
        };

        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 1);
        }
    }

    /// <summary>What is left, in milliseconds.</summary>
    public int TimeLeft => _timeLeft;

    public override bool Process(uint deltaTimeInMillis)
    {
        _timeLeft -= (int)deltaTimeInMillis;
        return _timeLeft <= 0 && Stop();
    }

    public override bool Stop()
    {
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        return true;
    }

    public override void Dispose()
    {
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        int timeLeft = _timeLeft / (Engine.GameId == ZVisionGameId.Nemesis ? 1000 : 100);
        if (timeLeft > 0)
        {
            // stopped or killed before its time
            ScriptManager.SetStateValue(Key, timeLeft);
        }

        base.Dispose();
    }
}
