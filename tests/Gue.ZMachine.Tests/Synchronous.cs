using Gue.ZMachine.Execution;
using Gue.ZMachine.Input;
using Gue.ZMachine.Streams;

namespace Gue.ZMachine.Tests;

/// <summary>
/// The machine's awaited calls, for tests that have every key and file ready beforehand: each
/// must finish without waiting, and fails the test if it would have.
/// </summary>
internal static class Synchronous
{
    public static LineInput ReadLine(this IInput input, LineInputRequest request) => Synchronously.Result(input.ReadLineAsync(request));

    public static ushort ReadKey(this IInput input, InputTimer? timer) => Synchronously.Result(input.ReadKeyAsync(timer));

    public static ushort WaitForAnyKey(this BufferedInput input) => Synchronously.Result(input.WaitForAnyKeyAsync());

    public static StreamSelection Select(this OutputStreams streams, int stream, ushort table, int? lineWidth = null) =>
        Synchronously.Result(streams.SelectAsync(stream, table, lineWidth));

    public static bool SyncWithHeader(this OutputStreams streams) => Synchronously.Result(streams.SyncWithHeaderAsync());

    /// <summary>Waits for an operation that must already have finished.</summary>
    public static void Wait(ValueTask task) => Synchronously.Result(Finished(task));

    /// <summary>A timer whose interrupt answers at once.</summary>
    public static InputTimer Timer(int tenthsOfSeconds, Func<bool> interrupt) => new(tenthsOfSeconds, () => new(interrupt()));

    private static async ValueTask<bool> Finished(ValueTask task)
    {
        await task;
        return true;
    }
}
