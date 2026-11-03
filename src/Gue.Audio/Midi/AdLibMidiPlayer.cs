using Gue.Core.Hosting;

namespace Gue.Audio.Midi;

/// <summary>
/// General MIDI played through ScummVM's generic AdLib driver (MidiDriver_ADLIB, see
/// <see cref="AdLibMidiDriver"/>) into an emulated OPL2; an IAudioSource the engine adds to its
/// Mixer. This is what ScummVM's detectDevice(MDT_MIDI | MDT_ADLIB) gives with the default
/// ("auto") music device: messages sent here are mapped to the driver's built-in AdLib
/// instruments.
/// </summary>
/// <remarks>
/// As in ScummVM the driver's timer (the envelope modulation and the timed release of
/// instruments with a duration) is the OPL's sample clock (EmulatedChip::readBuffer): every
/// 4 ms of rendered audio, between exactly those samples, so it does not depend on how the host
/// sizes its buffers. <see cref="Read"/> runs on the host's audio thread and
/// <see cref="Send(uint)"/> on the engine thread; one lock covers the driver and the chip.
/// </remarks>
internal sealed class AdLibMidiPlayer : IAudioSource
{
    private readonly Lock _lock = new();
    private readonly AdLibMidiDriver _driver;

    /// <param name="sampleRate">The mixer's output rate.</param>
    public AdLibMidiPlayer(int sampleRate)
    {
        // MidiDriver_ADLIB() + open()
        _driver = new AdLibMidiDriver(sampleRate);
    }

    internal AdLibMidiDriver Driver => _driver;

    /// <summary>MidiDriver::send: status in the low byte, then the two data bytes.</summary>
    public void Send(uint b)
    {
        lock (_lock)
        {
            _driver.Send(b);
        }
    }

    /// <summary>MidiDriver_BASE::send(byte status, byte firstOp, byte secondOp).</summary>
    public void Send(byte status, byte firstOp, byte secondOp) => Send(status | ((uint)firstOp << 8) | ((uint)secondOp << 16));

    /// <summary>MidiDriver_BASE::stopAllNotes: "all notes off" on every channel, and "sustain off" when asked.</summary>
    public void StopAllNotes(bool stopSustainedNotes = false)
    {
        lock (_lock)
        {
            _driver.StopAllNotes(stopSustainedNotes);
        }
    }

    /// <summary>Renders the OPL at the mixer's rate, running the driver's timer from the samples rendered.</summary>
    public void Read(Span<short> interleavedStereo)
    {
        lock (_lock)
        {
            int even = interleavedStereo.Length & ~1;
            _driver.Opl.Read(interleavedStereo[..even]);
            if (even < interleavedStereo.Length)
            {
                interleavedStereo[even..].Clear();
            }
        }
    }
}
