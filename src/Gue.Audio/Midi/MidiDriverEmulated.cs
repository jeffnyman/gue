namespace Gue.Audio.Midi;

/// <summary>
/// An emulated MIDI device as the output of a MIDI driver: the timer of ScummVM's
/// MidiDriver_Emulated (audio/softsynth/emumidi.h) around an <see cref="IMidiDevice"/>, which
/// stands in for the softsynth's send and sysEx (for the MT-32, MidiDriver_MT32 in
/// audio/softsynth/mt32.cpp, whose part is in <see cref="Mt32.Mt32Emulator"/>).
/// </summary>
/// <remarks>
/// The timer runs at 250 Hz from the samples rendered, as MidiDriver_Emulated::readBuffer does:
/// rendering is split at each tick and the callback runs between exactly those samples, so the
/// tempo does not depend on how the host sizes its buffers. ScummVM counts the samples at the
/// softsynth's own rate (32 kHz for Munt, 128 samples a tick) and lets the mixer resample; here
/// the device renders at the mixer's rate and the ticks are counted there, which keeps the same
/// 4 ms period (in 16.16 fixed point, as ScummVM computes it).
/// </remarks>
internal sealed class MidiDriverEmulated
{
    private const int FixpShift = 16;

    // _baseFreq
    private const int BaseFreq = 250;

    private readonly IMidiDevice _device;
    private readonly int _samplesPerTick;
    private int _nextTick;

    /// <param name="device">The synth.</param>
    /// <param name="rate">The rate <paramref name="device"/> renders at (getRate()).</param>
    public MidiDriverEmulated(IMidiDevice device, int rate)
    {
        _device = device;

        // open(): (getRate() << FIXP_SHIFT) / BASE_FREQ without overflowing
        int d = rate / BaseFreq;
        int r = rate % BaseFreq;
        _samplesPerTick = (d << FixpShift) + (r << FixpShift) / BaseFreq;
    }

    /// <summary>getBaseTempo: 1000000 / _baseFreq, 4000 µs.</summary>
    public static uint BaseTempo => 1000000 / BaseFreq;

    public IMidiDevice Device => _device;

    /// <summary>setTimerCallback: called on every timer tick.</summary>
    public Action? TimerCallback { get; set; }

    /// <summary>MidiDriver_MT32::send.</summary>
    public void Send(uint b) => _device.Send(b);

    /// <summary>MidiDriver_MT32::send(byte status, byte firstOp, byte secondOp).</summary>
    public void Send(byte status, byte firstOp, byte secondOp) => Send(status | ((uint)firstOp << 8) | ((uint)secondOp << 16));

    /// <summary>MidiDriver_MT32::sysEx: a message without its F0 and F7.</summary>
    public void SysEx(ReadOnlySpan<byte> message) => _device.SysEx(message);

    /// <summary>readBuffer: renders interleaved stereo, running the timer callback every tick.</summary>
    public void Read(Span<short> interleavedStereo)
    {
        int len = interleavedStereo.Length / 2;
        var data = interleavedStereo;
        do
        {
            int step = len;
            if (step > (_nextTick >> FixpShift))
            {
                step = _nextTick >> FixpShift;
            }

            _device.Render(data[..(step * 2)]);

            _nextTick -= step << FixpShift;
            if ((_nextTick >> FixpShift) == 0)
            {
                TimerCallback?.Invoke();

                // (onTimer, empty for MidiDriver_MT32)
                _nextTick += _samplesPerTick;
            }

            data = data[(step * 2)..];
            len -= step;
        }
        while (len != 0);
    }
}
