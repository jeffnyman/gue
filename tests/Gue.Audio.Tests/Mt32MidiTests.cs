using System.Buffers.Binary;
using Gue.Audio.Midi;
using Gue.Audio.Mt32;

namespace Gue.Audio.Tests;

/// <summary>Records what the Miles MT-32 driver sends, as a MIDI device, with the frame it was sent at.</summary>
internal sealed class RecordingMidiDevice : IMidiDevice
{
    public List<(long Frame, uint Message)> Messages { get; } = [];

    public List<(long Frame, byte[] Data)> SysExes { get; } = [];

    public long Frames { get; private set; }

    public void Send(uint message) => Messages.Add((Frames, message));

    public void SysEx(ReadOnlySpan<byte> message) => SysExes.Add((Frames, message.ToArray()));

    public void Render(Span<short> interleavedStereo)
    {
        interleavedStereo.Clear();
        Frames += interleavedStereo.Length / 2;
    }

    /// <summary>A Roland DT1 message to the MT-32, with its checksum.</summary>
    public static byte[] Dt1(params byte[] addressAndData)
    {
        int sum = 0;
        foreach (byte b in addressAndData)
        {
            sum += b;
        }

        return [0x41, 0x10, 0x16, 0x12, .. addressAndData, (byte)((128 - (sum % 128)) & 0x7F)];
    }
}

/// <summary>The Miles MT-32 driver and its player on a recording device: no ROMs needed.</summary>
public class MilesMidiDriverTests
{
    private const int SampleRate = RtzMusic.SampleRate;

    private static (XmidiMt32Player Player, RecordingMidiDevice Device) Open()
    {
        var device = new RecordingMidiDevice();
        return (new XmidiMt32Player(SampleRate, device), device);
    }

    private static void Render(XmidiMt32Player player, double seconds, int bufferFrames = 777)
    {
        var buffer = new short[bufferFrames * 2];
        int frames = (int)(seconds * SampleRate);
        while (frames > 0)
        {
            int n = Math.Min(bufferFrames, frames);
            player.Read(buffer.AsSpan(0, n * 2));
            frames -= n;
        }
    }

    [Fact]
    public void OpeningResetsAndSetsUpTheMt32LikeAil()
    {
        var (_, device) = Open();

        // sendMT32Reset, then the AIL part assignment, partial reserve and reverb
        Assert.Equal(4, device.SysExes.Count);
        Assert.Equal([0x41, 0x10, 0x16, 0x12, 0x7F, 0x00, 0x00, 0x01, 0x00], device.SysExes[0].Data);
        Assert.Equal(RecordingMidiDevice.Dt1(0x10, 0x00, 0x0D, 1, 2, 3, 4, 5, 6, 7, 8, 9), device.SysExes[1].Data);
        Assert.Equal(RecordingMidiDevice.Dt1(0x10, 0x00, 0x04, 3, 4, 3, 4, 3, 4, 3, 4, 4), device.SysExes[2].Data);
        Assert.Equal(RecordingMidiDevice.Dt1(0x10, 0x00, 0x01, 0, 3, 2), device.SysExes[3].Data);

        // volume and center panning on channels 2-10 only; the last volume is the user volume's (256: 127)
        Assert.All(device.Messages, m => Assert.InRange((int)(m.Message & 0x0F), 1, 9));
        for (int channel = 1; channel <= 9; channel++)
        {
            var controllers = device.Messages.Where(m => (m.Message & 0xFF) == (uint)(0xB0 | channel)).ToList();
            Assert.Equal(0x7Fu, controllers.Last(m => ((m.Message >> 8) & 0xFF) == 0x07).Message >> 16);
            Assert.Contains(controllers, m => m.Message == (uint)(0xB0 | channel | 0x0A << 8 | 0x40 << 16));
        }
    }

