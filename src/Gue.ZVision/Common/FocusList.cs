namespace Gue.ZVision.Common;

/// <summary>
/// FocusList (<c>common/focus_list.h</c>): the entries in the order they last had focus, the
/// most recent first.
/// </summary>
internal sealed class FocusList<T> : List<T>
    where T : IEquatable<T>
{
    /// <summary>set: the entry moved, or added, to the front; the others keep their order.</summary>
    public void Set(T currentFocus)
    {
        if (Count == 0)
        {
            Add(currentFocus);
        }
        else if (!this[0].Equals(currentFocus))
        {
            RemoveAll(e => e.Equals(currentFocus));
            Insert(0, currentFocus);
        }
    }

    /// <summary>remove: the entry taken out, if there; the others keep their order.</summary>
    public new void Remove(T value) => RemoveAll(e => e.Equals(value));

    public T Front => this[0];
}
