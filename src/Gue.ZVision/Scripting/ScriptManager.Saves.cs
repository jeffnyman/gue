using System.Buffers.Binary;
using Gue.ZVision.Detection;
using Gue.ZVision.Scripting.Effects;

namespace Gue.ZVision.Scripting;

internal sealed partial class ScriptManager
{
    /// <summary>'ZNSG': the state's chunk, which an original game's save starts with too.</summary>
    public const uint SaveTag = 0x5A4E5347;

    private const uint LocationTag = 0x4C4F4320; // 'LOC '
    private const uint TimerTag = 0x54494D52; // 'TIMR'
    private const uint FlagTag = 0x464C4147; // 'FLAG'
    private const uint PuzzleTag = 0x50555A5A; // 'PUZZ'

    // the state keys a save holds: the original games use up to 29500 and 19737, and ScummVM
    // keeps the ranges above for its own scripts' sound effects
    private int SaveSlots => engine.GameId == ZVisionGameId.Nemesis ? 31000 : 21000;

    /// <summary>
    /// serialize: the location, the running timers, then every state key's flags and value, in
    /// the original games' chunks.
    /// </summary>
    public void Serialize(Stream stream)
    {
        var writer = new BinaryWriter(stream, System.Text.Encoding.Latin1, leaveOpen: true);
        writer.Write(BinaryPrimitives.ReverseEndianness(SaveTag));
        writer.Write(4u);
        writer.Write(0u);
        writer.Write(BinaryPrimitives.ReverseEndianness(LocationTag));
        writer.Write(8u);
        writer.Write((byte)GetStateValue(StateKey.World));
        writer.Write((byte)GetStateValue(StateKey.Room));
        writer.Write((byte)GetStateValue(StateKey.Node));
        writer.Write((byte)GetStateValue(StateKey.View));
        writer.Write((uint)GetStateValue(StateKey.ViewPos));

        foreach (var effect in _activeSideFx)
        {
            if (effect is TimerEffect timer)
            {
                writer.Write(BinaryPrimitives.ReverseEndianness(TimerTag));
                writer.Write(8u);
                writer.Write(timer.Key);
                writer.Write(timer.TimeLeft);
            }
        }

        int slots = SaveSlots;
        writer.Write(BinaryPrimitives.ReverseEndianness(FlagTag));
        writer.Write((uint)(slots * 2));
        for (int i = 0; i < slots; i++)
        {
            writer.Write((ushort)GetStateFlag((uint)i));
        }

        writer.Write(BinaryPrimitives.ReverseEndianness(PuzzleTag));
        writer.Write((uint)(slots * 2));
        for (int i = 0; i < slots; i++)
        {
            writer.Write((short)GetStateValue((uint)i));
        }

        writer.Flush();
    }

    /// <summary>
    /// deserialize: the state replaced by the save's and its location entered. A save that does
    /// not start with the state and location goes to gary, the error screen, as in ScummVM.
    /// </summary>
    public async ValueTask DeserializeAsync(Stream stream)
    {
        _globalState.Clear();
        _globalStateFlags.Clear();
        CleanScriptScope(_nodeView);
        CleanScriptScope(_room);
        CleanScriptScope(_world);
        _currentLocation = new Location('\0', '\0', '\0', '\0', _currentLocation.Offset);
        foreach (var effect in _activeSideFx.ToList())
        {
            effect.Dispose();
        }

        _activeSideFx.Clear();
        _referenceTable.Clear();

        var reader = new BinaryReader(stream, System.Text.Encoding.Latin1, leaveOpen: true);
        if (!ReadTag(reader, SaveTag, 4))
        {
            ChangeLocation(new Location('g', 'a', 'r', 'y'));
            return;
        }

        stream.Seek(4, SeekOrigin.Current);
        if (!ReadTag(reader, LocationTag, 8))
        {
            ChangeLocation(new Location('g', 'a', 'r', 'y'));
            return;
        }

        var bytes = reader.ReadBytes(4);
        var nextLocation = new Location((char)bytes[0], (char)bytes[1], (char)bytes[2], (char)bytes[3], reader.ReadUInt32() & 0x0000FFFF);
        while (stream.Position < stream.Length)
        {
            uint tag = BinaryPrimitives.ReverseEndianness(reader.ReadUInt32());
            uint tagSize = reader.ReadUInt32();
            switch (tag)
            {
                case TimerTag:
                    {
                        uint key = reader.ReadUInt32();
                        uint time = reader.ReadUInt32();

                        // the time is kept in milliseconds; a timer takes seconds in Nemesis and hundredths in Grand Inquisitor
                        time /= engine.GameId == ZVisionGameId.GrandInquisitor ? 100u : 1000u;
                        AddSideFX(new TimerEffect(engine, key, (int)time));
                        break;
                    }

                case FlagTag:
                    for (uint i = 0; i < tagSize / 2; i++)
                    {
                        SetStateFlagSilent(i, reader.ReadUInt16());
                    }

                    break;
                case PuzzleTag:
                    for (uint i = 0; i < tagSize / 2; i++)
                    {
                        // read unsigned, as ScummVM does: a negative value comes back as 65536 less
                        SetStateValueSilent(i, reader.ReadUInt16());
                    }

                    break;
                default:
                    stream.Seek(tagSize, SeekOrigin.Current);
                    break;
            }
        }

        _nextLocation = nextLocation;
        await ChangeLocationRealAsync(isLoading: true);
        engine.SetRenderDelay(10);
        SetStateValue(StateKey.RestoreFlag, 1);
        engine.LoadSettings();
    }

    private void SetStateFlagSilent(uint key, ushort value)
    {
        if (value == 0)
        {
            _globalStateFlags.Remove(key);
        }
        else
        {
            _globalStateFlags[key] = value;
        }
    }

    private static bool ReadTag(BinaryReader reader, uint tag, uint size)
        => BinaryPrimitives.ReverseEndianness(reader.ReadUInt32()) == tag && reader.ReadUInt32() == size;
}
