using System.Buffers.Binary;
using Gue.Audio.Midi;
using Gue.Audio.Opl;
using Gue.Core.Hosting;

namespace Gue.Audio.Tests;

/// <summary>
/// Reads Return to Zork's SAMPLE.AD and its XMIDI music straight from the game files, without
/// Gue.Made: the MADE archive's index (ScummVM's ResourceReader::open and loadIndex).
/// </summary>
internal static class RtzMusic
{
    public const int SampleRate = 44100;

    public static byte[]? InstrumentBank()
    {
        var folder = GameLibrary.Folder("return-to-zork");
        var path = folder is null ? null : Path.Combine(folder, "SAMPLE.AD");
        return path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public static byte[]? Xmidi(int index)
    {
        var folder = GameLibrary.Folder(Path.Combine("return-to-zork", "scummvm"));
        var path = folder is null ? null : Path.Combine(folder, "RTZCD.PRJ");
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        using var file = File.OpenRead(path);
        var reader = new BinaryReader(file);
        file.Position = 0x18;
        int indexCount = reader.ReadUInt16();
        for (int i = 0; i < indexCount; i++)
        {
            file.Position = 0x1A + i * 24;
            uint type = BinaryPrimitives.ReverseEndianness(reader.ReadUInt32());
            uint indexOffset = reader.ReadUInt32();
            if (type != 0x584D4944) // 'XMID'
            {
                continue;
            }

            file.Position = indexOffset + 16;
            int count1 = reader.ReadUInt16();
            int count2 = reader.ReadUInt16();
            reader.ReadUInt16();
            int count = Math.Max(count1, count2);
            if (index <= 0 || index >= count)
            {
                return null;
            }

            file.Position += index * 8;
            uint offset = reader.ReadUInt32();
            uint size = reader.ReadUInt32();
            if (size <= 62)
            {
                return null;
            }

            file.Position = offset + 62;
            return reader.ReadBytes((int)size - 62);
        }

        return null;
    }

    /// <summary>Renders <paramref name="seconds"/> of audio in buffers of an awkward size, like a host would.</summary>
    public static short[] Render(IAudioSource player, double seconds, int bufferFrames = 1013)
    {
        var output = new short[(int)(seconds * SampleRate) * 2];
        for (int pos = 0; pos < output.Length; pos += bufferFrames * 2)
        {
            int length = Math.Min(bufferFrames * 2, output.Length - pos);
            player.Read(output.AsSpan(pos, length));
        }

        return output;
    }

    public static double Rms(ReadOnlySpan<short> samples)
    {
        double sum = 0;
        foreach (short s in samples)
        {
            sum += (double)s * s;
        }

        return samples.Length == 0 ? 0 : Math.Sqrt(sum / samples.Length);
    }

    /// <summary>RMS of each second of stereo audio.</summary>
    public static double[] RmsPerSecond(short[] samples) =>
        [.. Enumerable.Range(0, samples.Length / (SampleRate * 2)).Select(s => Rms(samples.AsSpan(s * SampleRate * 2, SampleRate * 2)))];
}

public class XmidiDecodingTests
{
    [Fact]
    public void XmidiDeltaSumsBytesUntilTheStatusByte()
    {
        byte[] data = [0x7F, 0x7F, 0x05, 0x90, 0x3C];
        int pos = 0;

        Assert.Equal(0x7Fu + 0x7F + 5, MidiParserXmidi.ReadVlq2(data, ref pos));
        Assert.Equal(3, pos); // the status byte is not consumed
    }

    [Fact]
    public void XmidiDeltaOfZeroWhenAnEventFollowsDirectly()
    {
        byte[] data = [0xB0];
        int pos = 0;

        Assert.Equal(0u, MidiParserXmidi.ReadVlq2(data, ref pos));
        Assert.Equal(0, pos);
    }

