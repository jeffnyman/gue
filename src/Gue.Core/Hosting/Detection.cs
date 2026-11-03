using Gue.Core.Storage;

namespace Gue.Core.Hosting;

/// <summary>A game an engine provider recognised inside a container.</summary>
/// <param name="EngineId">Which engine runs it, for example "made" or "zvision".</param>
/// <param name="GameId">Stable short identifier, for example "rtz".</param>
/// <param name="Title">Display title.</param>
/// <param name="Extra">Version or release notes, such as "2.0F 1987-05-05".</param>
/// <param name="Language">ISO language code if known.</param>
/// <param name="PlatformName">Original platform if known, such as "dos" or "amiga".</param>
public record DetectedGame(
    string EngineId,
    string GameId,
    string Title,
    string? Extra = null,
    string? Language = null,
    string? PlatformName = null)
{
    /// <summary>The version notes and, for anything but DOS, the platform: what tells two detections of one folder apart.</summary>
    public string Variant
    {
        get
        {
            bool otherPlatform = !string.IsNullOrEmpty(PlatformName) && !PlatformName.Equals("dos", StringComparison.OrdinalIgnoreCase);
            return (Extra, otherPlatform) switch
            {
                (null or "", false) => string.Empty,
                (null or "", true) => PlatformName!,
                (_, false) => Extra,
                (_, true) => $"{Extra}, {PlatformName}",
            };
        }
    }

    /// <summary>
    /// The one file the game is, when it is one: a Z-code story, which shares its folder with
    /// others; null for a game made of its folder's files. <see cref="EngineRegistry.DetectAt"/>
    /// given such a file finds this game by it.
    /// </summary>
    public virtual string? GameFile => null;

    /// <inheritdoc/>
    public sealed override string ToString()
        => Variant.Length == 0 ? $"{Title} [{EngineId}:{GameId}]" : $"{Title} ({Variant}) [{EngineId}:{GameId}]";
}

/// <summary>Detects and instantiates one engine family.</summary>
public interface IEngineProvider
{
    /// <summary>The engine id this provider answers to, as <see cref="DetectedGame.EngineId"/> has it.</summary>
    string Id { get; }

    /// <summary>The games of this engine in a container: none, one, or several releases that match.</summary>
    IReadOnlyList<DetectedGame> Detect(IGameContainer game);

    /// <summary>An engine for a game this provider detected, to be initialised and ticked by the host.</summary>
    Engine Create(IHost host, IGameContainer game, DetectedGame detected);
}

/// <summary>The set of engines a host knows about. This is what makes one player run both MADE and ZVISION.</summary>
public sealed class EngineRegistry
{
    private readonly List<IEngineProvider> _providers = [];

    /// <summary>The providers added, in order.</summary>
    public IReadOnlyList<IEngineProvider> Providers => _providers;

    /// <summary>Adds an engine family; returns the registry, so additions can be chained.</summary>
    public EngineRegistry Add(IEngineProvider provider)
    {
        _providers.Add(provider);
        return this;
    }

    /// <summary>The games every provider detects in a container.</summary>
    public IReadOnlyList<DetectedGame> Detect(IGameContainer game)
        => _providers.SelectMany(p => p.Detect(game)).ToList();

