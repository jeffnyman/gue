using System.Text.RegularExpressions;
using Gue.Core.Hosting;
using Gue.Core.Storage;

namespace Gue.ZMachine.Detection;

/// <summary>A story file the detector recognised, with the resource file beside it if there is one.</summary>
/// <param name="GameId">The game's ID and release, such as zork1-r88.</param>
/// <param name="Title">The title from the catalog of Infocom's games.</param>
/// <param name="StoryFile">The story's file name in the container.</param>
/// <param name="BlorbFile">A Blorb of the same name beside it (Beyond Zork's and Zork Zero's pictures), or null.</param>
/// <param name="Version">The Z-machine version the header names.</param>
/// <param name="Release">The release number in the header.</param>
/// <param name="Serial">The serial code in the header, the date it was compiled for Infocom's games.</param>
internal sealed record ZMachineDetectedGame(
    string GameId,
    string Title,
    string StoryFile,
    string? BlorbFile,
    ZMachineVersion Version,
    int Release,
    string Serial)
    : DetectedGame(ZMachineEngineProvider.EngineId, GameId, Title, $"release {Release} / {Serial}, version {(int)Version}")
{
    /// <inheritdoc/>
    public override string? GameFile => StoryFile;
}

/// <summary>
/// Finds the Z-code story files in a container: every file named <c>.z1</c> to <c>.z8</c> whose
/// first bytes are a Z-machine header. A story is named by the IFID its header works out to, from
/// Rezrov's catalog of Infocom's games, and told apart from other releases of the same game by its
/// release number: Zork I's releases 2, 15, 52 and 88 are four games here, as they are four files.
/// </summary>
/// <remarks>
/// Two files of the same release, an original and a patched copy beside it, are told apart by
/// the words in their file names that the ID does not already say: Sorcerer's release 18 as
/// <c>sorcerer-r18-original</c> and <c>sorcerer-r18-patched</c>. The header cannot tell them
/// apart, since the patches were made to keep the checksum.
/// </remarks>
internal sealed class ZMachineDetector(IGameContainer game, ILog log)
{
    /// <summary>
    /// Stories the catalog does not hold, because they are not Infocom's: The Undiscovered
    /// Underground was written in Inform for Activision in 1997, and the InvisiClues booklets
    /// were made into menus of hints in Inform in 1999, each its own story.
    /// </summary>
    private static readonly Dictionary<string, (string Id, string Title)> OtherTitles = new(StringComparer.Ordinal)
    {
        ["ZCODE-16-970828-1185"] = ("ztuu", "Zork: The Undiscovered Underground"),
        ["ZCODE-1-990304-0F13"] = ("beyondzork-invisiclues", "Beyond Zork InvisiClues"),
        ["ZCODE-1-990304-D252"] = ("enchanter-invisiclues", "Enchanter InvisiClues"),
        ["ZCODE-1-990304-B234"] = ("sorcerer-invisiclues", "Sorcerer InvisiClues"),
        ["ZCODE-1-990304-F710"] = ("spellbreaker-invisiclues", "Spellbreaker InvisiClues"),
        ["ZCODE-1-990304-2149"] = ("wishbringer-invisiclues", "Wishbringer InvisiClues"),
        ["ZCODE-1-990304-1EEF"] = ("zorkzero-invisiclues", "Zork Zero InvisiClues"),
        ["ZCODE-1-990304-DEDE"] = ("zork1-invisiclues", "Zork I InvisiClues"),
        ["ZCODE-1-990304-B9A5"] = ("zork2-invisiclues", "Zork II InvisiClues"),
        ["ZCODE-1-990304-ACC2"] = ("zork3-invisiclues", "Zork III InvisiClues"),
        ["ZCODE-1-990304-B8AA"] = ("ztuu-invisiclues", "Zork: The Undiscovered Underground InvisiClues"),
    };

    public IReadOnlyList<DetectedGame> Detect()
    {
        var found = new List<ZMachineDetectedGame>();
        foreach (var name in game.EnumerateFiles().Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsStoryName(name) || Recognise(name) is not { } detected)
            {
                continue;
            }

            found.Add(detected);
        }

        // files that came to the same ID say how they differ by their names
        foreach (var same in found.GroupBy(g => g.GameId).Where(g => g.Count() > 1).ToList())
        {
            foreach (var story in same)
            {
                if (Difference(story) is { Length: > 0 } words)
                {
                    found[found.IndexOf(story)] = story with { GameId = $"{story.GameId}-{string.Join('-', words)}", Title = $"{story.Title} ({string.Join(' ', words)})" };
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The words of a story's file name its ID and serial do not say: "patched" from
    /// <c>sorcerer-r18-860904-patched.z3</c>.
    /// </summary>
    private static string[] Difference(ZMachineDetectedGame story)
    {
        var said = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { $"r{story.Release}", story.Serial, $"s{story.Serial}" };
        said.UnionWith(story.GameId.Split('-'));
        return [.. Regex.Split(Path.GetFileNameWithoutExtension(story.StoryFile), "[^A-Za-z0-9]+")
            .Where(w => w.Length > 0 && !said.Contains(w))
            .Select(w => w.ToLowerInvariant())];
    }

    private ZMachineDetectedGame? Recognise(string name)
    {
        byte[] story;
        try
        {
            story = game.ReadAllBytes(name);
        }
        catch (IOException e)
        {
            log.Warning("zmachine", $"Cannot read {name}: {e.Message}");
            return null;
        }

        // [zm 11] at least a header, naming a version this interpreter runs
        if (story.Length < 64 || StoryFormatDetector.Detect(story) != StoryFormat.ZMachine)
        {
            return null;
        }

        var header = new StoryHeader(new ZMemory(story));
        var ifid = Ifid.Of(story);
        var stem = Path.GetFileNameWithoutExtension(name);
        var (id, title) = InfocomCatalog.Title(ifid) is { } known
            ? (Slug(known), known)
            : ifid is not null && OtherTitles.TryGetValue(ifid, out var other) ? other : (Slug(stem), stem);
        var blorb = game.FirstExisting(stem + ".blb", stem + ".blorb");
        return new ZMachineDetectedGame($"{id}-r{header.Release}", title, name, blorb, header.Version, header.Release, header.SerialCode);
    }

    private static bool IsStoryName(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ['.', 'z', >= '1' and <= '8'];

    /// <summary>A title as an ID: "Zork 1" is zork1, "Beyond Zork" beyondzork.</summary>
    private static string Slug(string title) =>
        string.Concat(title.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
}
