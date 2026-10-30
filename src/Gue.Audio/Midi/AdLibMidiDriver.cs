using System.Diagnostics;
using Gue.Audio.Opl;

namespace Gue.Audio.Midi;

/// <summary>
/// ScummVM's generic AdLib MIDI driver, MidiDriver_ADLIB in audio/adlib.cpp (the "AdLib
/// emulator" music device, which detectDevice(MDT_MIDI | MDT_ADLIB) picks by default), driving
/// a <see cref="DosBoxOpl"/>. General MIDI programs are mapped onto built-in two-operator
/// instruments (g_gmInstruments, and g_gmPercussionInstruments for channel 9); notes get one of
/// the chip's 9 voices, stealing the voice of a lower-priority part when none is free. The
/// envelope modulation of the iMUSE instrument format (Struct10/Struct11, run by the timer)
/// and the timed release of instruments with a duration are kept.
/// </summary>
/// <remarks>
/// <para>
/// Only OPL2 mode is ported. ScummVM opens the driver as an OPL2 unless a game sets
/// PROP_SCUMM_OPL3 (Sam &amp; Max only), so the OPL3 paths (_opl3Mode, the secondary register set,
/// g_gmInstrumentsOPL3 and stereo panning) are left out; in OPL2 mode panning has no effect, as in
/// ScummVM. ScummVM's "auto" OPL emulator for an OPL2 is MAME's; GUE has only DOSBox's.
/// </para>
/// <para>
/// As in ScummVM, a melodic part starts at volume 0 (AdLibPart's _volEff), so nothing is heard on
/// a channel until it gets a volume controller (7); the percussion channel starts at 127.
/// </para>
/// <para>
/// The MidiChannel interface is here as <see cref="AdLibPart"/>, with
/// <see cref="AllocateChannel"/> and <see cref="PercussionChannel"/>; its sysEx_customInstrument
/// ('ADL ' and 'ADLP' instruments) is ported. A SysEx through <see cref="Send(uint)"/> is only
/// warned about, as in ScummVM.
/// </para>
/// </remarks>
internal sealed partial class AdLibMidiDriver : MidiDriver
{
    // MKTAG('A','D','L',' ') and MKTAG('A','D','L','P')
    private const uint TagAdl = 0x41444C20;
    private const uint TagAdlp = 0x41444C50;

    private readonly DosBoxOpl _opl;
    private readonly byte[] _regCache = new byte[256];

    // FIXME (ScummVM): this flag controls a special mode for SCUMM V3 games
    private bool _scummSmallHeader;

    private int _timerCounter;
    private readonly ushort[] _channelTable2 = new ushort[9];
    private int _voiceIndex = -1;
    private int _timerIncrease = 0xD69;
    private int _timerThreshold = 0x411B;
    private readonly ushort[] _curNotTable = new ushort[9];
    private readonly AdLibVoice[] _voices = new AdLibVoice[9];
    private readonly AdLibPart[] _parts = new AdLibPart[32];
    private readonly AdLibPercussionChannel _percussion;

    // randomNr's seed: a function-level static in ScummVM, shared by every driver instance
    private byte _randSeed = 1;

    /// <param name="sampleRate">The rate the OPL renders at.</param>
    public AdLibMidiDriver(int sampleRate)
    {
        // constructor
        for (int i = 0; i < _parts.Length; ++i)
        {
            _parts[i] = new AdLibPart(this, (byte)(i + ((i >= 9) ? 1 : 0)));
            _parts[i].Init();
        }

        _percussion = new AdLibPercussionChannel(this, 9);
        _percussion.Init();

        // open()
        for (int i = 0; i < _voices.Length; i++)
        {
            var voice = new AdLibVoice { Channel = (byte)i };
            voice.S11a.S10 = voice.S10b;
            voice.S11b.S10 = voice.S10a;
            _voices[i] = voice;
        }

        _opl = new DosBoxOpl(sampleRate, OplType.Opl2);

        AdLibWrite(8, 0x40);
        AdLibWrite(0xBD, 0x00);
        AdLibWrite(1, 0x20);

        _opl.Start(OnTimer);
    }

    /// <summary>getBaseTempo: 1000000 / OPL::OPL::kDefaultCallbackFrequency (4000 µs).</summary>
    public override uint BaseTempo => 1000000 / DosBoxOpl.DefaultCallbackFrequency;

    /// <summary>The OPL, whose rendering drives the timer.</summary>
    public DosBoxOpl Opl => _opl;

    /// <summary>setTimerCallback: called on every timer tick (every <see cref="BaseTempo"/> µs of audio).</summary>
    public Action? TimerCallback { get; set; }

    /// <summary>
    /// property(PROP_OLD_ADLIB): older SCUMM games used a different operator volume algorithm,
    /// a slower envelope timer and no note priorities.
    /// </summary>
    public bool OldAdLib
    {
        get => _scummSmallHeader;
        set
        {
            _scummSmallHeader = value;
            if (_scummSmallHeader)
            {
                _timerIncrease = 473;
                _timerThreshold = 1000;
            }
            else
            {
                _timerIncrease = 0xD69;
                _timerThreshold = 0x411B;
            }
        }
    }

    /// <summary>getPercussionChannel: percussion is partially supported.</summary>
    public AdLibPart PercussionChannel => _percussion;

    /// <summary>The number of chip voices playing a note, for tests.</summary>
    internal int ActiveVoices => _voices.Count(v => v.Part is not null);

