using Gue.Audio;
using Gue.Core.Hosting;

namespace Gue.Made.Video;

/// <summary>
/// Plays a PMV movie on the display, the playing half of ScummVM's <c>PmvPlayer</c>. Frames go
/// to the middle of the screen at the movie's rate; the sound of each frame is queued as it is
/// decoded. Escape ends the movie early.
/// </summary>
internal sealed class PmvPlayer(MadeEngine vm)
{
    /// <summary>Returns true when the movie played to the end (or could not be opened), false when the player cut it short.</summary>
    public async ValueTask<bool> PlayAsync(string fileName)
    {
        // scripts sometimes name a subfolder with a backslash
        string path = fileName.Replace('\\', '/');
        if (!vm.Game.Exists(path))
        {
            vm.Host.Log.Warning("made.movie", $"Failed to open movie file '{fileName}'.");
            return true;
        }

        using var decoder = PmvDecoder.Open(vm.Game.Open(path), out var error);
        if (decoder is null)
        {
            vm.Host.Log.Warning("made.movie", $"{fileName}: {error}.");
            return true;
        }

        vm.Screen.SetRGBPalette(decoder.Palette);

        // a movie silences everything else, as ScummVM's stopAll
        vm.Mixer.StopAll();
        var audioStream = new QueuingStream(decoder.SoundFreq);
        var channel = new AudioChannel(vm.Mixer.SampleRate);
        channel.Play(audioStream);
        vm.Mixer.Add(channel);

        bool aborted = false;
        try
        {
            int pmvStartTime = vm.Millis;
            while (!vm.ShouldQuit && !aborted && !decoder.EndOfStream && decoder.FrameNumber < decoder.FrameCount)
            {
                var sound = decoder.DecodeFrame(out bool paletteChanged, out bool imageChanged);
                if (sound is null)
                {
                    break;
                }

                if (sound.Length > 0)
                {
                    audioStream.Queue(Widen(sound));
                }

                if (paletteChanged)
                {
                    vm.Screen.SetRGBPalette(decoder.Palette);
                }

                if (imageChanged && decoder.Surface is { } surface)
                {
                    vm.Screen.CopyRectToScreen(surface, 0, 0, (320 - surface.Width) / 2, (200 - surface.Height) / 2, surface.Width, surface.Height);
                }

                // wait until the frame is due, then show it
                if (decoder.FrameNumber > 0)
                {
                    int delayTime = (int)decoder.FrameNumber * decoder.FrameDelay - (vm.Millis - pmvStartTime);
                    if (delayTime > 0)
                    {
                        await vm.Scheduler.Delay(delayTime);
                    }
                }

                vm.Screen.UpdateScreen();
                decoder.FrameNumber++;
                aborted = vm.TakeEscape();
            }
        }
        finally
        {
            audioStream.Finish();
            channel.Stop();
            vm.Mixer.Remove(channel);
        }

        return !aborted;
    }

    private static short[] Widen(byte[] samples)
    {
        var wide = new short[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            wide[i] = (short)((samples[i] - 128) << 8);
        }

        return wide;
    }
}