    [Theory]
    [InlineData(new byte[] { 0x00 }, 0u, 1)]
    [InlineData(new byte[] { 0x7F }, 0x7Fu, 1)]
    [InlineData(new byte[] { 0x81, 0x00 }, 0x80u, 2)]
    [InlineData(new byte[] { 0xFF, 0x7F }, 0x3FFFu, 2)]
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F }, 0x0FFFFFFFu, 4)]
    public void NoteDurationsAreStandardVariableLengthQuantities(byte[] data, uint expected, int length)
    {
        int pos = 0;
        Assert.Equal(expected, MidiParser.ReadVlq(data, ref pos));
        Assert.Equal(length, pos);
    }

    /// <summary>A minimal XDIR-less XMIDI: FORM XMID with one EVNT chunk.</summary>
    internal static byte[] BuildXmidi(params byte[] events)
    {
        var evnt = new List<byte>("EVNT"u8.ToArray());
        evnt.AddRange(BigEndian(events.Length));
        evnt.AddRange(events);
        if ((events.Length & 1) != 0)
        {
            evnt.Add(0);
        }

        var form = new List<byte>("FORM"u8.ToArray());
        form.AddRange(BigEndian(4 + evnt.Count));
        form.AddRange("XMID"u8.ToArray());
        form.AddRange(evnt);
        return [.. form];
    }

    private static byte[] BigEndian(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    /// <summary>Records what the parser sends, as a MidiDriver.</summary>
    private sealed class RecordingDriver : MidiDriver
    {
        public List<(int Time, uint Message)> Messages { get; } = [];

        public List<byte> MetaEvents { get; } = [];

        public int Now { get; set; }

        public override uint BaseTempo => 4000;

        public override void Send(uint b) => Messages.Add((Now, b));

        public override void MetaEvent(int source, byte type, ReadOnlySpan<byte> data) => MetaEvents.Add(type);
    }

    private static (MidiParserXmidi Parser, RecordingDriver Driver) Load(byte[] xmidi)
    {
        var driver = new RecordingDriver();
        var parser = new MidiParserXmidi(source: 0);
        parser.SetMidiDriver(driver);
        parser.SetTimerRate(driver.BaseTempo);
        parser.Property(MidiParser.MpSendSustainOffOnNotesOff, 1);
        Assert.True(parser.LoadMusic(xmidi));
        return (parser, driver);
    }

    private static void RunTimer(MidiParserXmidi parser, RecordingDriver driver, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            driver.Now = i;
            parser.OnTimer();
        }
    }

    [Fact]
    public void ANoteIsTurnedOffAfterItsDuration()
    {
        // note on C4 at once for 60 ticks (half a second at 120 ticks/s), then end of track 120 ticks later
        var (parser, driver) = Load(BuildXmidi(0x90, 0x3C, 0x64, 0x3C, 0x78, 0xFF, 0x2F, 0x00));
        Assert.Equal(60u, parser.Ppqn);
        Assert.Equal(8333u, parser.MicrosecondsPerTick);

        RunTimer(parser, driver, 300); // the track ends after a second, 250 periods

        var noteOn = driver.Messages.Single(m => m.Message == 0x643C90);
        var noteOff = driver.Messages.First(m => (m.Message & 0xFFFF) == 0x3C80);

        // 60 ticks * 8333 µs = 499980 µs = 125 timer periods of 4 ms
        Assert.Equal(0, noteOn.Time);
        Assert.InRange(noteOff.Time - noteOn.Time, 124, 126);
        Assert.False(parser.IsPlaying);
        Assert.Contains((byte)0x2F, driver.MetaEvents);
    }

    [Fact]
    public void ZeroVelocityIsANoteOffAndZeroLengthIsOneTick()
    {
        var (parser, driver) = Load(BuildXmidi(0x90, 0x40, 0x50, 0x00, 0x0A, 0xFF, 0x2F, 0x00));

        RunTimer(parser, driver, 20);

        var on = driver.Messages.Single(m => m.Message == 0x504090);
        var off = driver.Messages.First(m => (m.Message & 0xFFFF) == 0x4080);
        Assert.InRange(off.Time - on.Time, 1, 3); // one tick: 8.3 ms
    }

    [Fact]
    public void ForNextLoopsRepeatTheirBody()
    {
        // FOR 3 times: note, delta 10; NEXT; end
        var (parser, driver) = Load(BuildXmidi(
            0xB0, 0x74, 0x03,
            0x90, 0x30, 0x40, 0x05,
            0x0A, 0xB0, 0x75, 0x7F,
            0xFF, 0x2F, 0x00));

        RunTimer(parser, driver, 200);

        Assert.Equal(3, driver.Messages.Count(m => m.Message == 0x403090));
        Assert.False(parser.IsPlaying);
    }

    [Fact]
    public void UnloadSendsAllNotesOffAndSustainOff()
    {
        var (parser, driver) = Load(BuildXmidi(0x90, 0x3C, 0x64, 0x7F, 0x7F, 0x7F, 0xFF, 0x2F, 0x00));
        RunTimer(parser, driver, 2);
        driver.Messages.Clear();

        parser.UnloadMusic();

        Assert.False(parser.IsPlaying);
        Assert.Contains(driver.Messages, m => (m.Message & 0xFFFF) == 0x3C80); // the hanging note
        for (int channel = 0; channel < 16; channel++)
        {
            Assert.Contains(driver.Messages, m => m.Message == (uint)(0xB0 | channel | 0x7B << 8));
            Assert.Contains(driver.Messages, m => m.Message == (uint)(0xB0 | channel | 0x40 << 8));
        }
    }

    [Fact]
    public void PauseStopsTheTimerAndResumeContinues()
    {
        var (parser, driver) = Load(BuildXmidi(0x78, 0x90, 0x3C, 0x64, 0x05, 0xFF, 0x2F, 0x00));
        parser.PausePlaying();
        RunTimer(parser, driver, 300);
        Assert.DoesNotContain(driver.Messages, m => m.Message == 0x643C90);

        parser.ResumePlaying();
        RunTimer(parser, driver, 300);
        Assert.Contains(driver.Messages, m => m.Message == 0x643C90);
    }
}