    public override void Send(uint b) => Send((int)(b & 0xF), b & 0xFFFFFFF0);

    /// <summary>
    /// send(int8 chan, uint32 b): the message goes to part <paramref name="source"/> whatever
    /// channel its status byte names, which supports channels above 15. In ScummVM this overrides
    /// MidiDriver_BASE::send(int8 source, uint32 b), so a parser with a source sends to that part.
    /// </summary>
    public override void Send(int source, uint b)
    {
        int chan = source;

        // byte param3 = (byte)((b >> 24) & 0xFF);
        byte param2 = (byte)((b >> 16) & 0xFF);
        byte param1 = (byte)((b >> 8) & 0xFF);
        byte cmd = (byte)(b & 0xF0);

        AdLibPart part = chan == 9 ? _percussion : _parts[chan];

        switch (cmd)
        {
            case 0x80: // note off
                part.NoteOff(param1);
                break;
            case 0x90: // note on
                part.NoteOn(param1, param2);
                break;
            case 0xA0: // aftertouch
                break; // not supported
            case 0xB0: // control change
                part.ControlChange(param1, param2);
                break;
            case 0xC0: // program change
                part.ProgramChange(param1);
                break;
            case 0xD0: // channel pressure
                break; // not supported
            case 0xE0: // pitch bend
                part.PitchBend((short)((param1 | (param2 << 7)) - 0x2000));
                break;
            case 0xF0: // SysEx
                // we should never get here: SysEx information has to be sent via high-level
                // semantic methods
                Warning("MidiDriver_ADLIB: Receiving SysEx command on a send() call");
                break;
            default:
                Warning($"MidiDriver_ADLIB: Unknown send() command 0x{cmd:X2}");
                break;
        }
    }

    /// <summary>setPitchBendRange.</summary>
    public void SetPitchBendRange(byte channel, uint range)
    {
        AdLibPart part = _parts[channel];

        part.PitchBendFactorValue = (byte)range;
        for (var voice = part.Voice; voice is not null; voice = voice.Next)
        {
            AdLibNoteOn(voice.Channel, (byte)(voice.Note + part.TransposeEff), (part.PitchBendValue * part.PitchBendFactorValue >> 6) + part.DetuneEff);
        }
    }

    /// <summary>allocateChannel: the first part not allocated yet, or null.</summary>
    public AdLibPart? AllocateChannel()
    {
        foreach (var part in _parts)
        {
            if (!part.Allocated)
            {
                part.Allocated = true;
                return part;
            }
        }

        return null;
    }

    /// <summary>close(), less the OPL teardown: turns off every voice.</summary>
    public void Close()
    {
        _opl.Stop();
        foreach (var voice in _voices)
        {
            if (voice.Part is not null)
            {
                McOff(voice);
            }
        }
    }

    // All the code brought over from IMuseAdLib

    private void AdLibWrite(int reg, int value)
    {
        if (_regCache[reg] == (byte)value)
        {
            return;
        }

        _regCache[reg] = (byte)value;

        // OPL::writeReg
        _opl.Write(0x220, reg);
        _opl.Write(0x221, value);
    }

    private byte AdLibGetRegValue(int reg) => _regCache[reg];

    private void OnTimer()
    {
        TimerCallback?.Invoke();

        _timerCounter += _timerIncrease;
        while (_timerCounter >= _timerThreshold)
        {
            _timerCounter -= _timerThreshold;
            for (int i = 0; i != _voices.Length; i++)
            {
                var voice = _voices[i];
                if (voice.Part is null)
                {
                    continue;
                }

                if (voice.Duration != 0 && (voice.Duration = (short)(voice.Duration - 0x11)) <= 0)
                {
                    // (ScummVM returns here, leaving the other voices and steps for the next tick)
                    McOff(voice);
                    return;
                }

                if (voice.S10a.Active != 0)
                {
                    McIncStuff(voice, voice.S10a, voice.S11a);
                }

                if (voice.S10b.Active != 0)
                {
                    McIncStuff(voice, voice.S10b, voice.S11b);
                }
            }
        }
    }

    private void McOff(AdLibVoice voice)
    {
        AdLibKeyOff(voice.Channel);

        var tmp = voice.Prev;

        if (voice.Next is not null)
        {
            voice.Next.Prev = tmp;
        }

        if (tmp is not null)
        {
            tmp.Next = voice.Next;
        }
        else
        {
            voice.Part!.Voice = voice.Next;
        }

        voice.Part = null;
    }

    private void McIncStuff(AdLibVoice voice, Struct10 s10, Struct11 s11)
    {
        var part = voice.Part!;

        byte code = Struct10OnTimer(s10, s11);

        if ((code & 1) != 0)
        {
            switch (s11.Param)
            {
                case 0:
                    voice.Vol2 = (byte)(s10.StartValue + s11.ModifyVal);
                    if (!_scummSmallHeader)
                    {
                        AdLibSetParam(voice.Channel, 0, VolumeTable[VolumeLookup(voice.Vol2, part.VolEff >> 2)]);
                    }
                    else
                    {
                        AdLibSetParam(voice.Channel, 0, voice.Vol2);
                    }

                    break;
                case 13:
                    voice.Vol1 = (byte)(s10.StartValue + s11.ModifyVal);
                    if (voice.TwoChan != 0 && !_scummSmallHeader)
                    {
                        AdLibSetParam(voice.Channel, 13, VolumeTable[VolumeLookup(voice.Vol1, part.VolEff >> 2)]);
                    }
                    else
                    {
                        AdLibSetParam(voice.Channel, 13, voice.Vol1);
                    }

                    break;
                case 30:
                    s11.S10!.ModWheel = (sbyte)s11.ModifyVal;
                    break;
                case 31:
                    s11.S10!.Unk3 = (sbyte)s11.ModifyVal;
                    break;
                default:
                    AdLibSetParam(voice.Channel, s11.Param, s10.StartValue + s11.ModifyVal);
                    break;
            }
        }

        if ((code & 2) != 0 && s11.Flag0x10 != 0)
        {
            AdLibKeyOnOff(voice.Channel);
        }
    }

