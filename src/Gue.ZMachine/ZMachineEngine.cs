using System.Text;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.ZMachine.Blorb;
using Gue.ZMachine.Detection;
using Gue.ZMachine.Execution;
using Gue.ZMachine.Screen;
using Gue.ZMachine.Text;

namespace Gue.ZMachine;

/// <summary>
/// Plays a Z-code story: Rezrov's interpreter, run on its own thread as a coroutine
/// (<see cref="InterpreterThread"/>), given the player's commands by the tick. For now it is
/// headless: the game's text goes to <see cref="Transcript"/>, as Rezrov's <c>--run</c> writes it,
/// and the screen it is drawn on comes later.
/// </summary>
/// <remarks>
/// Commands come from the keyboard, a line at a time, or from <see cref="Type"/>, which queues
/// them as a test or a script would type them. A game reading a key at a time gets the
/// characters of a typed command one by one and then its return.
/// </remarks>
public sealed class ZMachineEngine(IHost host, IGameContainer game, ZMachineDetectedGame detected) : Engine(host, game, detected)
{
    private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / 60);

    private readonly StringWriter _transcript = new() { NewLine = "\n" };
    private readonly Queue<string> _commands = new();
    private readonly Queue<ushort> _keys = new();
    private readonly StringBuilder _typing = new();
    private InterpreterThread? _thread;
    private UnicodeTranslationTable? _extraCharacters;
    private Interpreter? _interpreter;

    public new ZMachineDetectedGame Detected => detected;

    /// <summary>Everything the game has printed, in the order printed.</summary>
    public string Transcript => _transcript.ToString();

    /// <summary>The interpreter, once initialised.</summary>
    public Interpreter Interpreter => _interpreter ?? throw new InvalidOperationException("The engine is not initialised.");

    /// <summary>What the interpreter waits for between ticks.</summary>
    public InterpreterWait Waiting => _thread?.Waiting ?? InterpreterWait.None;

    /// <summary>The error the interpreter stopped on, or null.</summary>
    public Exception? Failure => _thread?.Failure;

    /// <summary>Whether the interpreter's thread is alive, for the tests.</summary>
    internal bool ThreadIsAlive => _thread?.IsAlive ?? false;

    /// <summary>The command being typed on the keyboard, not yet entered.</summary>
    public string Typing => _typing.ToString();

    public override void Initialize()
    {
        var memory = new ZMemory(Game.ReadAllBytes(detected.StoryFile));
        var header = new StoryHeader(memory);
        _extraCharacters = UnicodeTranslationTable.ForStory(header, memory);
        // headless, a command is echoed into the transcript after its prompt, as Rezrov's --run
        // echoes the commands it reads from a pipe
        var echo = new TextWriterOutput(_transcript, header, memory);
        _thread = new InterpreterThread(_extraCharacters)
        {
            Echo = typed =>
            {
                foreach (var zscii in typed)
                {
                    echo.Print(zscii);
                }

                echo.Print(Zscii.Newline);
            },
        };

        // [zm 2.4] the host's seed makes the game's random numbers the same every run
        var random = Host.RandomSeed is { } seed ? new RandomGenerator(seed) : new RandomGenerator();
        _interpreter = new Interpreter(memory, new TextWriterScreen(_transcript), _thread, random);

        if (detected.BlorbFile is { } blorb)
        {
            try
            {
                _interpreter.UseResources(BlorbFile.Read(Game.ReadAllBytes(blorb)));
            }
            catch (InvalidDataException e)
            {
                // [blorb 6] complain, then carry on without it
                Host.Log.Warning("zmachine", $"Ignoring {blorb}: {e.Message}");
            }
        }

        Host.Graphics.SetTitle(detected.Title);
    }

    /// <summary>Queues a command, as if typed and entered.</summary>
    public void Type(string command) => _commands.Enqueue(command);

    public override TickResult Tick(TimeSpan elapsed)
    {
        var thread = _thread ?? throw new InvalidOperationException("The engine is not initialised.");
        while (Host.Input.TryRead(out var input))
        {
            if (input.Type == InputEventType.Quit)
            {
                return TickResult.Quit;
            }

            if (input.Type == InputEventType.KeyDown)
            {
                KeyDown(input);
            }
        }

        if (thread.Waiting == InterpreterWait.None)
        {
            thread.Start(Interpreter);
        }

        // as much as the input given lets it run: every queued command is played in this tick
        while (true)
        {
            if (thread.Waiting == InterpreterWait.Line && _commands.TryDequeue(out var command))
            {
                thread.GiveLine(command);
            }
            else if (thread.Waiting == InterpreterWait.Key && NextKey() is { } key)
            {
                thread.GiveKey(key);
            }
            else
            {
                break;
            }
        }

        if (thread.Waiting != InterpreterWait.Ended)
        {
            return TickResult.After(Frame);
        }

        if (thread.Failure is { } failure)
        {
            Host.Log.Error("zmachine", $"Stopped after {Interpreter.InstructionsExecuted} instructions: {failure.Message}");
        }

        return TickResult.Quit;
    }

    public override void Dispose()
    {
        _thread?.Dispose();
        _transcript.Dispose();
        base.Dispose();
    }

    // a key typed on the keyboard: a game reading keys gets it at once, one reading a line has it edited in
    private void KeyDown(InputEvent input)
    {
        if (_thread?.Waiting == InterpreterWait.Key)
        {
            if (ZsciiOf(input) is { } zscii)
            {
                _keys.Enqueue(zscii);
            }

            return;
        }

        switch (input.Key)
        {
            case Key.Return:
                _commands.Enqueue(_typing.ToString());
                _typing.Clear();
                break;
            case Key.Backspace when _typing.Length > 0:
                _typing.Length--;
                break;
            default:
                if (input.Ascii >= ' ' && input.Ascii != (char)127)
                {
                    _typing.Append(input.Ascii);
                }

                break;
        }
    }

    // a key read: one pressed, or else the next character of a queued command, and its return
    private ushort? NextKey()
    {
        if (_keys.TryDequeue(out var key))
        {
            return key;
        }

        if (!_commands.TryDequeue(out var command))
        {
            return null;
        }

        foreach (var character in command)
        {
            if (Zscii.FromUnicode(character, _extraCharacters!) is { } zscii)
            {
                _keys.Enqueue(zscii);
            }
        }

        _keys.Enqueue(Zscii.Newline);
        return _keys.Dequeue();
    }

    /// <summary>[zm 10.7] The ZSCII code a key reads as, or null for one with none.</summary>
    private static ushort? ZsciiOf(InputEvent input) => input.Key switch
    {
        Key.Return => Zscii.Newline,
        Key.Backspace or Key.Delete => Zscii.Delete,
        Key.Escape => Zscii.Escape,
        Key.Up => Zscii.CursorUp,
        Key.Down => Zscii.CursorDown,
        Key.Left => Zscii.CursorLeft,
        Key.Right => Zscii.CursorRight,
        >= Key.F1 and <= Key.F12 => (ushort)(Zscii.F1 + (input.Key - Key.F1)),
        _ when input.Ascii is >= ' ' and <= '~' => input.Ascii,
        _ => null,
    };
}