public class OplTests
{
    [Fact]
    public void TimerCallbacksFollowTheSamplesRendered()
    {
        var opl = new DosBoxOpl(44100, OplType.Opl3);
        int callbacks = 0;
        opl.Start(() => callbacks++);

        // a second of audio in odd buffer sizes: 250 callbacks, the first one at sample 0
        var buffer = new short[777 * 2];
        int frames = 0;
        while (frames < 44100)
        {
            int n = Math.Min(777, 44100 - frames);
            opl.Read(buffer.AsSpan(0, n * 2));
            frames += n;
        }

        Assert.InRange(callbacks, 250, 251);
    }

    [Fact]
    public void Opl3ModeIsStereo()
    {
        var opl = new DosBoxOpl(44100, OplType.Opl3);
        Assert.True(opl.IsStereo);
        Assert.False(new DosBoxOpl(44100, OplType.Opl2).IsStereo);
    }
}

/// <summary>Return to Zork's music through the Miles AdLib driver. Skipped without the game data.</summary>
public class MilesAdLibTests
{
    private static string? ScratchFolder()
    {
        var folder = Environment.GetEnvironmentVariable("GUE_WAV_OUT");
        return string.IsNullOrEmpty(folder) ? null : folder;
    }

    [Fact]
    public void SampleAdLoads()
    {
        var bank = RtzMusic.InstrumentBank();
        if (bank is null)
        {
            return;
        }

        var instruments = MilesAdLibInstrumentBank.Load(bank);

        Assert.InRange(instruments.Length, 50, 400);
        Assert.Contains(instruments, i => i.BankId == 127); // percussion
        Assert.Contains(instruments, i => i.BankId == 0 && i.PatchId == 0);
    }

    [Fact]
    public void TheParserReadsRealMusic()
    {
        var xmidi = RtzMusic.Xmidi(135);
        if (xmidi is null)
        {
            return;
        }

        var parser = new MidiParserXmidi(source: 0);
        var driver = new CountingDriver();
        parser.SetMidiDriver(driver);
        parser.SetTimerRate(4000);
        Assert.True(parser.LoadMusic(xmidi));

        Assert.True(parser.NumTracks >= 1);
        Assert.Equal(60u, parser.Ppqn);
        Assert.Equal(500000u, parser.Tempo);
        Assert.True(parser.IsPlaying);

        // ten seconds of timer ticks
        for (int i = 0; i < 2500; i++)
        {
            parser.OnTimer();
        }

        // music 135 is sparse: seven notes in its first ten seconds
        Assert.True(driver.NoteOns >= 7, $"{driver.NoteOns} note ons");
        Assert.True(driver.ProgramChanges > 0);
        Assert.Equal(500000u, parser.Tempo); // XMIDI tempo events are forced to 500000
    }

    private sealed class CountingDriver : MidiDriver
    {
        public int NoteOns { get; private set; }

        public int ProgramChanges { get; private set; }

        public override uint BaseTempo => 4000;

