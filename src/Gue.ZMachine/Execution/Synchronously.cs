namespace Gue.ZMachine.Execution;

/// <summary>
/// Takes the result of an awaited operation that is expected to have finished already: the
/// machine's waits are awaits, and a caller with nothing to wait on (a test, a script, a nested
/// interrupt routine) has every answer at hand, so nothing it runs ever has to stop.
/// </summary>
internal static class Synchronously
{
    /// <summary>The result, or an error saying the machine stopped to wait where it cannot.</summary>
    public static T Result<T>(ValueTask<T> task) =>
        task.IsCompleted
            ? task.GetAwaiter().GetResult()
            : throw new InvalidOperationException("The machine stopped to wait for the player where nothing can wait; await the asynchronous form instead.");
}