    private void AdLibKeyOff(int chan)
    {
        int reg = chan + 0xB0;
        AdLibWrite(reg, AdLibGetRegValue(reg) & ~0x20);
    }

    private byte Struct10OnTimer(Struct10 s10, Struct11 s11)
    {
        byte result = 0;

        if (s10.Count != 0 && (s10.Count = (short)(s10.Count - 17)) <= 0)
        {
            s10.Active = 0;
            return 0;
        }

        int i = s10.CurVal + s10.SpeedHi;
        s10.SpeedLoCounter = (ushort)(s10.SpeedLoCounter + s10.SpeedLo);
        if (s10.SpeedLoCounter >= s10.SpeedLoMax)
        {
            s10.SpeedLoCounter = (ushort)(s10.SpeedLoCounter - s10.SpeedLoMax);
            i += s10.Direction;
        }

        if (s10.CurVal != i || s10.ModWheel != s10.ModWheelLast)
        {
            s10.CurVal = (short)i;
            s10.ModWheelLast = s10.ModWheel;
            i = LookupVolume(i, s10.ModWheelLast);
            if (i != s11.ModifyVal)
            {
                s11.ModifyVal = (short)i;
                result = 1;
            }
        }

        if (--s10.NumSteps == 0)
        {
            s10.Active++;
            if (s10.Active > 4)
            {
                if (s10.Loop != 0)
                {
                    s10.Active = 1;
                    result |= 2;
                    Struct10Setup(s10);
                }
                else
                {
                    s10.Active = 0;
                }
            }
            else
            {
                Struct10Setup(s10);
            }
        }

        return result;
    }

    private void AdLibSetParam(int channel, int param, int value)
    {
        Debug.Assert(channel is >= 0 and < 9);

        int reg;
        if (param <= 12)
        {
            reg = Operator2Offsets[channel];
        }
        else if (param <= 25)
        {
            param -= 13;
            reg = Operator1Offsets[channel];
        }
        else if (param <= 27)
        {
            param -= 13;
            reg = channel;
        }
        else if (param is 28 or 29)
        {
            if (param == 28)
            {
                value -= 15;
            }
            else
            {
                value -= 383;
            }

            value *= 16;
            _channelTable2[channel] = (ushort)value;
            AdLibPlayNote(channel, _curNotTable[channel] + value);
            return;
        }
        else
        {
            return;
        }

        var setParams = SetParamTable[param];
        if (setParams.Inversion != 0)
        {
            value = setParams.Inversion - value;
        }

        reg = (byte)(reg + setParams.RegisterBase);
        AdLibWrite(reg, (AdLibGetRegValue(reg) & ~setParams.Mask) | ((byte)value << setParams.Shift));
    }

    private void AdLibKeyOnOff(int channel)
    {
        int reg = channel + 0xB0;
        Debug.Assert(channel is >= 0 and < 9);

        byte val = AdLibGetRegValue(reg);
        AdLibWrite(reg, val & ~0x20);
        AdLibWrite(reg, val | 0x20);
    }

    private void Struct10Setup(Struct10 s10)
    {
        int b = s10.Unk3;
        int f = s10.Active - 1;

        byte t = s10.TableA[f];
        int e = NumSteps(VolumeLookup(t & 0x7F, b));
        if ((t & 0x80) != 0)
        {
            e = RandomNr(e);
        }

        if (e == 0)
        {
            e++;
        }

        s10.NumSteps = s10.SpeedLoMax = (ushort)e;

        int h;
        if (f != 2)
        {
            int c = s10.MaxValue;
            int g = s10.StartValue;
            t = s10.TableB[f];
            int d = LookupVolume(c, (t & 0x7F) - 31);
            if ((t & 0x80) != 0)
            {
                d = RandomNr(d);
            }

            if (d + g > c)
            {
                h = c - g;
            }
            else
            {
                h = d;
                if (d + g < 0)
                {
                    h = -g;
                }
            }

            h -= s10.CurVal;
        }
        else
        {
            h = 0;
        }

        s10.SpeedHi = (short)(h / e);
        if (h < 0)
        {
            h = -h;
            s10.Direction = -1;
        }
        else
        {
            s10.Direction = 1;
        }

        s10.SpeedLo = (ushort)(h % e);
        s10.SpeedLoCounter = 0;
    }

