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
/// Where <see cref="BufferedInput"/> waits for keys: filled by the frontend and drained by the
/// interpreter, which awaits a key it does not have yet.
/// </summary>
internal interface IKeyQueue
{
    /// <summary>Adds a key, from the frontend.</summary>
    void Add(KeyPress key);

    /// <summary>Waits as long as it takes for the next key.</summary>
    ValueTask<KeyPress> TakeAsync();

    /// <summary>Waits up to <paramref name="timeout"/> for the next key; null if none came.</summary>
    ValueTask<KeyPress?> TryTakeAsync(TimeSpan timeout);
}

/// <summary>
/// The queue Rezrov's frontends use: the interpreter's thread blocks on it while the frontend's
/// thread runs on. Each wait finishes before it returns, so it suits a frontend with a thread of
/// its own, and tests that queue their keys first.
/// </summary>
internal sealed class BlockingKeyQueue : IKeyQueue
{
    private readonly BlockingCollection<KeyPress> _keys = [];

    public void Add(KeyPress key) => _keys.Add(key);

    public ValueTask<KeyPress> TakeAsync() => new(_keys.Take());

    public ValueTask<KeyPress?> TryTakeAsync(TimeSpan timeout) => new(_keys.TryTake(out var key, timeout) ? key : null);
}
