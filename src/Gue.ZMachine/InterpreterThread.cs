using Gue.ZMachine.Execution;
using Gue.ZMachine.Input;
using Gue.ZMachine.Text;

namespace Gue.ZMachine;

/// <summary>What the interpreter is waiting for when it hands control back.</summary>
public enum InterpreterWait
{
    /// <summary>Not started yet.</summary>
    None,

    /// <summary>A command, for the read opcode.</summary>
    Line,

    /// <summary>A single key, for read_char.</summary>
    Key,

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
internal sealed class InterpreterThread(UnicodeTranslationTable extraCharacters) : IInput, IDisposable
{
    private readonly SemaphoreSlim _resume = new(0, 1);
    private readonly SemaphoreSlim _yielded = new(0, 1);
    private Thread? _thread;
    private bool _stopping;
    private LineInput? _line;
    private ushort _key;

    /// <summary>What the interpreter waits for, read only while it is not running.</summary>
    public InterpreterWait Waiting { get; private set; }

    /// <summary>What the read opcode asked for, while <see cref="Waiting"/> is a line.</summary>
    public LineInputRequest? LineRequest { get; private set; }

    /// <summary>
    /// [zm 7.1.1.1] Shows a command as it is given, which is the frontend's to do: the characters
    /// typed after any the game had already shown.
    /// </summary>
    public Action<IReadOnlyList<ushort>>? Echo { get; init; }

    /// <summary>The error the interpreter stopped on, or null when the game quit or is running.</summary>
    public Exception? Failure { get; private set; }

    /// <summary>Whether the interpreter's thread is still there, waiting or running.</summary>
    public bool IsAlive => _thread?.IsAlive ?? false;

    /// <summary>Not yet: the interpreter's timer would need the host's clock, which comes with the screen.</summary>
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

    LineInput IInput.ReadLine(LineInputRequest request)
    {
        LineRequest = request;
        Yield(InterpreterWait.Line);
        LineRequest = null;
        return _line!;
    }

    ushort IInput.ReadKey(InputTimer? timer)
    {
        Yield(InterpreterWait.Key);
        return _key;
    }

    /// <summary>Unwinds an interpreter left waiting for input, so its thread ends.</summary>
    public void Dispose()
    {
        if (_thread is { IsAlive: true } && Waiting is InterpreterWait.Line or InterpreterWait.Key)
        {
            _stopping = true;
            _resume.Release();
            _thread.Join(TimeSpan.FromSeconds(5));
        }

        _resume.Dispose();
        _yielded.Dispose();
    }

    private void Resume()
    {
        _resume.Release();
        _yielded.Wait();
    }

    // on the interpreter's thread: hand control back, and wait to be given it again
    private void Yield(InterpreterWait waiting)
    {
        Waiting = waiting;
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
