using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.ZMachine.Blorb;
using Gue.ZMachine.Detection;
using Gue.ZMachine.Execution;
using Gue.ZMachine.Graphics;
using Gue.ZMachine.Input;
using Gue.ZMachine.Screen;
using Gue.ZMachine.Text;

namespace Gue.ZMachine;

/// <summary>
/// Plays a Z-code story: Rezrov's interpreter, run on its own thread as a coroutine
/// (<see cref="InterpreterThread"/>), given the player's keys by the tick, on the screen Rezrov's
/// graphical program draws (<see cref="ScreenPainter"/>).
/// </summary>
/// <remarks>
/// <para>
/// Keys come from the keyboard, and the line being typed is edited and echoed on the screen by
/// <see cref="BufferedInput"/>, as in Rezrov. <see cref="Type"/> queues commands as a test or a
/// script types them: a key at a time, with the return, and with any [MORE] in the way dismissed
/// first. Saves are Quetzal files in the host's save store, named at the game's own prompt
/// (<see cref="SaveFiles"/>).
/// </para>
/// <para>
/// With <see cref="TextOnly"/> there is no screen: the game's text goes to
/// <see cref="Transcript"/> as Rezrov's <c>--run</c> writes it, each command echoed after its
/// prompt.
/// </para>
/// </remarks>
internal sealed class ZMachineEngine(IHost host, IGameContainer game, ZMachineDetectedGame detected) : Engine(host, game, detected)
{
    /// <summary>The grid the game is laid out in, before version 6: the PC's 80 by 25.</summary>
    public const int Columns = 80;

    public const int Rows = 25;