    [Fact]
    public void MusicVolumeScalesTheChannelVolume()
    {
        var (player, device) = Open();
        device.Messages.Clear();

        player.MusicVolume = 128;

        for (int channel = 1; channel <= 9; channel++)
        {
            Assert.Contains(device.Messages, m => m.Message == (uint)(0xB0 | channel | 0x07 << 8 | 63 << 16)); // 127 * 128 >> 8
        }

        // a volume in the music is scaled too
        player.Play(XmidiDecodingTests.BuildXmidi(0xB3, 0x07, 0x64, 0xFF, 0x2F, 0x00));
        Render(player, 0.1);
        Assert.Contains(device.Messages, m => m.Message == (uint)(0xB3 | 0x07 << 8 | 50 << 16));
        Assert.Equal(128, player.MusicVolume);
    }

    [Fact]
    public void NotesAreTimedByTheSamplesRendered()
    {
        var (player, device) = Open();
        device.Messages.Clear();

        // program 0x10 and C4 for 60 ticks (half a second) on channel 2, then the end a second later
        player.Play(XmidiDecodingTests.BuildXmidi(0xC1, 0x10, 0x90 | 1, 0x3C, 0x64, 0x3C, 0x78, 0xFF, 0x2F, 0x00));
        Render(player, 0.25);
        Assert.Equal(1, player.Driver.ActiveNotes(1));
        Render(player, 1.25);

        var programChange = device.Messages.Single(m => m.Message == 0x10C1);
        var noteOn = device.Messages.Single(m => m.Message == 0x643C91);
        var noteOff = device.Messages.First(m => (m.Message & 0xFFFF) == 0x3C81);

        // the first timer tick is at sample 0; 60 ticks are 125 periods of 4 ms (176.4 frames at 44.1 kHz)
        Assert.Equal(0, programChange.Frame);
        Assert.Equal(0, noteOn.Frame);
        Assert.InRange(noteOff.Frame, 124 * 176, 126 * 177);
        Assert.Equal(0, player.Driver.ActiveNotes(1));
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public void ChannelLockingMovesADataChannelToAFreeChannel()
    {
        var (player, device) = Open();
        device.Messages.Clear();

        // lock data channel 3, play a note, unlock, play another
        player.Play(XmidiDecodingTests.BuildXmidi(
            0xB2, 0x6E, 0x7F,
            0x92, 0x40, 0x64, 0x0A,
            0x14, 0xB2, 0x6E, 0x00,
            0x92, 0x41, 0x64, 0x0A,
            0x14, 0xFF, 0x2F, 0x00));
        Render(player, 0.05);

        // the highest channel the MT-32 uses that is not the rhythm channel: 9 (MIDI channel 9, index 8)
        Assert.True(player.Driver.IsLocked(8));
        Render(player, 1);

        Assert.False(player.Driver.IsLocked(8));
        Assert.Contains(device.Messages, m => m.Message == 0x644098); // on the locked channel
        Assert.Contains(device.Messages, m => (m.Message & 0xFFFF) == 0x4088); // its Note Off too
        Assert.Contains(device.Messages, m => m.Message == 0x644192); // after unlocking, back on channel 3
        Assert.DoesNotContain(device.Messages, m => m.Message == 0x644092);
    }

    [Fact]
    public void SysExControllersWriteMt32Memory()
    {
        var (player, device) = Open();

        // queue 1: address 10 00 02 (reverb time), final data 5
        player.Play(XmidiDecodingTests.BuildXmidi(0xB1, 0x20, 0x10, 0xB1, 0x21, 0x00, 0xB1, 0x22, 0x02, 0xB1, 0x24, 0x05, 0xFF, 0x2F, 0x00));
        Render(player, 0.05);

        Assert.Equal(RecordingMidiDevice.Dt1(0x10, 0x00, 0x02, 0x05), device.SysExes[^1].Data);
        Assert.DoesNotContain(device.Messages, m => (m.Message & 0xF0) == 0xB0 && ((m.Message >> 8) & 0xFF) is >= 0x20 and <= 0x2E);
    }

    [Fact]
    public void PatchBankChangesAssignTheBuiltInTimbre()
    {
        var (player, device) = Open();

        // bank 1 on channel 2, then program 0x45: patch 0x45 (at 05 04 28) gets timbre group B, number 5
        player.Play(XmidiDecodingTests.BuildXmidi(0xB1, 0x72, 0x01, 0xC1, 0x45, 0xFF, 0x2F, 0x00));
        Render(player, 0.05);

        Assert.Equal(RecordingMidiDevice.Dt1(0x05, 0x04, 0x28, 0x01, 0x05), device.SysExes[^1].Data);
        Assert.Contains(device.Messages, m => m.Message == 0x45C1);
    }

    [Fact]
    public void TimbreChunksInstallNothingWithoutAnInstrumentFile()
    {
        var (player, device) = Open();
        int sysExes = device.SysExes.Count;

        // a TIMB chunk listing patch 5 of bank 3, as Return to Zork's music has them
        player.Play(BuildXmidiWithTimbres([0x01, 0x00, 0x05, 0x03], 0xC1, 0x05, 0xFF, 0x2F, 0x00));
        Render(player, 0.05);

        Assert.Equal(sysExes, device.SysExes.Count);
        Assert.Contains(device.Messages, m => m.Message == 0x05C1);
    }

    [Fact]
    public void TheTimerRunsAt250HzOfRenderedAudio()
    {
        var device = new RecordingMidiDevice();
        var output = new MidiDriverEmulated(device, SampleRate);
        var ticks = new List<long>();
        output.TimerCallback = () => ticks.Add(device.Frames);

        var buffer = new short[1013 * 2];
        for (int frames = 0; frames < SampleRate; frames += 1013)
        {
            output.Read(buffer.AsSpan(0, Math.Min(1013, SampleRate - frames) * 2));
        }

        // the first tick at sample 0, then every 176.4 frames
        Assert.InRange(ticks.Count, 250, 251);
        Assert.Equal([0L, 176L, 352L, 529L], ticks[..4]);
        Assert.All(ticks.Zip(ticks.Skip(1), (a, b) => b - a), d => Assert.InRange(d, 176, 177));
        Assert.Equal(4000u, MidiDriverEmulated.BaseTempo);
    }

    /// <summary>FORM XMID with a TIMB chunk before the EVNT chunk.</summary>
    private static byte[] BuildXmidiWithTimbres(byte[] timbres, params byte[] events)
    {
        var chunks = new List<byte>();
        AddChunk(chunks, "TIMB", timbres);
        AddChunk(chunks, "EVNT", events);

        var form = new List<byte>("FORM"u8.ToArray());
        form.AddRange(BigEndian(4 + chunks.Count));
        form.AddRange("XMID"u8.ToArray());
        form.AddRange(chunks);
        return [.. form];
    }

    private static void AddChunk(List<byte> data, string tag, byte[] contents)
    {
        data.AddRange(System.Text.Encoding.ASCII.GetBytes(tag));
        data.AddRange(BigEndian(contents.Length));
        data.AddRange(contents);
        if ((contents.Length & 1) != 0)
        {
            data.Add(0);
        }
    }

    private static byte[] BigEndian(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }
}

/// <summary>The Miles MT-32 driver on the MT-32 emulator. Skipped without the ROMs (and the game data, for its music).</summary>
public class XmidiMt32PlayerTests
{
    private static Mt32Emulator Emulator(XmidiMt32Player player) => (Mt32Emulator)player.Device;

