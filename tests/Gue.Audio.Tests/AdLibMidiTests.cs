using Gue.Audio.Midi;

namespace Gue.Audio.Tests;

/// <summary>General MIDI through ScummVM's generic AdLib driver (MidiDriver_ADLIB), as Zork Nemesis's puzzles play it.</summary>
public class AdLibMidiTests
{
    private const int SampleRate = 44100;

    private static short[] Render(AdLibMidiPlayer player, double seconds, int bufferFrames = 512)
    {
        var audio = new short[(int)(SampleRate * seconds) * 2];
        for (int offset = 0; offset < audio.Length; offset += bufferFrames * 2)
        {
            int n = Math.Min(bufferFrames * 2, audio.Length - offset);
            player.Read(audio.AsSpan(offset, n));
        }

        return audio;
    }

    private static double Rms(short[] audio) => Math.Sqrt(audio.Average(s => (double)s * s));

    /// <summary>The fundamental of the left channel, by autocorrelation with parabolic interpolation.</summary>
    private static double Pitch(short[] audio)
    {
        var x = new double[audio.Length / 2];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = audio[i * 2];
        }

        int minLag = SampleRate / 2000;
        int maxLag = SampleRate / 50;
        int n = x.Length - maxLag - 1;
        var r = new double[maxLag + 2];
        for (int lag = 0; lag <= maxLag + 1; lag++)
        {
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += x[i] * x[i + lag];
            }

            r[lag] = sum;
        }

        // the first peak nearly as high as r(0): the period, not one of its multiples
        for (int lag = minLag; lag <= maxLag; lag++)
        {
            if (r[lag] > 0.8 * r[0] && r[lag] >= r[lag - 1] && r[lag] >= r[lag + 1])
            {
                double shift = 0.5 * (r[lag - 1] - r[lag + 1]) / (r[lag - 1] - 2 * r[lag] + r[lag + 1]);
                return SampleRate / (lag + shift);
            }
        }

        return 0;
    }

    private static AdLibMidiPlayer PlayNote(byte program, byte note, byte volume = 127, byte channel = 0)
    {
        var player = new AdLibMidiPlayer(SampleRate);
        player.Send((byte)(0xC0 | channel), program, 0);
        player.Send((byte)(0xB0 | channel), 7, volume);
        player.Send((byte)(0x90 | channel), note, 127);
        return player;
    }

    [Fact]
    public void ANoteSoundsWithoutClippingAndDiesAwayAfterNoteOff()
    {
        var player = PlayNote(74, 79);

        var audio = Render(player, 0.5);
        Assert.True(Rms(audio) > 500, $"too quiet: {Rms(audio)}");
        int clipped = audio.Count(s => s is short.MaxValue or short.MinValue);
        Assert.Equal(0, clipped);
        Assert.Equal(1, player.Driver.ActiveVoices);

        player.Send(0x80, 79, 0);
        Assert.Equal(0, player.Driver.ActiveVoices);
        Render(player, 1);
        var after = Render(player, 0.25);
        Assert.True(Rms(after) < 5, $"still sounding: {Rms(after)}");
    }

    [Theory]
    [InlineData(0)] // piano
    [InlineData(17)] // the puzzles' flutes
    [InlineData(74)]
    public void A4IsNear440Hz(byte program)
    {
        var player = PlayNote(program, 69);
        Render(player, 0.05);
        double pitch = Pitch(Render(player, 0.2));

        // the F-number table puts A4 at 143 in block 5 with the instruments' frequency multiple
        // of 2: 143 * 49716 / 2^14 = 433.9 Hz
        Assert.InRange(pitch, 425, 445);
    }

    [Fact]
    public void OctavesDoubleThePitch()
    {
        var low = PlayNote(74, 57);
        Render(low, 0.05);
        var high = PlayNote(74, 81);
        Render(high, 0.05);

        double ratio = Pitch(Render(high, 0.2)) / Pitch(Render(low, 0.2));
        Assert.InRange(ratio, 3.9, 4.1);
    }

    [Fact]
    public void PitchBendRaisesTwoSemitonesAtMost()
    {
        var player = PlayNote(74, 69);
        Render(player, 0.05);
        double before = Pitch(Render(player, 0.2));

        player.Send(0xE0, 0x7F, 0x7F);
        Render(player, 0.02);
        double after = Pitch(Render(player, 0.2));

        Assert.InRange(after / before, 1.10, 1.14);
    }

    [Fact]
    public void VolumeZeroIsSilent()
    {
        double loud = Rms(Render(PlayNote(74, 69, volume: 127), 0.3));
        double silent = Rms(Render(PlayNote(74, 69, volume: 0), 0.3));
        Assert.True(silent < loud / 100, $"{silent} against {loud}");

        // and turning it down while the note plays
        var player = PlayNote(74, 69);
        Render(player, 0.1);
        player.Send(0xB0, 7, 0);
        Render(player, 0.05);
        Assert.True(Rms(Render(player, 0.2)) < loud / 100);
    }

    [Fact]
    public void AMelodicChannelStartsAtVolumeZero()
    {
        // AdLibPart's _volEff starts at 0 in ScummVM: no sound until controller 7
        var player = new AdLibMidiPlayer(SampleRate);
        player.Send(0xC0, 74, 0);
        player.Send(0x90, 69, 127);
        double quiet = Rms(Render(player, 0.3));
        double loud = Rms(Render(PlayNote(74, 69), 0.3));
        Assert.True(quiet < loud / 100, $"{quiet} against {loud}");
    }

    [Fact]
    public void ThePianoIsReleasedByItsDuration()
    {
        // g_gmInstruments[0] has a duration of 0x23: 0x23 * 63 / 0x11 envelope steps of the timer
        var player = PlayNote(0, 60);
        Render(player, 2);
        Assert.Equal(1, player.Driver.ActiveVoices);
        Render(player, 1);
        Assert.Equal(0, player.Driver.ActiveVoices);

        // the flute has none
        var flute = PlayNote(74, 60);
        Render(flute, 3);
        Assert.Equal(1, flute.Driver.ActiveVoices);
    }

    [Fact]
    public void PercussionPlaysOnChannel9()
    {
        var player = new AdLibMidiPlayer(SampleRate);
        player.Send(0x99, 38, 127); // acoustic snare
        Assert.True(Rms(Render(player, 0.2)) > 200);
    }

    [Fact]
    public void TenNotesShareNineVoices()
    {
        var player = new AdLibMidiPlayer(SampleRate);
        for (byte channel = 0; channel < 10; channel++)
        {
            byte c = channel == 9 ? (byte)10 : channel;
            player.Send((byte)(0xC0 | c), 74, 0);
            player.Send((byte)(0xB0 | c), 7, 127);
            player.Send((byte)(0x90 | c), (byte)(60 + channel), 127);
        }

        Assert.Equal(9, player.Driver.ActiveVoices);
    }

    [Fact]
    public void RenderingDoesNotDependOnTheBufferSize()
    {
        var a = PlayNote(0, 64);
        var b = PlayNote(0, 64);
        Assert.Equal(Render(a, 3, bufferFrames: 64), Render(b, 3, bufferFrames: 8192));
    }
}