    private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / 60);

    /// <summary>Two clicks on one cell this close together are a double click.</summary>
    private static readonly TimeSpan DoubleClickTime = TimeSpan.FromMilliseconds(500);

    private readonly StringWriter _transcript = new() { NewLine = "\n" };
    private readonly Queue<string> _commands = new();
    private readonly Queue<ushort> _textKeys = new();
    private InterpreterThread? _thread;
    private UnicodeTranslationTable? _extraCharacters;
    private Interpreter? _interpreter;
    private BufferedScreen? _screen;
    private BufferedInput? _input;
    private ScreenPainter? _painter;
    private Surface32? _frame;
    private bool _dirty = true;
    private TimeSpan _waited;
    private TimeSpan _clock;
    private (TimeSpan At, int Column, int Row)? _lastClick;
    private Pixels? _title;
    private BlorbPictures? _pictures;
    private readonly Dictionary<(int Number, byte[]? Palette), Pixels?> _decoded = [];
    private bool _unitsArePixels;

    public new ZMachineDetectedGame Detected => detected;

    /// <summary>No screen: the text goes to <see cref="Transcript"/>. Set before initialising.</summary>
    public bool TextOnly { get; init; }

    /// <summary>With <see cref="TextOnly"/>, everything the game has printed, in the order printed.</summary>
    public string Transcript => _transcript.ToString();

    /// <summary>The interpreter, once initialised.</summary>
    public Interpreter Interpreter => _interpreter ?? throw new InvalidOperationException("The engine is not initialised.");

    /// <summary>The screen the game is laid out on, or null with <see cref="TextOnly"/>.</summary>
    public BufferedScreen? Screen => _screen;

    /// <summary>What the interpreter waits for between ticks.</summary>
    public InterpreterWait Waiting => _thread?.Waiting ?? InterpreterWait.None;

    /// <summary>The error the interpreter stopped on, or null.</summary>
    public Exception? Failure => _thread?.Failure;

    /// <summary>Whether the title screen is up, waiting for a key, in place of the game's screen.</summary>
    public bool IsShowingTitle => _title is not null;

    /// <summary>Whether the interpreter's thread is alive, for the tests.</summary>
    internal bool ThreadIsAlive => _thread?.IsAlive ?? false;

    /// <summary>The screen's rows as text, top to bottom, without trailing spaces.</summary>
    public IReadOnlyList<string> ScreenText()
    {
        var screen = _screen ?? throw new InvalidOperationException("A text-only engine has no screen.");
        lock (screen.Sync)
        {
            return [.. Enumerable.Range(0, screen.Height).Select(row => screen.Buffer.RowText(row).TrimEnd())];
        }
    }

    public override void Initialize()
    {
        var memory = new ZMemory(Game.ReadAllBytes(detected.StoryFile));
        var header = new StoryHeader(memory);
        _extraCharacters = UnicodeTranslationTable.ForStory(header, memory);

        // [zm 2.4] the host's seed makes the game's random numbers the same every run
        var random = Host.RandomSeed is { } seed ? new RandomGenerator(seed) : new RandomGenerator();

        if (TextOnly)
        {
            // a command is echoed into the transcript after its prompt, as Rezrov's --run echoes
            // the commands it reads from a pipe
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
            _interpreter = new Interpreter(memory, new TextWriterScreen(_transcript), _thread, random);
        }
        else
        {
            _thread = new InterpreterThread(_extraCharacters);
            _painter = new ScreenPainter();
            _unitsArePixels = header.Version == ZMachineVersion.V6;
            _screen = new BufferedScreen(
                Columns,
                Rows,
                cursorStartsAtBottom: header.Version <= ZMachineVersion.V4,
                repaint: () => _dirty = true,
                waitForKey: () => _input!.WaitForAnyKey(),
                // [zm 8.8.1] a version 6 game measures in units, and a unit here is a pixel: a
                // character is the cell's size in them, which is what the pictures are scaled by
                fontWidth: _unitsArePixels ? _painter.CellWidth : 1,
                fontHeight: _unitsArePixels ? _painter.CellHeight : 1,
                // [zm 16] font 3 and [zm 8.8.6] pictures are drawn, as in Rezrov's graphical
                // program: Beyond Zork then draws its map and frames in character graphics
                capabilities: ScreenCapabilities.StatusLine | ScreenCapabilities.UpperWindow
                    | ScreenCapabilities.Colors | ScreenCapabilities.Bold | ScreenCapabilities.Italic
                    | ScreenCapabilities.FixedPitch | ScreenCapabilities.FixedGrid
                    | ScreenCapabilities.CharacterGraphicsFont | ScreenCapabilities.Pictures,
                foreground: ScreenColor.White,
                background: ScreenColor.Black);
            _input = _unitsArePixels
                ? new BufferedInput(_screen, _painter.CellWidth, _painter.CellHeight, _thread)
                : new BufferedInput(_screen, keys: _thread);
            var files = new SaveFiles(_screen, _input, () => _interpreter!.Display, Host.Saves, detected.GameId);
            _interpreter = new Interpreter(memory, _screen, _input, random, files);

            var (width, height) = _painter.Size(Columns, Rows);
            _frame = new Surface32(width, height);
            Host.Graphics.SetMode(width, height);
        }

        if (detected.BlorbFile is { } blorb)
        {
            try
            {
                var resources = BlorbFile.Read(Game.ReadAllBytes(blorb));
                _interpreter.UseResources(resources);
                if (!TextOnly)
                {
                    _pictures = BlorbPictures.From(resources);
                    ShowTitleScreen(header, _pictures);
                }
            }
            catch (InvalidDataException e)
            {
                // [blorb 6] complain, then carry on without it
                Host.Log.Warning("zmachine", $"Ignoring {blorb}: {e.Message}");
            }
        }

        Host.Graphics.SetTitle(detected.Title);
    }

    /// <summary>Queues a command, to be typed when the game next waits for the player.</summary>
    public void Type(string command) => _commands.Enqueue(command);

    public override TickResult Tick(TimeSpan elapsed)
    {
        var thread = _thread ?? throw new InvalidOperationException("The engine is not initialised.");
        _clock += elapsed;
        while (Host.Input.TryRead(out var input))
        {
            if (input.Type == InputEventType.Quit)
            {
                return TickResult.Quit;
            }

            if (input.Type == InputEventType.KeyDown && TextOnly is false && ZsciiOf(input) is { } zscii)
            {
                thread.Add(new KeyPress(zscii, null, null));
            }
            else if (input.Type == InputEventType.MouseDown && TextOnly is false)
            {
                Click(thread, input);
            }
        }

        if (thread.Waiting == InterpreterWait.None)
        {
            thread.Start(Interpreter);
        }

        if (TextOnly)
        {
            RunText(thread);
        }
        else
        {
            RunScreen(thread, elapsed);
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

    // without a screen: every queued command is given whole; a game reading keys gets them one by one
    private void RunText(InterpreterThread thread)
    {
        while (true)
        {
            if (thread.Waiting == InterpreterWait.Line && _commands.TryDequeue(out var command))
            {
                thread.GiveLine(command);
            }
            else if (thread.Waiting == InterpreterWait.Key && (_textKeys.Count > 0 || Spell(_textKeys)))
            {
                thread.GiveKey(_textKeys.Dequeue());
            }
            else
            {
                break;
            }
        }
    }

    // with a screen: the keys given run the interpreter until it wants more, a queued command is
    // typed in when nothing else is waiting, and the game's timer runs when its interval has passed
    private void RunScreen(InterpreterThread thread, TimeSpan elapsed)
    {
        while (thread.Waiting == InterpreterWait.Keys)
        {
            if (thread.Pending > 0)
            {
                _waited = TimeSpan.Zero;
                thread.Resume();
            }
            else if (_commands.Count > 0)
            {
                // [MORE] or the title screen in the way of a script is dismissed, as a player would,
                // before the command
                if (_screen!.IsShowingMore || _title is not null)
                {
                    thread.Add(new KeyPress(Zscii.Space, null, null));
                    continue;
                }

                if (_input!.IsReadingLine)
                {
                    // a command at the prompt is typed in and entered whole
                    thread.Add(new KeyPress(0, null, _commands.Dequeue()));
                    continue;
                }

                // a key the game reads: an empty command is the return, one of one character
                // that key, and a longer one its characters and the return
                var keys = new Queue<ushort>();
                Spell(keys);
                foreach (var key in keys.Count == 2 ? keys.Take(1) : keys)
                {
                    thread.Add(new KeyPress(key, null, null));
                }
            }
            else if (thread.Timeout is { } timeout && (_waited += elapsed) >= timeout)
            {
                // [zm 10.5.3] nothing pressed in the interval: the wait gives up and the timer runs
                _waited = TimeSpan.Zero;
                elapsed = TimeSpan.Zero;
                thread.Resume();
            }
            else
            {
                break;
            }
        }

        if (_dirty && _frame is not null && Host.Graphics is ITrueColorGraphicsDriver display)
        {
            _painter!.Paint(_frame, _screen!, _title, Picture);
            display.Present(_frame);
            _dirty = false;
        }
    }

    /// <summary>
    /// The title screen of the one story before version 6 with one, Beyond Zork's: the picture
    /// fills the window until the player presses a key, before the game's first instruction and
    /// again on a restart, as Rezrov's graphical program shows it.
    /// </summary>
    private void ShowTitleScreen(StoryHeader header, BlorbPictures pictures)
    {
        int number = TitleScreen.Picture(header);
        if (number == 0 || !pictures.Contains(number) || pictures.Decode(number) is not { } picture)
        {
            return;
        }

        Interpreter.ShowTitle = _ =>
        {
            _title = picture;
            _dirty = true;
            _input!.WaitForAnyKey();
            _title = null;
            _dirty = true;
        };
    }

    /// <summary>
    /// [zm 10.3] A press of a mouse button on a cell, as the single or double click character with
    /// the cell's position, counted from one, and the buttons held.
    /// </summary>
    private void Click(InterpreterThread thread, InputEvent input)
    {
        int column = (input.X - ScreenPainter.Padding) / _painter!.CellWidth;
        int row = (input.Y - ScreenPainter.Padding) / _painter.CellHeight;
        if (input.X < ScreenPainter.Padding || input.Y < ScreenPainter.Padding || column >= Columns || row >= Rows)
        {
            return;
        }

        // [zm op:read_mouse] the primary button is bit 0, the secondary bit 1 and the middle bit 2
        int buttons = input.Button switch
        {
            MouseButton.Right => 2,
            MouseButton.Middle => 4,
            _ => 1,
        };
        bool twice = _lastClick is var (at, lastColumn, lastRow) && lastColumn == column && lastRow == row && _clock - at <= DoubleClickTime;
        _lastClick = twice ? null : (_clock, column, row);
        // [zm 10.3.2] in units: cells before version 6, pixels in it
        var click = _unitsArePixels
            ? new MouseClick(input.X - ScreenPainter.Padding + 1, input.Y - ScreenPainter.Padding + 1, buttons)
            : new MouseClick(column + 1, row + 1, buttons);
        thread.Add(new KeyPress(twice ? Zscii.DoubleClick : Zscii.SingleClick, click, null));
    }

    // a picture of the Blorb's, decoded once for each palette it is drawn in
    private Pixels? Picture(int number, byte[]? palette)
    {
        if (!_decoded.TryGetValue((number, palette), out var pixels))
        {
            pixels = _pictures?.Decode(number, palette);
            _decoded[(number, palette)] = pixels;
        }

        return pixels;
    }

    // the next queued command as keys, ending with its return; false with none queued
    private bool Spell(Queue<ushort> keys)
    {
        if (!_commands.TryDequeue(out var command))
        {
            return false;
        }

        foreach (var character in command)
        {
            if (Zscii.FromUnicode(character, _extraCharacters!) is { } zscii)
            {
                keys.Enqueue(zscii);
            }
        }

        keys.Enqueue(Zscii.Newline);
        return true;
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