    [Fact]
    public void TheAilSetUpLandsInTheSystemArea()
    {
        var roms = Mt32Roms.Set;
        if (roms is null)
        {
            return;
        }

        var player = new XmidiMt32Player(RtzMusic.SampleRate, roms);

        // system area: master tune, reverb mode, time, level, partial reserve (9), part MIDI channels (9), master volume
        var system = new byte[23];
        Emulator(player).ReadMemory(0x100000, system);

        Assert.Equal([0, 3, 2], system[1..4]);
        Assert.Equal([3, 4, 3, 4, 3, 4, 3, 4, 4], system[4..13]);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9], system[13..22]);
    }

    [Fact]
    public void TheGoodbyeMessageShowsOnTheLcd()
    {
        var roms = Mt32Roms.Set;
        if (roms is null)
        {
            return;
        }

        var player = new XmidiMt32Player(RtzMusic.SampleRate, roms);
        var banner = player.DisplayText; // the startup banner, e.g. " ****  Roland  **** " on a CM-32L
        Assert.Equal(20, banner.Length);
        Assert.NotEqual(XmidiMt32Player.ReturnToZorkGoodbyeMessage, banner);

        player.ShowLcdMessage(XmidiMt32Player.ReturnToZorkGoodbyeMessage);
        RtzMusic.Render(player, 0.05); // the LCD is updated as the synth renders

        Assert.Equal(XmidiMt32Player.ReturnToZorkGoodbyeMessage, player.DisplayText);
    }

    [Fact]
    public void AHandBuiltXmidiPlays()
    {
        var roms = Mt32Roms.Set;
        if (roms is null)
        {
            return;
        }

        var player = new XmidiMt32Player(RtzMusic.SampleRate, roms);
        Assert.True(RtzMusic.Rms(RtzMusic.Render(player, 0.2)) < 1);

        // piano chord C4 E4 G4 on channel 2 for half a second, then the end a second later
        player.Play(XmidiDecodingTests.BuildXmidi(
            0xC1, 0x00,
            0x91, 0x3C, 0x64, 0x3C,
            0x91, 0x40, 0x64, 0x3C,
            0x91, 0x43, 0x64, 0x3C,
            0x78, 0xFF, 0x2F, 0x00));
        var audio = RtzMusic.Render(player, 0.5);

        Assert.True(RtzMusic.Rms(audio) > 300, $"too quiet: {RtzMusic.Rms(audio)}");
        Assert.True(audio.Count(s => s is short.MaxValue or short.MinValue) < audio.Length / 1000);

        RtzMusic.Render(player, 3);
        Assert.False(player.IsPlaying);
        Assert.True(RtzMusic.Rms(RtzMusic.Render(player, 0.5)) < 20);
    }

    [Fact]
    public void Music135PlaysAndStops()
    {
        var roms = Mt32Roms.Set;
        var xmidi = RtzMusic.Xmidi(135);
        if (roms is null || xmidi is null)
        {
            return;
        }

        var player = new XmidiMt32Player(RtzMusic.SampleRate, roms);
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

        // the notes and the reverb die away after stopping
        RtzMusic.Render(player, 3);
        var after = RtzMusic.Render(player, 0.5);
        Assert.True(RtzMusic.Rms(after) < 20, $"still sounding: {RtzMusic.Rms(after)}");
    }

    [Fact]
    public void TempoDoesNotDependOnTheBufferSize()
    {
        var roms = Mt32Roms.Set;
        var xmidi = RtzMusic.Xmidi(114);
        if (roms is null || xmidi is null)
        {
            return;
        }

        var small = new XmidiMt32Player(RtzMusic.SampleRate, roms);
        small.Play(xmidi);
        var large = new XmidiMt32Player(RtzMusic.SampleRate, roms);
        large.Play(xmidi);

        var a = RtzMusic.Render(small, 3, bufferFrames: 64);
        var b = RtzMusic.Render(large, 3, bufferFrames: 8192);

        Assert.Equal(a, b);
    }

    /// <summary>Writes listenable WAVs when GUE_WAV_OUT names a folder.</summary>
    [Fact]
    public void WriteWavs()
    {
        var folder = Environment.GetEnvironmentVariable("GUE_WAV_OUT");
        var roms = Mt32Roms.Set;
        if (string.IsNullOrEmpty(folder) || roms is null)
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

            var player = new XmidiMt32Player(RtzMusic.SampleRate, roms);
            player.Play(xmidi);
            var audio = RtzMusic.Render(player, 20);
            File.WriteAllBytes(Path.Combine(folder, $"music{music}-mt32.wav"), WavWriter.Encode(audio, RtzMusic.SampleRate, 2));
        }
    }
}
