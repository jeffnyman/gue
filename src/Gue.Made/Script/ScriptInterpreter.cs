using System.Buffers.Binary;
using Gue.Core.Hosting;
using Gue.Made.Database;

namespace Gue.Made.Script;

/// <summary>
/// The MADE bytecode interpreter, port of ScummVM's <c>ScriptInterpreter</c> (<c>made/script.cpp</c>).
/// The original runs the main script to the end in one call; here the loop is async and awaits
/// whenever a kernel function has to wait, so the engine can return from its tick and resume later.
/// </summary>
internal sealed class ScriptInterpreter
{
    private const byte OpExtend = 52;
    private const byte OpReturn = 31;

    private readonly MadeEngine _vm;
    private readonly ScriptStack _stack = new();

    private int _entryStackPos;
    private int _localStackPos;
    private short _runningScriptObjectIndex;
    private byte[] _code = [];
    private int _codeBase;
    private int _codeIp;
    private bool _running;

    public ScriptInterpreter(MadeEngine vm, ScriptFunctions functions)
    {
        _vm = vm;
        Functions = functions;
    }

    public ScriptFunctions Functions { get; }

    /// <summary>Opcodes run since the interpreter was created, for tests and tracing.</summary>
    public long OpcodeCount { get; private set; }

    public async ValueTask<short> RunScriptAsync(short scriptObjectIndex, params short[] argv)
    {
        int opcodeSleepCounter = 0;

        _runningScriptObjectIndex = scriptObjectIndex;

        // the frame a cmd_call would have pushed
        for (int i = argv.Length - 1; i >= 0; i--)
        {
            _stack.Push(argv[i]);
        }

        _stack.Push((short)argv.Length);
        _stack.Push(0); // codeIp - codeBase
        _stack.Push(scriptObjectIndex);
        _stack.Push(0); // stack usage

        _entryStackPos = _localStackPos = _stack.Position;

        SetCode(_runningScriptObjectIndex, 0);
        _running = true;

        while (_running && !_vm.ShouldQuit)
        {
            byte opcode = ReadByte();
            OpcodeCount++;

            if (opcode == OpExtend)
            {
                var pending = CmdExtend();
                if (!pending.IsCompletedSuccessfully)
                {
                    await pending;
                }
            }
            else if (opcode >= 1 && opcode <= 60)
            {
                Execute(opcode);
            }
            else
            {
                _vm.Host.Log.Warning("made.script", $"runScript({_runningScriptObjectIndex}): unknown opcode {opcode:X2}.");
            }

            // the original updates the screen and sleeps a little every 500 opcodes, to spare the CPU
            if (++opcodeSleepCounter > 500)
            {
                await _vm.UpdateScreenAndWaitAsync(5);
                opcodeSleepCounter = 0;
            }
        }

        short retval = _stack.Top;
        _stack.SetPosition(ScriptStack.Size);
        return retval;
    }

    /// <summary>
    /// The operands each opcode is followed by, from ScummVM's command table: nothing, a byte
    /// ('b'), a word ('w'), or a kernel function's number and a byte (for extend). Index 0 is
    /// unused.
    /// </summary>
    internal static readonly string[] OperandSignatures =
    [
        "", "w", "w", "w", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "w", "w", "", "", "w", "", "", "", "", "", "", "",
        "", "b", "", "", "", "", "", "", "", "b", "b", "b", "b", "b", "", "", "", "", "", "", "b", "Eb", "", "", "", "", "", "", "", "",
    ];

    /// <summary>Whether the interpreter carries the opcode out; the rest no MADE game ScummVM supports uses.</summary>
    internal static bool Implements(byte opcode)
        => opcode is >= 1 and <= 32 or >= 38 and <= 44 or 46 or >= 48 and <= 52 or 57 or 58;

    private void SetCode(short objectIndex, int offset)
    {
        var obj = _vm.Database.GetObject(objectIndex)
            ?? throw new InvalidOperationException($"Script object {objectIndex} does not exist.");
        _code = obj.Buffer;
        _codeBase = obj.DataOffset;
        _codeIp = _codeBase + offset;
    }

    private byte ReadByte() => _code[_codeIp++];

    /// <summary>Embedded values are little-endian whatever the platform.</summary>
    private short ReadInt16()
    {
        short value = BinaryPrimitives.ReadInt16LittleEndian(_code.AsSpan(_codeIp));
        _codeIp += 2;
        return value;
    }

    private static short Bool(bool value) => value ? (short)-1 : (short)0;