    /// <summary>
    /// Detects the game in a folder, or in a subfolder up to <paramref name="maxDepth"/> levels
    /// down when the folder itself holds none: some releases keep their data one folder in
    /// (Return to Zork's data as ScummVM wants it, under the DOS install). Returns the
    /// container the games were found in, or null when there is none.
    /// </summary>
    public (DirectoryGameContainer Container, IReadOnlyList<DetectedGame> Games)? DetectInDirectory(string path, int maxDepth = 2)
    {
        var container = new DirectoryGameContainer(path);
        var games = Detect(container);
        if (games.Count > 0)
        {
            return (container, games);
        }

        if (maxDepth <= 0)
        {
            return null;
        }

        foreach (var subfolder in Directory.EnumerateDirectories(path).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (DetectInDirectory(subfolder, maxDepth - 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Detects the game in a container that holds a folder tree (file names with forward-slash
    /// paths, as a browser folder upload gives them): at the top, or in a folder up to
    /// <paramref name="maxDepth"/> levels down when the top holds none, like
    /// <see cref="DetectInDirectory"/>. Returns a view of the folder the games were found in.
    /// </summary>
    public (SubfolderGameContainer Container, IReadOnlyList<DetectedGame> Games)? DetectInContainer(IGameContainer tree, int maxDepth = 2)
        => DetectInFolder(tree, string.Empty, maxDepth);

    /// <summary>
    /// The games at a path: in a folder as <see cref="DetectInDirectory"/> finds them; every game
    /// on an ISO 9660 disc image (a file ending in ".iso"); or the game a file is, such as a Z-code
    /// story, found in its folder by its <see cref="DetectedGame.GameFile"/>. Empty when there are
    /// none.
    /// </summary>
    public IReadOnlyList<(IGameContainer Container, IReadOnlyList<DetectedGame> Games)> DetectAt(string path)
    {
        if (File.Exists(path) && path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
        {
            return [.. DetectAllInContainer(new IsoGameContainer(path)).Select(f => ((IGameContainer)f.Container, f.Games))];
        }

        if (File.Exists(path))
        {
            // a game that is one file, found among the others in its folder
            string name = Path.GetFileName(path);
            return [.. DetectAt(Path.GetDirectoryName(Path.GetFullPath(path))!)
                .Select(f => (f.Container, Games: (IReadOnlyList<DetectedGame>)[.. f.Games.Where(g => string.Equals(g.GameFile, name, StringComparison.OrdinalIgnoreCase))]))
                .Where(f => f.Games.Count > 0)];
        }

        return DetectInDirectory(path) is var (container, games) ? [(container, games)] : [];
    }

    /// <summary>
    /// Every folder of a tree, down to <paramref name="maxDepth"/> levels, that holds a game, with
    /// the games found there: for a disc that carries more than one (the Zork Grand Inquisitor DVD
    /// has Zork Nemesis on it too). A folder with games is not searched further.
    /// </summary>
    public IReadOnlyList<(SubfolderGameContainer Container, IReadOnlyList<DetectedGame> Games)> DetectAllInContainer(IGameContainer tree, int maxDepth = 2)
    {
        var found = new List<(SubfolderGameContainer, IReadOnlyList<DetectedGame>)>();
        DetectAllInFolder(tree, string.Empty, maxDepth, found);
        return found;
    }

    private void DetectAllInFolder(IGameContainer tree, string folder, int maxDepth, List<(SubfolderGameContainer, IReadOnlyList<DetectedGame>)> found)
    {
        var container = new SubfolderGameContainer(tree, folder);
        var games = Detect(container);
        if (games.Count > 0)
        {
            found.Add((container, games));
            return;
        }

        if (maxDepth > 0)
        {
            foreach (var subfolder in SubfolderGameContainer.Subfolders(tree, folder))
            {
                DetectAllInFolder(tree, subfolder, maxDepth - 1, found);
            }
        }
    }

    private (SubfolderGameContainer Container, IReadOnlyList<DetectedGame> Games)? DetectInFolder(IGameContainer tree, string folder, int maxDepth)
    {
        var container = new SubfolderGameContainer(tree, folder);
        var games = Detect(container);
        if (games.Count > 0)
        {
            return (container, games);
        }

        if (maxDepth <= 0)
        {
            return null;
        }

        foreach (var subfolder in SubfolderGameContainer.Subfolders(tree, folder))
        {
            if (DetectInFolder(tree, subfolder, maxDepth - 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>An engine for a detected game, from the provider of its engine id.</summary>
    public Engine Create(IHost host, IGameContainer game, DetectedGame detected)
    {
        var provider = _providers.FirstOrDefault(p => p.Id == detected.EngineId)
            ?? throw new InvalidOperationException($"No engine registered with id '{detected.EngineId}'.");
        return provider.Create(host, game, detected);
    }
}
