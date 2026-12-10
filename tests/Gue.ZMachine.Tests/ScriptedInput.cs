using Gue.ZMachine.Execution;
using Gue.ZMachine.Input;
using Gue.ZMachine.Text;

namespace Gue.ZMachine.Tests;

/// <summary>
/// A keyboard for tests: answers each read with the next scripted line
/// or key, records what the interpreter asked for, and can play the part
/// of a clock by firing a request's timer a set number of times before
/// answering.
/// </summary>
internal sealed class ScriptedInput : IInput
{
    public ScriptedInput(params string[] lines)
    {
        foreach (var line in lines)
        {
            Lines.Enqueue(line);
        }
    }

    /// <summary>The commands still to be handed out, in order.</summary>
    public Queue<string> Lines { get; } = new();

    /// <summary>The keys still to be handed out, in order.</summary>
    public Queue<ushort> Keys { get; } = new();

    /// <summary>Every line request the interpreter made.</summary>
    public List<LineInputRequest> Requests { get; } = [];

    /// <summary>The timer passed with every key request.</summary>
    public List<InputTimer?> KeyTimers { get; } = [];

    public bool SupportsTimedInput { get; set; }

    public bool SupportsMouse { get; set; }

    /// <summary>The clicks behind click keys, taken in order.</summary>
    public Queue<MouseClick> Clicks { get; } = new();

    public MouseClick? LastClick { get; private set; }

    /// <summary>
    /// How many times to fire a request's timer before answering. If an
    /// interrupt says to stop, the read ends with terminator 0 and
    /// <see cref="PartialText"/> as what was typed so far.
    /// </summary>
    public int InterruptsBeforeAnswering { get; set; }

    public string PartialText { get; set; } = "";

    /// <summary>The key that ends every scripted line.</summary>
    public ushort Terminator { get; set; } = Zscii.Newline;

    public ValueTask<LineInput> ReadLineAsync(LineInputRequest request) => new(ReadLineNow(request));

    public ValueTask<ushort> ReadKeyAsync(InputTimer? timer) => new(ReadKeyNow(timer));

    private LineInput ReadLineNow(LineInputRequest request)
    {
        Requests.Add(request);

        if (request.Timer is { } timer)
        {
            for (var i = 0; i < InterruptsBeforeAnswering; i++)
            {
                if (Synchronously.Result(timer.InterruptAsync()))
                {
                    return new LineInput(Codes(request.Initial, PartialText), 0);
                }
            }
        }

        if (Lines.Count == 0)
        {
            throw new EndOfStreamException("The script has run out of lines.");
        }

        if (Terminator is Zscii.SingleClick or Zscii.DoubleClick && Clicks.Count > 0)
        {
            LastClick = Clicks.Dequeue();
        }

        return new LineInput(Codes(request.Initial, Lines.Dequeue()), Terminator);
    }

    private ushort ReadKeyNow(InputTimer? timer)
    {
        KeyTimers.Add(timer);

        if (timer is not null)
        {
            for (var i = 0; i < InterruptsBeforeAnswering; i++)
            {
                if (Synchronously.Result(timer.InterruptAsync()))
                {
                    return 0;
                }
            }
        }

        if (Keys.Count == 0)
        {
            throw new EndOfStreamException("The script has run out of keys.");
        }

        var key = Keys.Dequeue();
        if (key is Zscii.SingleClick or Zscii.DoubleClick && Clicks.Count > 0)
        {
            LastClick = Clicks.Dequeue();
        }

        return key;
    }

    private static List<ushort> Codes(IReadOnlyList<ushort> initial, string typed)
    {
        var codes = new List<ushort>(initial);
        codes.AddRange(typed.Select(c => (ushort)c));
        return codes;
    }
}
