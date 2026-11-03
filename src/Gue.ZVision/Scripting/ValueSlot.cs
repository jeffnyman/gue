namespace Gue.ZVision.Scripting;

/// <summary>
/// A number in a script argument, or with square brackets the state value it is the key of:
/// ScummVM's <c>ValueSlot</c>. Values are 16-bit, as the original's were.
/// </summary>
internal sealed class ValueSlot
{
    private readonly ScriptManager _scriptManager;
    private readonly short _value;
    private readonly bool _slot;

    public ValueSlot(ScriptManager scriptManager, string slotValue)
    {
        _scriptManager = scriptManager;
        int bracket = slotValue.IndexOf('[');
        _slot = bracket >= 0;
        _value = (short)CFormat.Atoi(_slot ? slotValue[(bracket + 1)..] : slotValue);
    }

    public short GetValue()
    {
        if (!_slot)
        {
            return _value;
        }

        return _value >= 0 ? (short)_scriptManager.GetStateValue((uint)_value) : (short)0;
    }

    public override string ToString() => _slot ? $"[{_value}]" : _value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
