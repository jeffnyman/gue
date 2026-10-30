namespace Gue.Audio.Opl;

/// <summary>The chip configurations of ScummVM's OPL::Config::OplType.</summary>
internal enum OplType
{
    /// <summary>A single OPL2 (AdLib): 9 two-operator voices, mono.</summary>
    Opl2,

    /// <summary>Two OPL2s, one per stereo side (early Sound Blaster Pro).</summary>
    DualOpl2,

    /// <summary>An OPL3 (Sound Blaster Pro 2 / 16): 18 two-operator voices, stereo.</summary>
    Opl3,
}

/// <summary>
/// An OPL chip on top of the DOSBox emulator, with the port protocol of a real card and a timer
/// callback that runs at a fixed frequency in sample time. Port of ScummVM's
/// audio/softsynth/opl/dosbox.cpp (OPL::DOSBox::OPL) and EmulatedChip::readBuffer in
/// audio/chip.cpp. The timer registers (2, 3 and 4) are swallowed like the original's
/// Chip::write does; nothing here reads the chip status, so the timers themselves are not
/// emulated. Output is always interleaved stereo: OPL2 output is duplicated into both sides
/// (ScummVM plays a mono stream, which its mixer spreads to both sides the same way).
/// </summary>
internal sealed class DosBoxOpl
{
    /// <summary>OPL::OPL::kDefaultCallbackFrequency.</summary>
    public const int DefaultCallbackFrequency = 250;

    private const int FixpShift = 16;
    private const int BlockLength = 512;

    private readonly OplType _type;
    private readonly int _rate;
    private readonly DbOplChip _emulator = new();
    private readonly byte[] _regDual = new byte[2];
    private readonly int[] _tempBuffer = new int[BlockLength * 2];
    private int _regNormal;
    private int _nextTick;
    private int _samplesPerTick;
    private Action? _callback;