    /// <summary>adlibPlayNote: <paramref name="note"/> is in 128ths of a semitone.</summary>
    private void AdLibPlayNote(int channel, int note)
    {
        byte note2 = (byte)((note >> 7) - 4);
        note2 = (note2 < 128) ? note2 : (byte)0;

        byte oct = (byte)(note2 / 12);
        if (oct > 7)
        {
            oct = 7 << 2;
        }
        else
        {
            oct <<= 2;
        }

        byte notex = (byte)(note2 % 12 + 3);

        byte old = AdLibGetRegValue(channel + 0xB0);
        if ((old & 0x20) != 0)
        {
            old &= unchecked((byte)~0x20);
            if (oct > old)
            {
                if (notex < 6)
                {
                    notex += 12;
                    oct -= 4;
                }
            }
            else if (oct < old)
            {
                if (notex > 11)
                {
                    notex -= 12;
                    oct += 4;
                }
            }
        }

        int i = (notex << 3) + ((note >> 4) & 0x7);
        Debug.Assert(i < NoteFrequencies.Length);
        AdLibWrite(channel + 0xA0, NoteFrequencies[i]);
        AdLibWrite(channel + 0xB0, oct | 0x20);
    }

    private int RandomNr(int a)
    {
        if ((_randSeed & 1) != 0)
        {
            _randSeed >>= 1;
            _randSeed ^= 0xB8;
        }
        else
        {
            _randSeed >>= 1;
        }

        return _randSeed * a >> 8;
    }

    private void PartKeyOff(AdLibPart part, byte note)
    {
        for (var voice = part.Voice; voice is not null; voice = voice.Next)
        {
            if (voice.Note == note)
            {
                if (part.Pedal)
                {
                    voice.WaitForPedal = true;
                }
                else
                {
                    McOff(voice);
                }
            }
        }
    }

    private void PartKeyOn(AdLibPart part, AdLibInstrument instr, byte note, byte velocity)
    {
        var voice = AllocateVoice(part.PriEff);
        if (voice is null)
        {
            return;
        }

        LinkMc(part, voice);
        McKeyOn(voice, instr, note, velocity);
    }

    private AdLibVoice? AllocateVoice(byte pri)
    {
        AdLibVoice? best = null;

        for (int i = 0; i < 9; i++)
        {
            if (++_voiceIndex >= 9)
            {
                _voiceIndex = 0;
            }

            var ac = _voices[_voiceIndex];
            if (ac.Part is null)
            {
                return ac;
            }

            if (ac.Next is null)
            {
                if (ac.Part.PriEff <= pri)
                {
                    pri = ac.Part.PriEff;
                    best = ac;
                }
            }
        }

        // SCUMM V3 games don't have note priorities, first comes wins
        if (_scummSmallHeader)
        {
            return null;
        }

        if (best is not null)
        {
            McOff(best);
        }

        return best;
    }

    private static void LinkMc(AdLibPart part, AdLibVoice voice)
    {
        voice.Part = part;
        voice.Next = part.Voice;
        part.Voice = voice;
        voice.Prev = null;

        if (voice.Next is not null)
        {
            voice.Next.Prev = voice;
        }
    }

    private void McKeyOn(AdLibVoice voice, AdLibInstrument instr, byte note, byte velocity)
    {
        var part = voice.Part!;
        byte vol1, vol2;

        voice.TwoChan = (byte)(instr.Feedback & 1);
        voice.Note = note;
        voice.WaitForPedal = false;
        voice.Duration = instr.Duration;
        if (voice.Duration != 0)
        {
            voice.Duration *= 63;
        }

        if (!_scummSmallHeader)
        {
            vol1 = (byte)((instr.ModScalingOutputLevel & 0x3F) + VolumeLookup(velocity >> 1, instr.ModWaveformSelect >> 2));
        }
        else
        {
            vol1 = (byte)(0x3f - (instr.ModScalingOutputLevel & 0x3F));
        }

        if (vol1 > 0x3F)
        {
            vol1 = 0x3F;
        }

        voice.Vol1 = vol1;

        if (!_scummSmallHeader)
        {
            vol2 = (byte)((instr.CarScalingOutputLevel & 0x3F) + VolumeLookup(velocity >> 1, instr.CarWaveformSelect >> 2));
        }
        else
        {
            vol2 = (byte)(0x3f - (instr.CarScalingOutputLevel & 0x3F));
        }

        if (vol2 > 0x3F)
        {
            vol2 = 0x3F;
        }

        voice.Vol2 = vol2;

        if (!_scummSmallHeader)
        {
            int c = part.VolEff >> 2;
            vol2 = VolumeTable[VolumeLookup(vol2, c)];
            if (voice.TwoChan != 0)
            {
                vol1 = VolumeTable[VolumeLookup(vol1, c)];
            }
        }

        AdLibSetupChannel(voice.Channel, instr, vol1, vol2);
        AdLibNoteOnEx(voice.Channel, (byte)(note + part.TransposeEff), part.DetuneEff + (part.PitchBendValue * part.PitchBendFactorValue >> 6));

        if ((instr.FlagsA & 0x80) != 0)
        {
            McInitStuff(voice, voice.S10a, voice.S11a, instr.FlagsA, instr.ExtraA);
        }
        else
        {
            voice.S10a.Active = 0;
        }

        if ((instr.FlagsB & 0x80) != 0)
        {
            McInitStuff(voice, voice.S10b, voice.S11b, instr.FlagsB, instr.ExtraB);
        }
        else
        {
            voice.S10b.Active = 0;
        }
    }

