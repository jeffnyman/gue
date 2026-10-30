namespace Gue.ZVision.Scripting.Effects;

// Until text is ported (stage Z6), the effect that would show it keeps only its effect on the
// scripts' state, behaving as ScummVM's does when the file it names gives nothing to type.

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