        public override void Send(uint b)
        {
            if ((b & 0xF0) == 0x90 && (b >> 16) != 0)
            {
                NoteOns++;
            }
            else if ((b & 0xF0) == 0xC0)
            {
                ProgramChanges++;
            }
        }
    }

    [Fact]
    public void Music135PlaysAndStops()
    {
        var bank = RtzMusic.InstrumentBank();
        var xmidi = RtzMusic.Xmidi(135);
        if (bank is null || xmidi is null)
        {
            return;
        }

        var player = new XmidiAdLibPlayer(RtzMusic.SampleRate, bank);
        Assert.False(player.IsPlaying);
        player.Play(xmidi);
        Assert.True(player.IsPlaying);

        var audio = RtzMusic.Render(player, 10);
        var rms = RtzMusic.RmsPerSecond(audio);

        Assert.True(rms.Max() > 300, $"too quiet: {string.Join(", ", rms.Select(r => (int)r))}");
        Assert.True(rms.Max() - rms.Min() > 50, $"RMS does not change: {string.Join(", ", rms.Select(r => (int)r))}");
        int clipped = audio.Count(s => s is short.MaxValue or short.MinValue);
        Assert.True(clipped < audio.Length / 1000, $"{clipped} clipped samples");

        player.Stop();
        Assert.False(player.IsPlaying);

        // the notes die away after stopping
        RtzMusic.Render(player, 2);
        var after = RtzMusic.Render(player, 0.5);
        Assert.True(RtzMusic.Rms(after) < 20, $"still sounding: {RtzMusic.Rms(after)}");
    }

    [Fact]
    public void TempoDoesNotDependOnTheBufferSize()
    {
        var bank = RtzMusic.InstrumentBank();
        var xmidi = RtzMusic.Xmidi(135);
        if (bank is null || xmidi is null)
        {
            return;
        }

        var small = new XmidiAdLibPlayer(RtzMusic.SampleRate, bank);
        small.Play(xmidi);
        var large = new XmidiAdLibPlayer(RtzMusic.SampleRate, bank);
        large.Play(xmidi);

        var a = RtzMusic.Render(small, 3, bufferFrames: 64);
        var b = RtzMusic.Render(large, 3, bufferFrames: 8192);

        Assert.Equal(a, b);
    }

    [Fact]
    public void PlayingAgainRestarts()
    {
        var bank = RtzMusic.InstrumentBank();
        var first = RtzMusic.Xmidi(114);
        var second = RtzMusic.Xmidi(119);
        if (bank is null || first is null || second is null)
        {
            return;
        }

        var player = new XmidiAdLibPlayer(RtzMusic.SampleRate, bank);
        player.Play(first);
        RtzMusic.Render(player, 1);
        player.Play(second);
        Assert.True(player.IsPlaying);
        player.Pause();
        Assert.True(player.IsPlaying); // isPlaying ignores pausing, as in ScummVM
        RtzMusic.Render(player, 1);
        Assert.True(RtzMusic.Rms(RtzMusic.Render(player, 0.5)) < 20);
        player.Resume();
        RtzMusic.Render(player, 2);
    }

    /// <summary>Writes listenable WAVs when GUE_WAV_OUT names a folder.</summary>
    [Fact]
    public void WriteWavs()
    {
        var folder = ScratchFolder();
        var bank = RtzMusic.InstrumentBank();
        if (folder is null || bank is null)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        foreach (int music in new[] { 135, 114 })
        {
            var xmidi = RtzMusic.Xmidi(music);
            if (xmidi is null)
            {
                continue;
            }

            var player = new XmidiAdLibPlayer(RtzMusic.SampleRate, bank);
            player.Play(xmidi);
            var audio = RtzMusic.Render(player, 20);
            File.WriteAllBytes(Path.Combine(folder, $"music{music}.wav"), WavWriter.Encode(audio, RtzMusic.SampleRate, 2));
            File.WriteAllText(
                Path.Combine(folder, $"music{music}.rms.txt"),
                string.Join(" ", RtzMusic.RmsPerSecond(audio).Select(r => ((int)r).ToString(System.Globalization.CultureInfo.InvariantCulture))) +
                $"\nplaying after 20 s: {player.IsPlaying}\nclipped: {audio.Count(s => s is short.MaxValue or short.MinValue)}\npeak: {audio.Max(s => Math.Abs((int)s))}\n");
        }
    }
}
