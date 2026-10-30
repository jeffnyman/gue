using System.Diagnostics;

namespace Gue.Audio.Midi;

/// <summary>
/// The part of ScummVM's MidiDriver_BASE / MidiDriver (audio/mididrv.h) that the MIDI parser
/// talks to: short messages, meta events, SysEx and "all notes off". The MIDI constants are the
/// ones mididrv.h defines.
/// </summary>
internal abstract class MidiDriver
{
    public const byte MidiRhythmChannel = 9;
    public const int MidiChannelCount = 16;

    public const byte MidiControllerModulation = 0x01;
    public const byte MidiControllerVolume = 0x07;
    public const byte MidiControllerPanning = 0x0A;
    public const byte MidiControllerExpression = 0x0B;
    public const byte MidiControllerSustain = 0x40;
    public const byte MidiControllerResetAllControllers = 0x79;
    public const byte MidiControllerAllNotesOff = 0x7B;

    public const byte MidiMetaEndOfTrack = 0x2F;
    public const byte MidiMetaSetTempo = 0x51;

    public const ushort MidiPitchBendDefault = 0x2000;

    /// <summary>MidiDriver_BASE::send(uint32): status in the low byte, then the two data bytes.</summary>
    public abstract void Send(uint b);

    /// <summary>MidiDriver_BASE::send(int8 source, uint32 b); a driver without sources ignores the source.</summary>
    public virtual void Send(int source, uint b) => Send(b);

    /// <summary>MidiDriver_BASE::send(byte status, byte firstOp, byte secondOp).</summary>
    public void Send(byte status, byte firstOp, byte secondOp) => Send(status | ((uint)firstOp << 8) | ((uint)secondOp << 16));

    /// <summary>MidiDriver_BASE::metaEvent(int8 source, ...): the default ignores meta events.</summary>
    public virtual void MetaEvent(int source, byte type, ReadOnlySpan<byte> data)
    {
    }

    /// <summary>
    /// MidiDriver_BASE::sysExNoDelay: sends a SysEx and returns how many milliseconds must pass
    /// before the next one. The default, like MidiDriver_BASE::sysEx, does nothing.
    /// </summary>
    public virtual ushort SysExNoDelay(ReadOnlySpan<byte> message) => 0;

    /// <summary>
    /// MidiDriver_BASE::stopAllNotes: "all notes off" on every channel and, when asked, "sustain
    /// off" as well (ScummVM bug #5524).
    /// </summary>
    public virtual void StopAllNotes(bool stopSustainedNotes = false)
    {
        for (int i = 0; i < 16; ++i)
        {
            Send((byte)(0xB0 | i), MidiControllerAllNotesOff, 0);
            if (stopSustainedNotes)
            {
                Send((byte)(0xB0 | i), MidiControllerSustain, 0);
            }
        }
    }

    /// <summary>MidiDriver_BASE::isReady: whether the driver can take events now.</summary>
    public virtual bool IsReady(int source = -1) => true;

    /// <summary>The time in microseconds between timer callbacks: MidiDriver::getBaseTempo.</summary>
    public abstract uint BaseTempo { get; }

    /// <summary>ScummVM's warning(): reported to the debugger only.</summary>
    protected internal static void Warning(string message) => Debug.WriteLine(message);
}
