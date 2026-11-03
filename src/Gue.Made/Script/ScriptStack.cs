namespace Gue.Made.Script;

/// <summary>
/// The interpreter's stack, port of ScummVM's <c>ScriptStack</c> (<c>made/script.h</c>). It grows
/// down from <see cref="Size"/>; the top is the slot at <see cref="Position"/>, which the
/// arithmetic opcodes overwrite in place.
/// </summary>
internal sealed class ScriptStack
{
    public const int Size = 1000;
    public const int Limit = Size + 1;

    private readonly short[] _stack = new short[Size];

    public int Position { get; private set; } = Size;

    /// <summary>The stack's storage: a kernel function's arguments are read from it in place.</summary>
    internal short[] Items => _stack;

    public short Top => _stack[Position];

    public short Pop()
    {
        if (Position == Size)
        {
            throw new InvalidOperationException("ScriptStack.Pop: stack underflow.");
        }

        return _stack[Position++];
    }

    public void Push(short value = 0)
    {
        if (Position == 0)
        {
            throw new InvalidOperationException("ScriptStack.Push: stack overflow.");
        }

        _stack[--Position] = value;
    }

    public void SetTop(short value) => _stack[Position] = value;

    public short Peek(int index) => _stack[Check(index)];

    public void Poke(int index, short value) => _stack[Check(index)] = value;

    public void Alloc(int count) => Position -= count;

    public void Free(int count) => Position += count;

    public void SetPosition(int position)
    {
        if (position is > Size or < 0)
        {
            throw new InvalidOperationException($"ScriptStack.SetPosition({position}): out of range.");
        }

        Position = position;
    }

    private static int Check(int index) => index is >= Size or < 0
        ? throw new InvalidOperationException($"ScriptStack: index {index} out of range.")
        : index;
}
