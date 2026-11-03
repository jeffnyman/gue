namespace Gue.ZVision.Sound;

/// <summary>
/// Port of ScummVM's <c>MidiManager</c> (<c>sound/midi.cpp</c>): single notes held on free MIDI
/// channels, for Nemesis's flute and piano puzzles. ScummVM opens its default device, which with
/// no MIDI device set up is its AdLib driver; here the engine hands in what sends to that driver,
/// or nothing.
/// </summary>
internal sealed class MidiManager
{
    private readonly Action<uint>? _send;
    private readonly bool _mt32;
    private readonly (bool Playing, byte Note)[] _activeChannels = new (bool, byte)[16];

    public MidiManager(Action<uint>? send, bool mt32 = false)
    {
        _send = send;
        _mt32 = mt32;
    }

    public bool IsAvailable => _send is not null;

    public void Stop()
    {
        for (int i = 0; i < 16; i++)
        {
            NoteOff(i);
        }
    }

    public void NoteOn(int channel, byte note, byte velocity)
    {
        _activeChannels[channel] = (true, note);
        Send((byte)(0x90 | channel), note, velocity);
    }

    public void NoteOff(int channel)
    {
        if (_activeChannels[channel].Playing)
        {
            _activeChannels[channel].Playing = false;
            Send((byte)(0x80 | channel), _activeChannels[channel].Note);
        }
    }

    /// <summary>getFreeChannel: the first channel with no note, or -1.</summary>
    public int GetFreeChannel()
    {
        // an MT-32 plays nothing on MIDI channel 0
        for (int i = _mt32 ? 1 : 0; i < 16; i++)
        {
            if (!_activeChannels[i].Playing)
            {
                return i;
            }
        }

        return -1;
    }

    public void SetVolume(int channel, byte volume) => Send((byte)(0xB0 | channel), 0x07, (byte)(volume >> 1));

    public void SetBalance(int channel, sbyte balance) => Send((byte)(0xB0 | channel), 0x08, (byte)((byte)(balance + 128) >> 1));

    public void SetPan(int channel, sbyte pan) => Send((byte)(0xB0 | channel), 0x0A, (byte)((byte)(pan + 128) >> 1));

    public void SetProgram(int channel, byte program) => Send((byte)(0xC0 | channel), program);

    private void Send(byte status, byte data1 = 0, byte data2 = 0)
    {
        // ScummVM asserts the data bytes are below 0x80; the scripts' notes and programs are
        _send?.Invoke(status | (uint)(data1 & 0x7F) << 8 | (uint)(data2 & 0x7F) << 16);
    }
}