    private void Execute(byte opcode)
    {
        var dat = _vm.Database;
        switch (opcode)
        {
            case 1: // branchTrue
            {
                short ofs = ReadInt16();
                if (_stack.Top != 0)
                {
                    _codeIp = _codeBase + ofs;
                }

                break;
            }

            case 2: // branchFalse
            {
                short ofs = ReadInt16();
                if (_stack.Top == 0)
                {
                    _codeIp = _codeBase + ofs;
                }

                break;
            }

            case 3: // branch
                _codeIp = _codeBase + ReadInt16();
                break;
            case 4: // true
                _stack.SetTop(-1);
                break;
            case 5: // false
                _stack.SetTop(0);
                break;
            case 6: // push
                _stack.Push();
                break;
            case 7: // not
                _stack.SetTop(Bool(_stack.Top == 0));
                break;
            case 8: // add
            {
                short value = _stack.Pop();
                _stack.SetTop((short)(_stack.Top + value));
                break;
            }

            case 9: // sub
            {
                short value = _stack.Pop();
                _stack.SetTop((short)(_stack.Top - value));
                break;
            }

            case 10: // mul
            {
                short value = _stack.Pop();
                _stack.SetTop((short)(_stack.Top * value));
                break;
            }

            case 11: // div
            {
                short value = _stack.Pop();
                _stack.SetTop(value == 0 ? (short)0 : (short)(_stack.Top / value));
                break;
            }

            case 12: // mod
            {
                short value = _stack.Pop();
                _stack.SetTop(value == 0 ? (short)0 : (short)(_stack.Top % value));
                break;
            }

            case 13: // band
            {
                short value = _stack.Pop();
                _stack.SetTop((short)(_stack.Top & value));
                break;
            }

            case 14: // bor
            {
                short value = _stack.Pop();
                _stack.SetTop((short)(_stack.Top | value));
                break;
            }

            case 15: // bnot
                _stack.SetTop((short)~_stack.Top);
                break;
            case 16: // lt
            {
                short value = _stack.Pop();
                _stack.SetTop(Bool(_stack.Top < value));
                break;
            }

            case 17: // eq
            {
                short value = _stack.Pop();
                _stack.SetTop(Bool(_stack.Top == value));
                break;
            }

            case 18: // gt
            {
                short value = _stack.Pop();
                _stack.SetTop(Bool(_stack.Top > value));
                break;
            }

            case 19: // loadConstant
                _stack.SetTop(ReadInt16());
                break;
            case 20: // loadVariable
                _stack.SetTop(dat.GetVar(ReadInt16()));
                break;
            case 21: // getObjectProperty
            {
                short propertyId = _stack.Pop();
                _stack.SetTop(dat.GetObjectProperty(_stack.Top, propertyId));
                break;
            }

            case 22: // setObjectProperty
            {
                short value = _stack.Pop();
                short propertyId = _stack.Pop();
                _stack.SetTop(dat.SetObjectProperty(_stack.Top, propertyId, value));
                break;
            }

            case 23: // set
                dat.SetVar(ReadInt16(), _stack.Top);
                break;
            case 24: // print: debug output in the original
                _vm.Host.Log.Debug("made.print", dat.GetObjectString(_stack.Top) ?? string.Empty);
                _stack.SetTop(0);
                break;
            case 25: // terpri: debug newline
                _stack.SetTop(0);
                break;
            case 26: // printNumber: debug output
                _vm.Host.Log.Debug("made.print", _stack.Top.ToString());
                break;
            case 27: // vref
            {
                short index = _stack.Pop();
                short objectIndex = _stack.Top;
                _stack.SetTop(objectIndex > 0 ? dat.GetObject(objectIndex)!.GetVectorItem(index) : (short)0);
                break;
            }

            case 28: // vset
            {
                short value = _stack.Pop();
                short index = _stack.Pop();
                short objectIndex = _stack.Top;
                if (objectIndex > 0)
                {
                    dat.GetObject(objectIndex)!.SetVectorItem(index, value);
                }

                _stack.SetTop(value);
                break;
            }

            case 29: // vsize
            {
                short objectIndex = _stack.Top;
                _stack.SetTop(objectIndex > 0 ? dat.GetObject(objectIndex)!.VectorSize : (short)0);
                break;
            }

            case 30: // exit
                _vm.QuitGame();
                break;
            case OpReturn:
                CmdReturn();
                break;
            case 32: // call
                CmdCall();
                break;
            case 38: // save: filename strings are a version 2 feature
            case 39: // restore
                _stack.SetTop(1);
                break;
            case 40: // arg
                _stack.SetTop(_stack.Peek(_localStackPos + 4 + ReadByte()));
                break;
            case 41: // aset
                _stack.Poke(_localStackPos + 4 + ReadByte(), _stack.Top);
                break;
            case 42: // tmp
                _stack.SetTop(_stack.Peek(_localStackPos - ReadByte() - 1));
                break;
            case 43: // tset
                _stack.Poke(_localStackPos - ReadByte() - 1, _stack.Top);
                break;
            case 44: // tspace
                _stack.Alloc(ReadByte());
                break;
            case 46: // objectp
                _stack.SetTop(Bool(dat.GetObject(_stack.Top)!.IsObject));
                break;
            case 48: // restart
                dat.Reload();
                _vm.Screen.ClearChannels();
                _vm.ResetAllTimers();
                _stack.SetTop(0);
                break;
            case 49: // rand
                _stack.SetTop((short)_vm.GetRandomNumber(_stack.Top - 1));
                break;
            case 50: // randomize
                _vm.Randomize();
                _stack.SetTop(0);
                break;
            case 51: // send
                CmdSend();
                break;
            case 57: // le
            {
                short value = _stack.Pop();
                _stack.SetTop(Bool(_stack.Top <= value));
                break;
            }

            case 58: // ge
            {
                short value = _stack.Pop();
                _stack.SetTop(Bool(_stack.Top >= value));
                break;
            }

            default:
                // svar, sset, split, snlit, yorn, class, vectorp, catch, cdone, throw, functionp,
                // varx, setx: none of the MADE games ScummVM supports uses them
                _vm.Host.Log.Warning("made.script", $"Unimplemented opcode {opcode}.");
                break;
        }
    }

