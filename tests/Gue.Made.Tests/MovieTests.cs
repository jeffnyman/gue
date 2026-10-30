using Gue.Made.Video;

namespace Gue.Made.Tests;

public class MovieTests
{
    [Fact]
    public void PaletteRunsReplaceTheirEntriesUpToTheEndMarker()
    {
        var palette = new byte[768];

        // two colours from entry 1, then the end marker, then a run that must be ignored
        PmvDecoder.DecompressPalette([1, 1, 10, 11, 12, 20, 21, 22, 255, 255, 0, 0, 99, 99, 99], palette);

        Assert.Equal([0, 0, 0, 10, 11, 12, 20, 21, 22, 0, 0, 0], palette[..12]);
    }

    /// <summary>Every frame of every movie on the CD decodes. Skipped without the game data.</summary>
    [Fact]
    public void EveryMovieDecodesToItsLastFrame()
    {
        var folder = GameLibrary.Folder(Path.Combine("return-to-zork", "scummvm"));
        if (folder is null)
        {
            return;
        }

        var movies = Directory.GetFiles(folder, "*.PMV").Order().ToArray();
        Assert.Equal(84, movies.Length);

        foreach (var path in movies)
        {
            using var decoder = PmvDecoder.Open(File.OpenRead(path), out var error);
            Assert.True(decoder is not null, $"{Path.GetFileName(path)}: {error}");

            long soundBytes = 0;
            while (decoder.FrameNumber < decoder.FrameCount && decoder.DecodeFrame(out _, out _) is { } sound)
            {
                soundBytes += sound.Length;
                decoder.FrameNumber++;
            }

            Assert.True(decoder.FrameNumber == decoder.FrameCount, $"{Path.GetFileName(path)}: {decoder.FrameNumber} of {decoder.FrameCount} frames.");
            Assert.NotNull(decoder.Surface);
            Assert.True(decoder.FrameDelay > 0);
        }
    }
}

/// <summary>The intro movie in the running game. Skipped without the game data.</summary>
public class GameMovieTests
{
    [Fact]
    public void EscapeCutsTheIntroShort()
    {
        var root = GameLibrary.Folder("return-to-zork");
        if (root is null || new Core.Hosting.EngineRegistry().Add(new MadeEngineProvider()).DetectInDirectory(root) is not var (container, games))
        {
            return;
        }

        // the time of the first kernel call after the movie
        int movieAt = -1, nextCallAt = -1;
        MadeEngine? engine = null;
        var host = new Core.Hosting.HeadlessHost();
        engine = new MadeEngine(host, container, (Detection.MadeDetectedGame)games[0])
        {
            KernelTrace = (name, _) =>
            {
                if (name == "sfPlayMovie")
                {
                    movieAt = engine!.Millis;
                }
                else if (movieAt >= 0 && nextCallAt < 0)
                {
                    nextCallAt = engine!.Millis;
                }
            },
        };

        using (engine)
        {
            host.Run(engine, 1300); // the movie starts about 19 s in
            Assert.True(movieAt > 0);
            Assert.Equal(-1, nextCallAt);

            host.Input.PushKey(Core.Input.Key.Escape);
            host.Continue(engine, 30);

            Assert.True(nextCallAt > 0, "The script should carry on once the movie is cut short.");
            Assert.True(nextCallAt - movieAt < 5000, $"The movie ran {nextCallAt - movieAt} ms; its full length is 104.7 s.");
        }
    }
}
