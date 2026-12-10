using Gue.Core.Hosting;
using Gue.ZMachine.Input;
using Gue.ZMachine.Text;

namespace Gue.ZMachine;

/// <summary>What the interpreter is waiting for when it hands control back.</summary>
internal enum InterpreterWait
{
    /// <summary>Not started yet, or running.</summary>
    None,

    /// <summary>A command, for the read opcode, from a frontend with no screen.</summary>
    Line,

    /// <summary>A single key, for read_char, from a frontend with no screen.</summary>
    Key,

    /// <summary>Keys on the screen: the line being typed, a key the game reads, or [MORE].</summary>
    Keys,

    /// <summary>The game quit, or the interpreter stopped on an error.</summary>
    Ended,
}

/// <summary>
/// The interpreter's input as the engine's tick hands it over. The interpreter reads its input by
/// awaiting it; when it has none, the await hands control back to the engine through the
/// <see cref="FrameScheduler"/>, and the engine's next tick, with whatever the player gave in the
/// meantime, picks it up again. Nothing runs on another thread, so the page in a browser, which
/// has none to give, plays it as the window does, and a headless run is as deterministic as the
/// interpreter itself.
/// </summary>
/// <remarks>
/// <para>
/// With a screen, it is the queue <see cref="BufferedInput"/> takes keys from, and the editing and
/// echo of a line are <see cref="BufferedInput"/>'s, a key at a time. Before a key reaches the
/// game, every page the screen put up behind a [MORE], and the title screen, is taken down by a
/// key of its own, in the order they went up (<see cref="IsShowingPage"/>).
/// </para>
/// <para>
/// Without a screen, it is the input itself, given whole commands, as Rezrov's <c>--run</c> reads
/// them from a pipe.
/// </para>
/// </remarks>
internal sealed class TickInput(FrameScheduler scheduler, UnicodeTranslationTable extraCharacters) : IInput, IKeyQueue
{
    private readonly Queue<KeyPress> _keys = new();
    private string? _line;
    private ushort? _key;

    /// <summary>What the interpreter waits for, read between ticks.</summary>
    public InterpreterWait Waiting { get; private set; }

    /// <summary>What the read opcode asked for, while <see cref="Waiting"/> is a line.</summary>
    public LineInputRequest? LineRequest { get; private set; }

    /// <summary>
    /// [zm 7.1.1.1] Shows a command as it is given, which is the frontend's to do: the characters
    /// typed after any the game had already shown.
    /// </summary>
    public Action<IReadOnlyList<ushort>>? Echo { get; init; }

    /// <summary>Whether a page is up that a key takes down before the game gets one.</summary>
    public Func<bool>? IsShowingPage { get; init; }

    /// <summary>Takes down the page that is up.</summary>
    public Action? TakeDownPage { get; init; }

    /// <summary>The keys given and not yet taken.</summary>
    public int Pending => _keys.Count;

    /// <summary>Without a screen, there is no clock to time input by.</summary>
    public bool SupportsTimedInput => false;

    /// <summary>Gives a key, from the engine.</summary>
    public void Add(KeyPress key) => _keys.Enqueue(key);

    /// <summary>Gives the command the interpreter waits for, without a screen.</summary>
    public void GiveLine(string text)
    {
        if (Waiting != InterpreterWait.Line)
        {
            throw new InvalidOperationException("The interpreter is not reading a line.");
        }

        _line = text;
    }

    /// <summary>Gives the key the interpreter waits for, as ZSCII, without a screen.</summary>
    public void GiveKey(ushort zscii)
    {
        if (Waiting != InterpreterWait.Key)
        {
            throw new InvalidOperationException("The interpreter is not reading a key.");
        }

        _key = zscii;
    }

    public async ValueTask<KeyPress> TakeAsync()
    {
        await TakeDownPagesAsync();
        while (_keys.Count == 0)
        {
            await WaitAsync(InterpreterWait.Keys);
        }

        return _keys.Dequeue();
    }

    public async ValueTask<KeyPress?> TryTakeAsync(TimeSpan timeout)
    {
        // [zm 10.5.3] the interval starts once the pages are down and the game is the one waiting
        await TakeDownPagesAsync();
        var until = scheduler.Now + timeout;
        while (_keys.Count == 0)
        {
            if (scheduler.Now >= until)
            {
                return null;
            }

            await WaitAsync(InterpreterWait.Keys);
        }

        return _keys.Dequeue();
    }

    async ValueTask<LineInput> IInput.ReadLineAsync(LineInputRequest request)
    {
        LineRequest = request;
        while (_line is null)
        {
            await WaitAsync(InterpreterWait.Line);
        }

        string text = _line;
        _line = null;
        LineRequest = null;

        var typed = new List<ushort>(request.Initial);
        foreach (var character in text)
        {
            if (typed.Count >= request.MaxLength)
            {
                break;
            }

            // [zm 10.7] a character with no ZSCII code is as if it had not been typed
            if (Zscii.FromUnicode(character, extraCharacters) is { } zscii)
            {
                typed.Add(zscii);
            }
        }

        Echo?.Invoke(typed[request.Initial.Count..]);
        return new LineInput(typed, Zscii.Newline);
    }

    async ValueTask<ushort> IInput.ReadKeyAsync(InputTimer? timer)
    {
        while (_key is null)
        {
            await WaitAsync(InterpreterWait.Key);
        }

        ushort key = _key.Value;
        _key = null;
        return key;
    }

    // [zm 8.4.1] each page behind a [MORE], and the title screen, waits for a key of its own; a
    // whole command is not a key, and is passed over, as a wait for any key passes it over
    private async ValueTask TakeDownPagesAsync()
    {
        while (IsShowingPage?.Invoke() == true)
        {
            while (_keys.Count == 0)
            {
                await WaitAsync(InterpreterWait.Keys);
            }

            if (_keys.Dequeue().Command is null)
            {
                TakeDownPage?.Invoke();
            }
        }
    }

    // hands control back to the engine until its next tick
    private async ValueTask WaitAsync(InterpreterWait waiting)
    {
        Waiting = waiting;
        await scheduler.Yield();
        Waiting = InterpreterWait.None;
    }
}