    private void AdLibSetupChannel(int chan, AdLibInstrument instr, byte vol1, byte vol2)
    {
        Debug.Assert(chan is >= 0 and < 9);

        int channel = Operator1Offsets[chan];
        AdLibWrite(channel + 0x20, instr.ModCharacteristic);
        AdLibWrite(channel + 0x40, (byte)((instr.ModScalingOutputLevel | 0x3F) - vol1));
        AdLibWrite(channel + 0x60, 0xff & ~instr.ModAttackDecay);
        AdLibWrite(channel + 0x80, 0xff & ~instr.ModSustainRelease);
        AdLibWrite(channel + 0xE0, instr.ModWaveformSelect);

        channel = Operator2Offsets[chan];
        AdLibWrite(channel + 0x20, instr.CarCharacteristic);
        AdLibWrite(channel + 0x40, (byte)((instr.CarScalingOutputLevel | 0x3F) - vol2));
        AdLibWrite(channel + 0x60, 0xff & ~instr.CarAttackDecay);
        AdLibWrite(channel + 0x80, 0xff & ~instr.CarSustainRelease);
        AdLibWrite(channel + 0xE0, instr.CarWaveformSelect);

        AdLibWrite(chan + 0xC0, instr.Feedback);
    }

    private void McInitStuff(AdLibVoice voice, Struct10 s10, Struct11 s11, byte flags, InstrumentExtra ie)
    {
        var part = voice.Part!;
        s11.ModifyVal = 0;
        s11.Flag0x40 = (byte)(flags & 0x40);
        s10.Loop = (byte)(flags & 0x20);
        s11.Flag0x10 = (byte)(flags & 0x10);
        s11.Param = ParamTable1[flags & 0xF];
        s10.MaxValue = MaxValTable[flags & 0xF];
        s10.Unk3 = 31;
        if (s11.Flag0x40 != 0)
        {
            s10.ModWheel = (sbyte)(part.ModWheel >> 2);
        }
        else
        {
            s10.ModWheel = 31;
        }

        switch (s11.Param)
        {
            case 0:
                s10.StartValue = voice.Vol2;
                break;
            case 13:
                s10.StartValue = voice.Vol1;
                break;
            case 30:
                s10.StartValue = 31;
                s11.S10!.ModWheel = 0;
                break;
            case 31:
                s10.StartValue = 0;
                s11.S10!.Unk3 = 0;
                break;
            default:
                s10.StartValue = (short)AdLibGetRegValueParam(voice.Channel, s11.Param);
                break;
        }

        Struct10Init(s10, ie);
    }

    private void Struct10Init(Struct10 s10, InstrumentExtra ie)
    {
        s10.Active = 1;
        if (!_scummSmallHeader)
        {
            s10.CurVal = 0;
        }
        else
        {
            s10.CurVal = s10.StartValue;
            s10.StartValue = 0;
        }

        s10.ModWheelLast = 31;
        s10.Count = ie.A;
        if (s10.Count != 0)
        {
            s10.Count *= 63;
        }

        s10.TableA[0] = ie.B;
        s10.TableA[1] = ie.D;
        s10.TableA[2] = ie.F;
        s10.TableA[3] = ie.G;

        s10.TableB[0] = ie.C;
        s10.TableB[1] = ie.E;
        s10.TableB[2] = 0;
        s10.TableB[3] = ie.H;

        Struct10Setup(s10);
    }

    private int AdLibGetRegValueParam(int chan, int param)
    {
        Debug.Assert(chan is >= 0 and < 9);

        int channel;
        if (param <= 12)
        {
            channel = Operator2Offsets[chan];
        }
        else if (param <= 25)
        {
            param -= 13;
            channel = Operator1Offsets[chan];
        }
        else if (param <= 27)
        {
            param -= 13;
            channel = chan;
        }
        else if (param == 28)
        {
            return 0xF;
        }
        else if (param == 29)
        {
            return 0x17F;
        }
        else
        {
            return 0;
        }

        var setParams = SetParamTable[param];
        byte val = AdLibGetRegValue(channel + setParams.RegisterBase);
        val &= setParams.Mask;
        val >>= setParams.Shift;
        if (setParams.Inversion != 0)
        {
            val = (byte)(setParams.Inversion - val);
        }

        return val;
    }

    /// <summary>adlibNoteOn: a new pitch for a sounding note (pitch bend, detune, transpose).</summary>
    private void AdLibNoteOn(int chan, byte note, int mod)
    {
        Debug.Assert(chan is >= 0 and < 9);
        int code = (note << 7) + mod;
        _curNotTable[chan] = (ushort)code;
        AdLibPlayNote(chan, (short)_channelTable2[chan] + code);
    }

    /// <summary>adlibNoteOnEx: the pitch of a new note, clearing the modulation's pitch offset.</summary>
    private void AdLibNoteOnEx(int chan, byte note, int mod)
    {
        Debug.Assert(chan is >= 0 and < 9);

        int code = (note << 7) + mod;
        _curNotTable[chan] = (ushort)code;
        _channelTable2[chan] = 0;
        AdLibPlayNote(chan, code);
    }

    /// <summary>lookupVolume: <paramref name="a"/> scaled by <paramref name="b"/> / 31, signs kept.</summary>
    private static int LookupVolume(int a, int b)
    {
        if (b == 0)
        {
            return 0;
        }

        if (b == 31)
        {
            return a;
        }

        if (a is < -63 or > 63)
        {
            return b * (a + 1) >> 5;
        }

        if (b < 0)
        {
            return a < 0 ? VolumeLookup(-a, -b) : -VolumeLookup(a, -b);
        }

        return a < 0 ? -VolumeLookup(-a, b) : VolumeLookup(a, b);
    }

