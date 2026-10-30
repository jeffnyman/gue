using System.Security.Cryptography;

namespace Gue.Audio.Tests;

public class AudioChannelTests
{
    [Fact]
    public void SameRatePlaysTheSamplesAndEnds()
    {
        var channel = new AudioChannel(8000);
        channel.Play(new PcmStream([100, 200, 300, 400], 8000));

        var output = new short[16];
        channel.Read(output);

        // mono doubled into stereo; the last frame is consumed without being played, as the stream ends
        Assert.Equal([100, 100, 200, 200, 300, 300, 0, 0], output[..8]);
        Assert.False(channel.IsPlaying);
    }

    [Fact]
    public void HalfRateInterpolatesBetweenSamples()
    {
        var channel = new AudioChannel(8000);
        channel.Play(new PcmStream([0, 1000, 2000], 4000));

        var output = new short[8];
        channel.Read(output);

        Assert.Equal([0, 0, 500, 500, 1000, 1000, 1500, 1500], output);
    }

    [Fact]
    public void ElapsedCountsTheStreamsFrames()
    {
        var channel = new AudioChannel(22050);
        channel.Play(new PcmStream(new short[11025], 11025));

        channel.Read(new short[22050 / 4 * 2]); // a quarter of a second of stereo output

        Assert.Equal(250, channel.Elapsed.TotalMilliseconds, 1.0);
        Assert.True(channel.IsPlaying);
    }

    [Fact]
    public void VolumeScalesTheOutput()
    {
        var channel = new AudioChannel(8000);
        channel.Play(new PcmStream([1000, 1000, 1000], 8000), volume: 51);

        var output = new short[2];
        channel.Read(output);

        Assert.Equal(200, output[0]);
    }

    [Fact]
    public void BalanceTakesFromTheOtherSide()
    {
        var channel = new AudioChannel(8000);
        channel.Play(new PcmStream([1000, 1000, 1000, 1000], 8000));
        var output = new short[2];

        // ScummVM's updateChannelVolumes: to the right, the left side drops; to the left, the right
        channel.Balance = 127;
        channel.Read(output);
        Assert.Equal((0, 1000), (output[0], output[1]));
        channel.Balance = -64;
        channel.Read(output);
        Assert.Equal((1000, 1000 * (63 * 255 / 127) / 255), (output[0], output[1]));

        // a new sound starts in the middle
        channel.Play(new PcmStream([1000, 1000], 8000));
        Assert.Equal(0, channel.Balance);
    }

    [Fact]
    public void APausedChannelIsSilentAndKeepsItsPlace()
    {
        var mixer = new Mixer(8000);
        var channel = new AudioChannel(8000);
        mixer.Add(channel);
        channel.Play(new PcmStream([100, 200, 300, 400], 8000));
        var output = new short[2];

        mixer.PauseAll(true);
        mixer.Read(output);
        Assert.Equal((0, 0L), (output[0], channel.FramesPlayed));
        mixer.PauseAll(false);
        mixer.Read(output);
        Assert.Equal(100, output[0]);
    }

    [Fact]
    public void Unsigned8BitSamplesAreCentredOnZero()
    {
        var stream = PcmStream.FromUnsigned8([0x80, 0xFF, 0x00], 11127);
        var buffer = new short[3];
        stream.Read(buffer);

        Assert.Equal([0, 127 << 8, -128 << 8], buffer);
    }
}

/// <summary>Decodes Return to Zork's CD audio tracks. Skipped without the game data.</summary>
public class FlacTests
{
    /// <summary>
    /// Every track decodes to exactly the audio the encoder hashed into STREAMINFO: a bit-exact
    /// check of the decoder against all the subframe and channel modes the tracks use.
    /// </summary>
    [Fact]
    public void EveryTrackMatchesItsEncodersMd5()
    {
        var folder = GameLibrary.Folder(Path.Combine("return-to-zork", "scummvm"));
        if (folder is null)
        {
            return;
        }

        var tracks = Directory.GetFiles(folder, "Track*.flac").Order().ToArray();
        Assert.NotEmpty(tracks);

        foreach (var path in tracks)
        {
            using var flac = new FlacStream(File.OpenRead(path));
            Assert.Equal(16, flac.BitsPerSample);

            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            var buffer = new short[8192];
            var bytes = new byte[buffer.Length * 2];
            long samples = 0;
            int read;
            while ((read = flac.Read(buffer)) > 0)
            {
                Buffer.BlockCopy(buffer, 0, bytes, 0, read * 2);
                md5.AppendData(bytes, 0, read * 2);
                samples += read;
            }

            Assert.Equal(flac.TotalSamples * flac.Channels, samples);
            Assert.True(flac.AudioMd5.SequenceEqual(md5.GetHashAndReset()), $"{Path.GetFileName(path)}: decoded audio differs from the encoder's MD5.");
        }
    }
}
