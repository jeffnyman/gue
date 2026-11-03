using Gue.ZMachine.Execution;
using Gue.ZMachine.Input;
using Gue.ZMachine.Text;

namespace Gue.ZMachine;

/// <summary>What the interpreter is waiting for when it hands control back.</summary>
internal enum InterpreterWait
{
    /// <summary>Not started yet.</summary>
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
/// The interpreter on a thread of its own, run as a coroutine. The interpreter reads its input by
/// blocking, as Rezrov's frontends expect; GUE's engines are stepped by the host and never block.
/// So the interpreter runs on this thread, and only one side ever runs at a time: the engine
/// resumes it and waits, and it runs until it wants input, then hands control back and waits in
/// turn. The input it asked for is given before it is resumed again. Nothing runs concurrently,
/// so a headless run is as deterministic as the interpreter itself.
/// </summary>
/// <remarks>
/// It is the interpreter's input in either of two ways. With a screen, it is the queue
/// <see cref="BufferedInput"/> takes keys from, and the editing and echo of a line are
/// <see cref="BufferedInput"/>'s, a key at a time. Without one, it is the input itself, given
/// whole commands, as Rezrov's <c>--run</c> reads them from a pipe.
/// </remarks>
internal sealed class InterpreterThread(UnicodeTranslationTable extraCharacters) : IInput, IKeyQueue, IDisposable
{
    private readonly SemaphoreSlim _resume = new(0, 1);
    private readonly SemaphoreSlim _yielded = new(0, 1);
    private readonly Queue<KeyPress> _keys = new();
    private Thread? _thread;
    private bool _stopping;
    private LineInput? _line;
    private ushort _key;

    /// <summary>What the interpreter waits for, read only while it is not running.</summary>
    public InterpreterWait Waiting { get; private set; }

    /// <summary>What the read opcode asked for, while <see cref="Waiting"/> is a line.</summary>
    public LineInputRequest? LineRequest { get; private set; }

    /// <summary>
    /// While <see cref="Waiting"/> is for keys: how long the wait may last before the game's timer
    /// runs, or null for as long as it takes.
    /// </summary>
    public TimeSpan? Timeout { get; private set; }

    /// <summary>
    /// [zm 7.1.1.1] Shows a command as it is given, which is the frontend's to do: the characters
    /// typed after any the game had already shown.
    /// </summary>
    public Action<IReadOnlyList<ushort>>? Echo { get; init; }

    /// <summary>The error the interpreter stopped on, or null when the game quit or is running.</summary>
    public Exception? Failure { get; private set; }

    /// <summary>Whether the interpreter's thread is still there, waiting or running.</summary>
    public bool IsAlive => _thread?.IsAlive ?? false;

    /// <summary>The keys given and not yet taken.</summary>
    public int Pending => _keys.Count;

    /// <summary>Without a screen, there is no clock to time input by.</summary>
    public bool SupportsTimedInput => false;

    /// <summary>Starts the interpreter and returns when it first wants input or ends.</summary>
    public void Start(Interpreter interpreter)
    {
        if (_thread is not null)
        {
            throw new InvalidOperationException("The interpreter has already started.");
        }

        _thread = new Thread(() => Body(interpreter)) { IsBackground = true, Name = "Z-machine interpreter" };
        _thread.Start();
        _yielded.Wait();
    }

    /// <summary>Gives the command the interpreter waits for and runs it until it wants input again.</summary>
    public void GiveLine(string text)
    {
        if (Waiting != InterpreterWait.Line || LineRequest is not { } request)
        {
            throw new InvalidOperationException("The interpreter is not reading a line.");
        }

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

        _line = new LineInput(typed, Zscii.Newline);
        Echo?.Invoke(typed[request.Initial.Count..]);
        Resume();
    }

    /// <summary>Gives the key the interpreter waits for, as ZSCII, and runs it until it wants input again.</summary>
    public void GiveKey(ushort zscii)
    {
        if (Waiting != InterpreterWait.Key)
        {
            throw new InvalidOperationException("The interpreter is not reading a key.");
        }

        _key = zscii;
        Resume();
    }

    /// <summary>
    /// Runs the interpreter while it waits for keys: with keys given, until it has taken them all
    /// and wants more; with none, it gives up its timed wait and runs the game's timer.
    /// </summary>
    public void Resume()
    {
        _resume.Release();
        _yielded.Wait();
    }

    /// <summary>Gives a key, from the engine, while the interpreter is not running.</summary>
    public void Add(KeyPress key) => _keys.Enqueue(key);

    KeyPress IKeyQueue.Take()
    {
        while (_keys.Count == 0)
        {
            Yield(InterpreterWait.Keys, null);
        }

        return _keys.Dequeue();
    }

    bool IKeyQueue.TryTake(out KeyPress key, TimeSpan timeout)
    {
        // resumed with nothing given means the time ran out
        if (_keys.Count == 0)
        {
            Yield(InterpreterWait.Keys, timeout);
        }

        return _keys.TryDequeue(out key);
    }

    LineInput IInput.ReadLine(LineInputRequest request)
    {
        LineRequest = request;
        Yield(InterpreterWait.Line, null);
        LineRequest = null;
        return _line!;
    }

    ushort IInput.ReadKey(InputTimer? timer)
    {
        Yield(InterpreterWait.Key, null);
        return _key;
    }

    /// <summary>Unwinds an interpreter left waiting for input, so its thread ends.</summary>
    public void Dispose()
    {
        if (_thread is { IsAlive: true } && Waiting is not (InterpreterWait.None or InterpreterWait.Ended))
        {
            _stopping = true;
            _resume.Release();
            _thread.Join(TimeSpan.FromSeconds(5));
        }

        _resume.Dispose();
        _yielded.Dispose();
    }

    // on the interpreter's thread: hand control back, and wait to be given it again
    private void Yield(InterpreterWait waiting, TimeSpan? timeout)
    {
        Waiting = waiting;
        Timeout = timeout;
        _yielded.Release();
        _resume.Wait();
        if (_stopping)
        {
            throw new StoppedException();
        }
    }

    private void Body(Interpreter interpreter)
    {
        try
        {
            interpreter.Run();
        }
        catch (StoppedException)
        {
            return;
        }
        catch (Exception e)
        {
            Failure = e;
        }
        finally
        {
            interpreter.Streams.Flush();
        }

        Waiting = InterpreterWait.Ended;
        _yielded.Release();
    }

    /// <summary>Thrown into the interpreter's thread to end it when the engine is disposed.</summary>
    private sealed class StoppedException : Exception;
}
