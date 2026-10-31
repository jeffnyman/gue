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
public sealed record ZMachineDetectedGame(
    string GameId,
    string Title,
    string StoryFile,
    string? BlorbFile,
    ZMachineVersion Version,
    int Release,
    string Serial)
    : DetectedGame(ZMachineEngineProvider.EngineId, GameId, Title, $"release {Release} / {Serial}, version {(int)Version}");

/// <summary>
/// Finds the Z-code story files in a container: every file named <c>.z1</c> to <c>.z8</c> whose
/// first bytes are a Z-machine header. A story is named by the IFID its header works out to, from
/// Rezrov's catalog of Infocom's games, and told apart from other releases of the same game by its
/// release number: Zork I's releases 2, 15, 52 and 88 are four games here, as they are four files.
/// </summary>
public sealed class ZMachineDetector(IGameContainer game, ILog log)
{
    /// <summary>
    /// Stories the catalog does not hold, because they are not Infocom's: The Undiscovered
    /// Underground was written in Inform for Activision in 1997.
    /// </summary>
    private static readonly Dictionary<string, (string Id, string Title)> OtherTitles = new(StringComparer.Ordinal)
    {
        ["ZCODE-16-970828-1185"] = ("ztuu", "Zork: The Undiscovered Underground"),
    };

    public IReadOnlyList<DetectedGame> Detect()
    {
        var found = new List<DetectedGame>();
        foreach (var name in game.EnumerateFiles().Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsStoryName(name) || Recognise(name) is not { } detected)
            {
                continue;
            }

            found.Add(detected);
        }

        return found;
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