    public DosBoxOpl(int sampleRate, OplType type)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sampleRate, 0);
        _rate = sampleRate;
        _type = type;

        // OPL::init
        _emulator.Setup((uint)sampleRate);
        if (_type == OplType.DualOpl2)
        {
            // set up OPL3 mode in the handler: the two OPL2s are its two register sets
            _emulator.WriteReg(0x105, 1);
        }
    }

    public OplType Type => _type;

    public int SampleRate => _rate;

    /// <summary>OPL::isStereo: dual OPL2 and OPL3 produce stereo.</summary>
    public bool IsStereo => _type != OplType.Opl2;

    /// <summary>
    /// EmulatedChip::start/startCallbacks: calls <paramref name="callback"/> at
    /// <paramref name="timerFrequency"/> Hz, counted in rendered samples.
    /// </summary>
    public void Start(Action callback, int timerFrequency = DefaultCallbackFrequency)
    {
        // EmulatedChip::setCallbackFrequency: (rate << FIXP_SHIFT) / freq without overflowing
        int d = _rate / timerFrequency;
        int r = _rate % timerFrequency;
        _samplesPerTick = (d << FixpShift) + (r << FixpShift) / timerFrequency;
        _callback = callback;
    }

    /// <summary>EmulatedChip::stop: no more timer callbacks.</summary>
    public void Stop() => _callback = null;

    private static bool IsTimerRegister(int reg) => reg is 0x02 or 0x03 or 0x04;

    /// <summary>
    /// OPL::write: even ports (0x220/0x222/0x388) select a register, odd ports write it. On an
    /// OPL3 port 0x222 selects the second register set; on dual OPL2 0x220/0x221 is the left chip,
    /// 0x222/0x223 the right one and 0x388/0x389 both.
    /// </summary>
    public void Write(int port, int val)
    {
        if ((port & 1) != 0)
        {
            switch (_type)
            {
                case OplType.Opl2:
                case OplType.Opl3:
                    if (!IsTimerRegister(_regNormal))
                    {
                        _emulator.WriteReg((uint)_regNormal, (byte)val);
                    }

                    break;
                case OplType.DualOpl2:
                    if ((port & 0x8) == 0)
                    {
                        // not a 0x??8 port: a specific side
                        int index = (port & 2) >> 1;
                        DualWrite(index, _regDual[index], (byte)val);
                    }
                    else
                    {
                        // both sides
                        DualWrite(0, _regDual[0], (byte)val);
                        DualWrite(1, _regDual[1], (byte)val);
                    }

                    break;
            }
        }
        else
        {
            // ask the handler for the address, clipped to the chip's range
            switch (_type)
            {
                case OplType.Opl2:
                    _regNormal = (int)(_emulator.WriteAddr((uint)port, (byte)val) & 0xff);
                    break;
                case OplType.Opl3:
                    _regNormal = (int)(_emulator.WriteAddr((uint)port, (byte)val) & 0x1ff);
                    break;
                case OplType.DualOpl2:
                    if ((port & 0x8) == 0)
                    {
                        int index = (port & 2) >> 1;
                        _regDual[index] = (byte)(val & 0xff);
                    }
                    else
                    {
                        _regDual[0] = (byte)(val & 0xff);
                        _regDual[1] = (byte)(val & 0xff);
                    }

                    break;
            }
        }
    }

    /// <summary>OPL::dualWrite: an OPL2 register write to one side of the OPL3 that plays two OPL2s.</summary>
    private void DualWrite(int index, byte reg, byte val)
    {
        // no OPL3 features: disabling OPL3 mode is not allowed
        if (reg == 5)
        {
            return;
        }

        // only four waveforms
        if (reg is >= 0xE0 and <= 0xE8)
        {
            val &= 3;
        }

        if (IsTimerRegister(reg))
        {
            return;
        }

        // panning: each chip plays on its own side
        if (reg is >= 0xC0 and <= 0xC8)
        {
            val &= 15;
            val |= index != 0 ? (byte)0xA0 : (byte)0x50;
        }

        uint fullReg = (uint)(reg + (index != 0 ? 0x100 : 0));
        _emulator.WriteReg(fullReg, val);
    }

    /// <summary>
    /// EmulatedChip::readBuffer: renders interleaved stereo frames, firing the timer callback
    /// whenever a tick's worth of samples has been generated, so callbacks fall between exactly
    /// the samples they would on the original regardless of the buffer size.
    /// </summary>
    public void Read(Span<short> interleavedStereo)
    {
        int len = interleavedStereo.Length / 2;
        int offset = 0;

        if (_callback is null)
        {
            Generate(interleavedStereo[..(len * 2)]);
            return;
        }

        do
        {
            int step = len;
            if (step > (_nextTick >> FixpShift))
            {
                step = _nextTick >> FixpShift;
            }

            Generate(interleavedStereo.Slice(offset, step * 2));

            _nextTick -= step << FixpShift;
            if ((_nextTick >> FixpShift) == 0)
            {
                _callback?.Invoke();
                _nextTick += _samplesPerTick;
            }

            offset += step * 2;
            len -= step;
        }
        while (len > 0);
    }

    /// <summary>OPL::generateSamples, always writing stereo frames.</summary>
    private void Generate(Span<short> buffer)
    {
        int frames = buffer.Length / 2;
        int pos = 0;
        if (IsStereo && _emulator.Opl3Active)
        {
            // dual OPL2, or OPL3 in OPL3 mode: stereo
            while (frames > 0)
            {
                int readSamples = Math.Min(frames, BlockLength);
                _emulator.GenerateBlock3((uint)readSamples, _tempBuffer);
                for (int i = 0; i < readSamples * 2; i++)
                {
                    buffer[pos + i] = Clip(_tempBuffer[i]);
                }

                pos += readSamples * 2;
                frames -= readSamples;
            }
        }
        else
        {
            // OPL2, or OPL3 in OPL2 compatibility mode: mono, duplicated into both sides
            while (frames > 0)
            {
                int readSamples = Math.Min(frames, BlockLength);
                _emulator.GenerateBlock2((uint)readSamples, _tempBuffer);
                for (int i = 0, j = 0; i < readSamples; i++, j += 2)
                {
                    buffer[pos + j] = buffer[pos + j + 1] = Clip(_tempBuffer[i]);
                }

                pos += readSamples * 2;
                frames -= readSamples;
            }
        }
    }

    // ScummVM stores the emulator's int32 samples straight into int16 (wrapping on overflow);
    // saturating is the deliberate, safer difference also made in Daventry's port.
    private static short Clip(int sample) => (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
}
