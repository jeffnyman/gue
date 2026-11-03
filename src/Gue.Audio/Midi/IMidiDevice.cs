namespace Gue.Audio.Midi;

/// <summary>
/// A device that takes MIDI messages and renders what it plays: what a MIDI driver sends to.
/// Channel messages are packed like ScummVM's MidiDriver::send (status | data1 &lt;&lt; 8 |
/// data2 &lt;&lt; 16); system exclusive messages come without their F0 and F7.
/// </summary>
internal interface IMidiDevice
{
    void Send(uint message);

    void SysEx(ReadOnlySpan<byte> message);

    /// <summary>Renders interleaved stereo.</summary>
    void Render(Span<short> interleavedStereo);
}