    /// <summary>InstrumentExtra: the parameters of one envelope modulation.</summary>
    internal readonly record struct InstrumentExtra(byte A, byte B, byte C, byte D, byte E, byte F, byte G, byte H);

    /// <summary>
    /// AdLibInstrument: a two-operator OPL2 voice in the iMUSE format, 30 bytes packed, with up to
    /// two envelope modulations (flags and extra data) and a duration (0 for none).
    /// </summary>
    internal sealed class AdLibInstrument
    {
        /// <summary>sizeof(AdLibInstrument).</summary>
        public const int Size = 30;

        public byte ModCharacteristic;
        public byte ModScalingOutputLevel;
        public byte ModAttackDecay;
        public byte ModSustainRelease;
        public byte ModWaveformSelect;
        public byte CarCharacteristic;
        public byte CarScalingOutputLevel;
        public byte CarAttackDecay;
        public byte CarSustainRelease;
        public byte CarWaveformSelect;
        public byte Feedback;
        public byte FlagsA;
        public InstrumentExtra ExtraA;
        public byte FlagsB;
        public InstrumentExtra ExtraB;
        public byte Duration;

        /// <summary>All zero, as memset leaves it.</summary>
        public AdLibInstrument()
        {
        }

        public AdLibInstrument(
            byte modCharacteristic,
            byte modScalingOutputLevel,
            byte modAttackDecay,
            byte modSustainRelease,
            byte modWaveformSelect,
            byte carCharacteristic,
            byte carScalingOutputLevel,
            byte carAttackDecay,
            byte carSustainRelease,
            byte carWaveformSelect,
            byte feedback,
            byte flagsA,
            InstrumentExtra extraA,
            byte flagsB,
            InstrumentExtra extraB,
            byte duration)
        {
            ModCharacteristic = modCharacteristic;
            ModScalingOutputLevel = modScalingOutputLevel;
            ModAttackDecay = modAttackDecay;
            ModSustainRelease = modSustainRelease;
            ModWaveformSelect = modWaveformSelect;
            CarCharacteristic = carCharacteristic;
            CarScalingOutputLevel = carScalingOutputLevel;
            CarAttackDecay = carAttackDecay;
            CarSustainRelease = carSustainRelease;
            CarWaveformSelect = carWaveformSelect;
            Feedback = feedback;
            FlagsA = flagsA;
            ExtraA = extraA;
            FlagsB = flagsB;
            ExtraB = extraB;
            Duration = duration;
        }

        /// <summary>memcpy from the packed 30-byte layout.</summary>
        public void Load(ReadOnlySpan<byte> data)
        {
            ModCharacteristic = data[0];
            ModScalingOutputLevel = data[1];
            ModAttackDecay = data[2];
            ModSustainRelease = data[3];
            ModWaveformSelect = data[4];
            CarCharacteristic = data[5];
            CarScalingOutputLevel = data[6];
            CarAttackDecay = data[7];
            CarSustainRelease = data[8];
            CarWaveformSelect = data[9];
            Feedback = data[10];
            FlagsA = data[11];
            ExtraA = new(data[12], data[13], data[14], data[15], data[16], data[17], data[18], data[19]);
            FlagsB = data[20];
            ExtraB = new(data[21], data[22], data[23], data[24], data[25], data[26], data[27], data[28]);
            Duration = data[29];
        }

        /// <summary>memcpy from another instrument.</summary>
        public void CopyFrom(AdLibInstrument other)
        {
            ModCharacteristic = other.ModCharacteristic;
            ModScalingOutputLevel = other.ModScalingOutputLevel;
            ModAttackDecay = other.ModAttackDecay;
            ModSustainRelease = other.ModSustainRelease;
            ModWaveformSelect = other.ModWaveformSelect;
            CarCharacteristic = other.CarCharacteristic;
            CarScalingOutputLevel = other.CarScalingOutputLevel;
            CarAttackDecay = other.CarAttackDecay;
            CarSustainRelease = other.CarSustainRelease;
            CarWaveformSelect = other.CarWaveformSelect;
            Feedback = other.Feedback;
            FlagsA = other.FlagsA;
            ExtraA = other.ExtraA;
            FlagsB = other.FlagsB;
            ExtraB = other.ExtraB;
            Duration = other.Duration;
        }
    }

    /// <summary>Struct10: the state of one envelope modulation, stepped by the timer.</summary>
    internal sealed class Struct10
    {
        public byte Active;
        public short CurVal;
        public short Count;
        public ushort MaxValue;
        public short StartValue;
        public byte Loop;
        public readonly byte[] TableA = new byte[4];
        public readonly byte[] TableB = new byte[4];
        public sbyte Unk3;
        public sbyte ModWheel;
        public sbyte ModWheelLast;
        public ushort SpeedLoMax;
        public ushort NumSteps;
        public short SpeedHi;
        public sbyte Direction;
        public ushort SpeedLo;
        public ushort SpeedLoCounter;
    }

    /// <summary>Struct11: what a modulation drives, and its current offset.</summary>
    internal sealed class Struct11
    {
        public short ModifyVal;
        public byte Param;
        public byte Flag0x40;
        public byte Flag0x10;

        /// <summary>The voice's other modulation, which parameters 30 and 31 act on.</summary>
        public Struct10? S10;
    }

