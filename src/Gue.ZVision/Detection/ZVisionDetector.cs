using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Files;

namespace Gue.ZVision.Detection;

/// <summary>
/// Matches a folder against <see cref="ZVisionDetectionTables"/> the way ScummVM's advanced
/// detector does: the MD5 of each file's first 5,000 bytes and its size, looking in the folder and
/// in its "znemscr" and "taunts" subfolders (the engine's directory globs). Of the rows that match,
/// those checking the most files win, so a localised release is not also reported as English.
/// </summary>
internal sealed class ZVisionDetector(IGameContainer game, ILog log)
{
    /// <summary>ScummVM's default number of bytes hashed per file.</summary>
    public const int Md5Bytes = 5000;

    // ZVision's directoryGlobs
    private static readonly string[] DirectoryGlobs = ["znemscr", "taunts"];

    private readonly Dictionary<string, string?> _hashes = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<DetectedGame> Detect()
    {
        var matches = ZVisionDetectionTables.Games.Where(d => d.Files.All(Matches)).ToList();
        if (matches.Count == 0)
        {
            return [];
        }

        int most = matches.Max(d => d.Files.Count);
        return matches
            .Where(d => d.Files.Count == most && IsRunnable(d))
            .Select(d => (DetectedGame)new ZVisionDetectedGame(d, d.Game == ZVisionGameId.Nemesis ? ZVisionDetectionTables.NemesisTitle : ZVisionDetectionTables.GrandInquisitorTitle))
            .ToList();
    }

    /// <summary>
    /// ScummVM detects Nemesis on its script archives alone, which an install leaves on disk while
    /// the art stays on the CDs. Requiring every folder the game's index lists lets a folder holding
    /// only the install fall through to one that has the data.
    /// </summary>
    private bool IsRunnable(ZVisionGameDescription description)
    {
        try
        {
            var files = GameFiles.Open(game, description.Game, log);
            if (files.MissingDirectories.Count > 0)
            {
                log.Debug("zvision.detect", $"{game.Name}: {description.GameId} is missing {files.MissingDirectories.Count} folders, first {files.MissingDirectories[0]}");
                return false;
            }

            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            log.Debug("zvision.detect", $"{game.Name}: {e.Message}");
            return false;
        }
    }

    private bool Matches(ZVisionFileEntry entry)
    {
        if (Locate(entry.Name) is not { } path || game.GetLength(path) != entry.Size)
        {
            return false;
        }

        return string.Equals(Hash(path), entry.Md5, StringComparison.OrdinalIgnoreCase);
    }

    private string? Locate(string name)
    {
        if (game.Exists(name))
        {
            return name;
        }

        return game.EnumerateFiles().FirstOrDefault(f =>
        {
            var path = f.Replace('\\', '/');
            int slash = path.IndexOf('/');
            return slash > 0 && path.IndexOf('/', slash + 1) < 0
                && DirectoryGlobs.Any(glob => path[..slash].Equals(glob, StringComparison.OrdinalIgnoreCase))
                && path[(slash + 1)..].Equals(name, StringComparison.OrdinalIgnoreCase);
        });
    }

    private string? Hash(string name)
    {
        if (_hashes.TryGetValue(name, out var cached))
        {
            return cached;
        }

        string? hash;
        try
        {
            using var stream = game.Open(name);
            var buffer = new byte[Md5Bytes];
            int read = stream.ReadAtLeast(buffer, Md5Bytes, throwOnEndOfStream: false);
            hash = Md5.ComputeHex(buffer.AsSpan(0, read));
        }
        catch (IOException e)
        {
            log.Warning("zvision.detect", $"{name}: {e.Message}");
            hash = null;
        }

        _hashes[name] = hash;
        return hash;
    }
}
