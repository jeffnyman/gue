using System.Buffers.Binary;

namespace Gue.Audio.Midi;

/// <summary>
/// One AdLib timbre of a Miles "global timbre library": ScummVM's InstrumentEntry in
/// audio/miles_adlib.cpp, the OPL register values of a two-operator voice plus a transposition.
/// </summary>
internal sealed record MilesAdLibInstrument(
    byte BankId,
    byte PatchId,
    short Transposition,
    byte Reg20Op1,
    byte Reg40Op1,
    byte Reg60Op1,
    byte Reg80Op1,
    byte RegE0Op1,
    byte Reg20Op2,
    byte Reg40Op2,
    byte Reg60Op2,
    byte Reg80Op2,
    byte RegE0Op2,
    byte RegC0);

/// <summary>
/// The instruments of SAMPLE.AD / SAMPLE.OPL, read as MidiDriver_Miles_AdLib_create in ScummVM's
/// audio/miles_adlib.cpp does. The file starts with a directory of
/// [patch:BYTE] [bank:BYTE] [offset:UINT32LE] entries ended by patch and bank both 0xFF; each
/// offset points at [size:UINT16LE = 14] [transposition:INT8] and the eleven register bytes.
/// </summary>
internal static class MilesAdLibInstrumentBank
{
    /// <summary>
    /// Reads the instruments in directory order. Throws <see cref="InvalidDataException"/> where
    /// the original calls error(): a truncated directory, no instruments, or a timbre whose size is
    /// not 14 (the OPL3-specific four-operator format, which ScummVM does not support either).
    /// </summary>
    public static MilesAdLibInstrument[] Load(ReadOnlySpan<byte> data)
    {
        var instruments = new List<MilesAdLibInstrument>();
        int offset = 0;
        while (true)
        {
            if (data.Length - offset < 2)
            {
                throw new InvalidDataException("MILES-ADLIB: unexpected EOF in instrument file");
            }

            byte patchId = data[offset++];
            byte bankId = data[offset++];
            if (bankId == 0xFF && patchId == 0xFF)
            {
                break;
            }

            if (data.Length - offset < 4)
            {
                throw new InvalidDataException("MILES-ADLIB: unexpected EOF in instrument file");
            }

            uint instrumentOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
            offset += 4;

            if (instrumentOffset > (uint)data.Length - 14)
            {
                throw new InvalidDataException("MILES-ADLIB: instrument outside the instrument file");
            }

            var timbre = data[(int)instrumentOffset..];
            if (BinaryPrimitives.ReadUInt16LittleEndian(timbre) != 14)
            {
                throw new InvalidDataException("MILES-ADLIB: unsupported instrument size");
            }

            instruments.Add(new MilesAdLibInstrument(
                BankId: bankId,
                PatchId: patchId,
                Transposition: (sbyte)timbre[2],
                Reg20Op1: timbre[3],
                Reg40Op1: timbre[4],
                Reg60Op1: timbre[5],
                Reg80Op1: timbre[6],
                RegE0Op1: timbre[7],
                RegC0: timbre[8],
                Reg20Op2: timbre[9],
                Reg40Op2: timbre[10],
                Reg60Op2: timbre[11],
                Reg80Op2: timbre[12],
                RegE0Op2: timbre[13]));
        }

        if (instruments.Count == 0)
        {
            throw new InvalidDataException("MILES-ADLIB: no instruments in instrument file");
        }

        return [.. instruments];
    }
}