    /// <summary>AdLibVoice: one of the chip's 9 voices, linked into its part's list while it plays.</summary>
    internal sealed class AdLibVoice
    {
        public AdLibPart? Part;
        public AdLibVoice? Next;
        public AdLibVoice? Prev;
        public bool WaitForPedal;
        public byte Note;
        public byte Channel;
        public byte TwoChan;
        public byte Vol1;
        public byte Vol2;
        public short Duration;

        public readonly Struct10 S10a = new();
        public readonly Struct11 S11a = new();
        public readonly Struct10 S10b = new();
        public readonly Struct11 S11b = new();
    }

    /// <summary>
    /// AdLibPart: a MIDI channel (ScummVM's MidiChannel) with its program's instrument and the
    /// voices playing its notes.
    /// </summary>
    internal class AdLibPart
    {
        public AdLibVoice? Voice;

        // _pitchBend, _pitchBendFactor
        public short PitchBendValue;
        public byte PitchBendFactorValue = 2;

        public sbyte TransposeEff;
        public byte VolEff;
        public short DetuneEff;
        public byte ModWheel;
        public bool Pedal;
        public byte Program;
        public byte PriEff;
        public byte Pan = 64;
        public readonly AdLibInstrument PartInstr = new();

        public bool Allocated;

        protected readonly AdLibMidiDriver Owner;
        private readonly byte _channel;

        public AdLibPart(AdLibMidiDriver owner, byte channel)
        {
            Owner = owner;
            _channel = channel;
        }

        /// <summary>getNumber.</summary>
        public byte Number => _channel;

        /// <summary>init (the owner and channel are given to the constructor).</summary>
        public virtual void Init()
        {
            PriEff = 127;
            ProgramChange(0);
        }

        public void Release() => Allocated = false;

        public void Send(uint b) => Owner.Send(_channel, b);

        public virtual void NoteOff(byte note) => Owner.PartKeyOff(this, note);

        public virtual void NoteOn(byte note, byte velocity) => Owner.PartKeyOn(this, PartInstr, note, velocity);

        public virtual void ProgramChange(byte program)
        {
            if (program > 127)
            {
                return;
            }

            Program = program;
            PartInstr.CopyFrom(GmInstruments[program]);
        }

        public void PitchBend(short bend)
        {
            PitchBendValue = bend;
            for (var voice = Voice; voice is not null; voice = voice.Next)
            {
                Owner.AdLibNoteOn(voice.Channel, (byte)(voice.Note + TransposeEff), (PitchBendValue * PitchBendFactorValue >> 6) + DetuneEff);
            }
        }

        public void ControlChange(byte control, byte value)
        {
            switch (control)
            {
                case 0:
                case 32:
                    // bank select: not supported
                    break;
                case 1:
                    ModulationWheel(value);
                    break;
                case 7:
                    Volume(value);
                    break;
                case 10:
                    PanPosition(value);
                    break;
                case 16:
                    PitchBendFactor(value);
                    break;
                case 17:
                    Detune(value);
                    break;
                case 18:
                    Priority(value);
                    break;
                case 64:
                    Sustain(value > 0);
                    break;
                case 91:
                    // effects level: not supported
                    break;
                case 93:
                    // chorus level: not supported
                    break;
                case 119:
                    // unknown, used in Simon the Sorcerer 2
                    break;
                case 121:
                    // reset all controllers
                    ModulationWheel(0);
                    PitchBendFactor(0);
                    Detune(0);
                    Sustain(false);
                    break;
                case 123:
                    AllNotesOff();
                    break;
                default:
                    Warning($"AdLib: Unknown control change message {control} ({value})");
                    break;
            }
        }

        public virtual void ModulationWheel(byte value)
        {
            ModWheel = value;
            for (var voice = Voice; voice is not null; voice = voice.Next)
            {
                if (voice.S10a.Active != 0 && voice.S11a.Flag0x40 != 0)
                {
                    voice.S10a.ModWheel = (sbyte)(ModWheel >> 2);
                }

                if (voice.S10b.Active != 0 && voice.S11b.Flag0x40 != 0)
                {
                    voice.S10b.ModWheel = (sbyte)(ModWheel >> 2);
                }
            }
        }

        public void Volume(byte value)
        {
            VolEff = value;
            for (var voice = Voice; voice is not null; voice = voice.Next)
            {
                Owner.AdLibSetParam(voice.Channel, 0, VolumeTable[VolumeLookup(voice.Vol2, VolEff >> 2)]);
                if (voice.TwoChan != 0)
                {
                    Owner.AdLibSetParam(voice.Channel, 13, VolumeTable[VolumeLookup(voice.Vol1, VolEff >> 2)]);
                }
            }
        }

        /// <summary>panPosition: only remembered; in OPL2 mode it has no effect.</summary>
        public void PanPosition(byte value) => Pan = value;

        public virtual void PitchBendFactor(byte value)
        {
            PitchBendFactorValue = value;
            for (var voice = Voice; voice is not null; voice = voice.Next)
            {
                Owner.AdLibNoteOn(voice.Channel, (byte)(voice.Note + TransposeEff), (PitchBendValue * PitchBendFactorValue >> 6) + DetuneEff);
            }
        }