    private void CmdReturn()
    {
        // returning from the script runScript started ends the run
        if (_localStackPos == _entryStackPos)
        {
            _running = false;
            return;
        }

        short funcResult = _stack.Top;
        _stack.SetPosition(_localStackPos);
        _localStackPos = ScriptStack.Limit - _stack.Pop();
        _runningScriptObjectIndex = _stack.Pop();
        int ip = (ushort)_stack.Pop();
        SetCode(_runningScriptObjectIndex, ip);
        byte argc = (byte)_stack.Pop();
        _stack.Free(argc);
        _stack.SetTop(funcResult);
    }

    private void PushFrame(byte argc)
    {
        _stack.Push(argc);
        _stack.Push((short)(_codeIp - _codeBase));
        _stack.Push(_runningScriptObjectIndex);
        _stack.Push((short)(ScriptStack.Limit - _localStackPos));
        _localStackPos = _stack.Position;
    }

    private void CmdCall()
    {
        byte argc = ReadByte();
        PushFrame(argc);
        _runningScriptObjectIndex = _stack.Peek(_localStackPos + argc + 4);
        SetCode(_runningScriptObjectIndex, 0);
    }

    /// <summary>Sends a message: runs the script a property of the object's class (or of a given class) names.</summary>
    private void CmdSend()
    {
        byte argc = ReadByte();
        PushFrame(argc);

        short propertyId = _stack.Peek(_localStackPos + argc + 2);
        short objectIndex = _stack.Peek(_localStackPos + argc + 4);

        objectIndex = objectIndex != 0
            ? (short)_vm.Database.GetObject(objectIndex)!.Class
            : _stack.Peek(_localStackPos + argc + 3);

        if (objectIndex != 0)
        {
            _runningScriptObjectIndex = _vm.Database.GetObjectProperty(objectIndex, propertyId);
            if (_runningScriptObjectIndex != 0)
            {
                SetCode(_runningScriptObjectIndex, 0);
                return;
            }
        }

        _stack.Push(0);
        CmdReturn();
    }

    /// <summary>Calls a kernel function. Its arguments stay on the stack, top first, until it returns.</summary>
    private ValueTask CmdExtend()
    {
        byte func = ReadByte();
        byte argc = ReadByte();
        var argv = new ScriptArgs(_stack.Items, _stack.Position, argc);

        var result = Functions.Call(func, argv);
        if (result.IsCompletedSuccessfully)
        {
            FinishExtend(argc, result.Result);
            return ValueTask.CompletedTask;
        }

        return AwaitExtend(argc, result);
    }

    private async ValueTask AwaitExtend(byte argc, ValueTask<short> result) => FinishExtend(argc, await result);

    private void FinishExtend(byte argc, short result)
    {
        _stack.Free(argc);
        _stack.SetTop(result);
    }
}

/// <summary>
/// A kernel function's arguments, read in place from the stack: <c>argv[0]</c> is the last one
/// the script pushed, as in ScummVM.
/// </summary>
internal readonly struct ScriptArgs(short[] stack, int position, int count)
{
    public int Count { get; } = count;

    public short this[int index] => stack[position + index];
}
