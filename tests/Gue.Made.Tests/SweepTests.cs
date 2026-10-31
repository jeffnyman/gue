using Gue.Core.Hosting;
using Gue.Made.Database;
using Gue.Made.Detection;
using Gue.Made.Resources;
using Gue.Made.Script;

namespace Gue.Made.Tests;

/// <summary>
/// Return to Zork has no rooms the engine knows of, so where the Z-Vision games are swept a
/// location at a time, this one is swept a piece at a time: every function of the game's
/// program decoded, every sound, every piece of music played. Skipped without the game data.
/// </summary>
public class SweepTests
{
    private static MadeEngine? Start()
    {
        var root = GameLibrary.Folder("return-to-zork");
        if (root is null || new EngineRegistry().Add(new MadeEngineProvider()).DetectInDirectory(root) is not var (container, games))
        {
            return null;
        }

        var engine = (MadeEngine)new MadeEngineProvider().Create(new HeadlessHost(), container, games[0]);
        engine.Initialize();
        return engine;
    }

    [Fact]
    public void EveryFunctionOfTheProgramUsesWhatTheInterpreterDoes()
    {
        if (Start() is not { } engine)
        {
            return;
        }

        using (engine)
        {
            var functions = engine.Script.Functions;
            Assert.Equal(61, ScriptInterpreter.OperandSignatures.Length);
            int codeObjects = 0, instructions = 0;
            var problems = new List<string>();
            var kernelCalls = new HashSet<string>();
            for (int index = 1; index <= engine.Database.ObjectCount; index++)
            {
                // code is a byte array that ends in a return, as ScummVM's script dumper finds it
                var obj = engine.Database.GetObject(index)!;
                var code = obj.Data;
                if (obj.Class != MadeObject.ByteArrayClass || code.Length == 0 || code[^1] != 31)
                {
                    continue;
                }

                codeObjects++;
                int ip = 0;
                while (ip < code.Length)
                {
                    byte opcode = code[ip++];
                    instructions++;
                    if (opcode is < 1 or > 60)
                    {
                        problems.Add($"object {index} at {ip - 1}: no opcode {opcode}");
                        break;
                    }

                    if (!ScriptInterpreter.Implements(opcode))
                    {
                        problems.Add($"object {index} at {ip - 1}: opcode {opcode} not implemented");
                    }

                    foreach (char operand in ScriptInterpreter.OperandSignatures[opcode])
                    {
                        if (operand == 'E')
                        {
                            byte function = code[ip];
                            if (function >= functions.Count)
                            {
                                problems.Add($"object {index} at {ip - 1}: no kernel function {function}");
                            }
                            else
                            {
                                kernelCalls.Add(functions.GetFuncName(function));
                                if (functions.IsUnused(function))
                                {
                                    problems.Add($"object {index} at {ip - 1}: {functions.GetFuncName(function)}, which is left out");
                                }
                            }
                        }

                        ip += operand == 'w' ? 2 : 1;
                    }
                }

                if (ip != code.Length)
                {
                    problems.Add($"object {index}: decoding ran {ip - code.Length} bytes past its end");
                }
            }

            // the program decodes exactly, with only what the interpreter carries out; of the 100
            // kernel functions, 75 are called (the rest are ScummVM's table for the other MADE games)
            Assert.Empty(problems);
            Assert.Equal((4135, 144921, 75), (codeObjects, instructions, kernelCalls.Count));
        }
    }

    [Fact]
    public void EverySoundDecodesAndEveryPieceOfMusicPlays()
    {
        if (Start() is not { } engine)
        {
            return;
        }

        using (engine)
        {
            var problems = new List<string>();
            int sounds = 0, music = 0, empty = 0;
            for (int i = 1; i < engine.Resources.Count(ResourceType.Snds); i++)
            {
                if (engine.Resources.GetRaw(ResourceType.Snds, i) is null)
                {
                    empty++;
                }
                else if (engine.Resources.GetSound(i) is { Samples.Length: > 0 })
                {
                    sounds++;
                }
                else
                {
                    problems.Add($"sound {i}");
                }
            }

            var player = engine.Script.Functions.Music;
            var buffer = new short[44100 * 2];
            for (int i = 1; i < engine.Resources.Count(ResourceType.Xmid); i++)
            {
                if (engine.Resources.GetXmidi(i) is null)
                {
                    continue;
                }

                player.Play((short)i);
                engine.Mixer.Read(buffer);
                engine.Mixer.Read(buffer);
                if (player.IsPlaying || buffer.Any(s => s != 0))
                {
                    music++;
                }
                else
                {
                    problems.Add($"music {i}");
                }

                player.Stop();
            }

            // the rest of the slots are empty: 188 of the sounds', 36 of the music's
            Assert.Empty(problems);
            Assert.Equal((1249, 188, 206), (sounds, empty, music));
        }
    }
}