        public virtual void Detune(short value)
        {
            DetuneEff = value;
            for (var voice = Voice; voice is not null; voice = voice.Next)
            {
                Owner.AdLibNoteOn(voice.Channel, (byte)(voice.Note + TransposeEff), ((PitchBendValue * PitchBendFactorValue) >> 6) + DetuneEff);
            }
        }

        public void Transpose(sbyte value)
        {
            TransposeEff = value;
            for (var voice = Voice; voice is not null; voice = voice.Next)
            {
                Owner.AdLibNoteOn(voice.Channel, (byte)(voice.Note + TransposeEff), (PitchBendValue * PitchBendFactorValue >> 6) + DetuneEff);
            }
        }

        public virtual void Priority(byte value) => PriEff = value;

        public virtual void Sustain(bool value)
        {
            Pedal = value;
            if (!value)
            {
                for (var voice = Voice; voice is not null; voice = voice.Next)
                {
                    if (voice.WaitForPedal)
                    {
                        Owner.McOff(voice);
                    }
                }
            }
        }

        public void AllNotesOff()
        {
            while (Voice is not null)
            {
                Owner.McOff(Voice);
            }
        }

        /// <summary>
        /// sysEx_customInstrument: an 'ADL ' instrument (30 bytes, AdLibInstrument's layout)
        /// replaces the program's. Sam &amp; Max allows for instrument overwrites.
        /// </summary>
        public virtual void SysExCustomInstrument(uint type, ReadOnlySpan<byte> instr)
        {
            if (type == TagAdl && instr.Length == AdLibInstrument.Size)
            {
                PartInstr.Load(instr);
            }
            else if (type != TagAdl)
            {
                Warning($"AdLibPart: Receiving '{TagToString(type)}' instrument data. Probably loading a savegame with that sound setting");
            }
        }

        /// <summary>tag2str.</summary>
        protected static string TagToString(uint type) =>
            $"{(char)(type >> 24)}{(char)((type >> 16) & 0xFF)}{(char)((type >> 8) & 0xFF)}{(char)(type & 0xFF)}";
    }

    /// <summary>
    /// AdLibPercussionChannel: MIDI channel 9, where each key plays its own instrument (the GM
    /// percussion map, or a custom 'ADLP' instrument).
    /// </summary>
    internal sealed class AdLibPercussionChannel(AdLibMidiDriver owner, byte channel) : AdLibPart(owner, channel)
    {
        private readonly byte[] _notes = new byte[256];
        private readonly AdLibInstrument?[] _customInstruments = new AdLibInstrument?[256];

        public override void Init()
        {
            base.Init();
            PriEff = 0;
            VolEff = 127;

            // the custom instruments data starts out empty
        }

        public override void NoteOff(byte note)
        {
            if (_customInstruments[note] is not null)
            {
                note = _notes[note];
            }

            // This used to ignore note off events, since the builtin percussion instrument data
            // has a duration value, which causes the percussion notes to stop automatically. This
            // is not the case for (Groovie's) custom percussion instruments though.
            Owner.PartKeyOff(this, note);
        }

        public override void NoteOn(byte note, byte velocity)
        {
            // the custom instruments have priority over the default mapping
            var inst = _customInstruments[note];
            if (inst is not null)
            {
                note = _notes[note];
            }

            if (inst is null)
            {
                // use the default GM to FM mapping as a fallback; ScummVM reads past the 128
                // entries of the map for a key above 127, which is taken as no instrument here
                byte key = note < GmPercussionInstrumentMap.Length ? GmPercussionInstrumentMap[note] : (byte)0xFF;
                if (key != 0xFF)
                {
                    inst = GmPercussionInstruments[key];
                }
            }

            if (inst is null)
            {
                // "No instrument FM definition for GM percussion key"
                return;
            }

            Owner.PartKeyOn(this, inst, note, velocity);
        }

        public override void ProgramChange(byte program)
        {
        }

        public override void ModulationWheel(byte value)
        {
        }

        public override void PitchBendFactor(byte value)
        {
        }

        public override void Detune(short value)
        {
        }

        public override void Priority(byte value)
        {
        }

        public override void Sustain(bool value)
        {
        }

        /// <summary>
        /// sysEx_customInstrument: an 'ADLP' instrument is the key it is for, the note to play
        /// instead, and the eleven register bytes.
        /// </summary>
        public override void SysExCustomInstrument(uint type, ReadOnlySpan<byte> instr)
        {
            // ScummVM only checks that there is data and reads the 13 bytes regardless; shorter
            // data is ignored here
            if (type == TagAdlp && instr.Length >= 13)
            {
                byte note = instr[0];
                _notes[note] = instr[1];

                // allocate memory for the new instrument
                _customInstruments[note] ??= new AdLibInstrument();

                // save the new instrument data
                var custom = _customInstruments[note]!;
                custom.ModCharacteristic = instr[2];
                custom.ModScalingOutputLevel = instr[3];
                custom.ModAttackDecay = instr[4];
                custom.ModSustainRelease = instr[5];
                custom.ModWaveformSelect = instr[6];
                custom.CarCharacteristic = instr[7];
                custom.CarScalingOutputLevel = instr[8];
                custom.CarAttackDecay = instr[9];
                custom.CarSustainRelease = instr[10];
                custom.CarWaveformSelect = instr[11];
                custom.Feedback = instr[12];
            }
            else if (type != TagAdlp)
            {
                Warning($"AdLibPercussionChannel: Receiving '{TagToString(type)}' instrument data. Probably loading a savegame with that sound setting");
            }
        }
    }
}
