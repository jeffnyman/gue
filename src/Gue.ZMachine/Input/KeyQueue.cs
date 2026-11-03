using System.Collections.Concurrent;

namespace Gue.ZMachine.Input;

/// <summary>
/// One thing a frontend gives the interpreter: a key as ZSCII, a click with its position, or a
/// whole command.
/// </summary>
/// <param name="Zscii">The key, or for a click its click character; 0 for a command.</param>
/// <param name="Click">Where a click was, or null.</param>
/// <param name="Command">A command to enter whole, or null.</param>
internal readonly record struct KeyPress(ushort Zscii, MouseClick? Click, string? Command);

/// <summary>
/// Where <see cref="BufferedInput"/> waits for keys: filled by the frontend and drained on the
/// interpreter's thread.
/// </summary>
internal interface IKeyQueue
{
    /// <summary>Adds a key, from the frontend.</summary>
    void Add(KeyPress key);

    /// <summary>Waits as long as it takes for the next key.</summary>
    KeyPress Take();

    /// <summary>Waits up to <paramref name="timeout"/> for the next key; false if none came.</summary>
    bool TryTake(out KeyPress key, TimeSpan timeout);
}

/// <summary>
/// The queue Rezrov's frontends use: the interpreter's thread blocks on it while the frontend's
/// thread runs on.
/// </summary>
internal sealed class BlockingKeyQueue : IKeyQueue
{
    private readonly BlockingCollection<KeyPress> _keys = [];

    public void Add(KeyPress key) => _keys.Add(key);

    public KeyPress Take() => _keys.Take();

    public bool TryTake(out KeyPress key, TimeSpan timeout) => _keys.TryTake(out key, timeout);
}
