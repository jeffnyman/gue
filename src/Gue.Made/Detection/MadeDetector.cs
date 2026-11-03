using Gue.Core.Hosting;
using Gue.Core.Storage;

namespace Gue.Made.Detection;

/// <summary>
/// Matches a folder against <see cref="MadeDetectionTables"/> the way ScummVM's advanced detector
/// does: the MD5 of each file's first 5,000 bytes and, where the table gives one, its size.
/// </summary>
internal sealed class MadeDetector(IGameContainer game, ILog log)
{
    /// <summary>ScummVM's default number of bytes hashed per file.</summary>
    public const int Md5Bytes = 5000;

    public const string RtzTitle = "Return to Zork";

    private readonly Dictionary<string, string?> _hashes = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<DetectedGame> Detect()
    {
        var found = new List<DetectedGame>();
        foreach (var description in MadeDetectionTables.Games)
        {
            if (description.Files.All(Matches) && HasRunnableData(description))
            {
                found.Add(new MadeDetectedGame(description, RtzTitle));
            }
        }

        // a CD folder can hold both rtzcd.dat and the rtzcd.red it was unpacked from; the installed
        // release comes first so a player taking the first result reads the database directly
        return [.. found.OrderByDescending(g => ((MadeDetectedGame)g).Description.Features == MadeFeatures.Cd)];
    }

    /// <summary>
    /// ScummVM detects an installed CD on rtzcd.dat alone, but the engine also opens the resource
    /// file beside it. Requiring it here lets a folder holding only the DOS install (whose
    /// rtzcd.prj stayed on the CD) fall through to a subfolder that has both.
    /// </summary>
    private bool HasRunnableData(MadeGameDescription description) => description.Features switch
    {
        MadeFeatures.Cd or MadeFeatures.CdCompressed => game.Exists("rtzcd.prj"),
        _ => true,
    };

    private bool Matches(MadeFileEntry entry)
    {
        if (!game.Exists(entry.Name))
        {
            return false;
        }

        if (entry.Size >= 0 && game.GetLength(entry.Name) != entry.Size)
        {
            return false;
        }

        return string.Equals(Hash(entry.Name), entry.Md5, StringComparison.OrdinalIgnoreCase);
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
            log.Warning("made.detect", $"{name}: {e.Message}");
            hash = null;
        }

        _hashes[name] = hash;
        return hash;
    }
}
