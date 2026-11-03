using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;

namespace Gue.ZVision.Files;

/// <summary>
/// The files a Z-Vision game reads, by name alone: what ScummVM's engine sees through
/// <c>SearchMan</c> once <c>ZVision::initializePath</c> and <c>FileManager::loadZix</c>
/// (<c>zvision/zvision.cpp</c>, <c>zvision/file/file_manager.cpp</c>) have added the game folder,
/// the folders its ZIX index lists, and its ZFS archives. Folders are searched flat, one level
/// each, in the order they were added; the first that has a name wins.
/// </summary>
/// <remarks>
/// The ZIX index names folders as they were on the original discs. ScummVM drops a leading
/// "znemesis\" or "zgi\" and looks under the game folder, which suits a copy of the discs laid out
/// as its wiki describes. When that finds nothing GUE also tries the name as written from the top
/// of the tree the game was found in, which is where it is on the Grand Inquisitor DVD image, for
/// both games on it. Folders found in neither place are listed in <see cref="MissingDirectories"/>.
/// </remarks>
internal sealed class GameFiles
{
    /// <summary>How deep a folder on disk is read when the game was found in it directly.</summary>
    public const int DirectoryScanDepth = 6;

    // FileManager: genExcluded and zgiAlternates
    private static readonly string[] GenExcluded = ["*.dll", "*.ini", "*.exe", "*.isu", "*.inf", "*path*.txt", "r.svr", "*.zix", "*.hlp", "*.gid"];

    private static readonly string[] ZgiAlternates =
    [
        "c000h01q.raw", "cm00h01q.raw", "dm00h01q.raw", "e000h01q.raw", "em00h11p.raw", "em00h50q.raw", "gjnph65p.raw",
        "gjnph72p.raw", "h000h01q.raw", "m000h01q.raw", "p000h01q.raw", "q000h01q.raw", "sw00h01q.raw", "t000h01q.raw",
        "u000h01q.raw",
    ];

    private readonly IGameContainer _tree;
    private readonly ILog _log;
    private readonly FolderIndex _index;
    private readonly List<Source> _sources = [];
    private readonly HashSet<string> _archiveKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _missingDirectories = [];
    private readonly List<string> _missingFiles = [];

    private GameFiles(IGameContainer tree, string gameFolder, ILog log)
    {
        _tree = tree;
        GameFolder = gameFolder;
        _log = log;
        _index = new FolderIndex(tree);
    }

    /// <summary>The game's folder within the tree, with forward slashes; empty for its top.</summary>
    public string GameFolder { get; }

    /// <summary>The ZIX index that was read.</summary>
    public string ZixFile { get; private set; } = string.Empty;

    /// <summary>The archives added, in search order.</summary>
    public IEnumerable<ZfsArchive> Archives => _sources.OfType<ArchiveSource>().Select(a => a.Archive);

    /// <summary>The folders added, as paths in the tree, in search order.</summary>
    public IEnumerable<string> Folders => _sources.OfType<FolderSource>().Select(f => f.Folder);

    /// <summary>Folders the index lists that are not there: the game cannot be played from here.</summary>
    public IReadOnlyList<string> MissingDirectories => _missingDirectories;

    /// <summary>Files the index lists that none of the folders and archives has.</summary>
    public IReadOnlyList<string> MissingFiles => _missingFiles;

    /// <summary>
    /// Sets up the search for a game found in <paramref name="game"/>: initializePath. Throws
    /// <see cref="FileNotFoundException"/> when the game's ZIX index is not there.
    /// </summary>
    public static GameFiles Open(IGameContainer game, ZVisionGameId gameId, ILog? log = null)
    {
        var (tree, folder) = Locate(game);
        var files = new GameFiles(tree, folder, log ?? NullLog.Instance);
        files.InitializePath(gameId);
        return files;
    }

    /// <summary>
    /// The whole tree a game's container is part of, and the game's folder in it: a folder on
    /// disk is read again further down, a folder of a disc image or upload is its tree.
    /// </summary>
    public static (IGameContainer Tree, string Folder) Locate(IGameContainer game) => game switch
    {
        SubfolderGameContainer sub => (sub.Tree, sub.Folder),
        DirectoryGameContainer directory => (new DirectoryGameContainer(directory.Path, DirectoryScanDepth), string.Empty),
        _ => (game, string.Empty),
    };

    /// <summary>Whether a folder or an archive has the file.</summary>
    public bool Exists(string name) => Find(name) is not null;

    /// <summary>Opens a file, from the first folder or archive that has it. Throws <see cref="FileNotFoundException"/> when none does.</summary>
    public Stream Open(string name) => Find(name)?.Open(name, _tree) ?? throw new FileNotFoundException($"{name} is not in the game's folders or archives.", name);

    public byte[] ReadAllBytes(string name)
    {
        using var stream = Open(name);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>
    /// FileManager::open: the file, or with <paramref name="allowSrc"/> whichever of it and its
    /// ".src" alternative (the same name ending in "src") is larger. Null when neither is there.
    /// </summary>
    public Stream? OpenFile(string name, bool allowSrc = false)
    {
        bool found = Exists(name);
        if (!allowSrc)
        {
            if (!found)
            {
                _log.Warning("zvision.file", $"File {name} not found");
            }

            return found ? Open(name) : null;
        }

        string altName = SrcPath(name);
        bool altFound = Exists(altName);
        if (!found && !altFound)
        {
            _log.Warning("zvision.file", $"Unable to find file {name} or alternate file {altName}");
            return null;
        }

        if (found && altFound)
        {
            return Length(name) < Length(altName) ? Open(altName) : Open(name);
        }

        return Open(found ? name : altName);
    }

    /// <summary>FileManager::exists: the file, or with <paramref name="allowSrc"/> its ".src" alternative.</summary>
    public bool Exists(string name, bool allowSrc) => Exists(name) || (allowSrc && Exists(SrcPath(name)));

    /// <summary>The size of a file, from the first folder or archive that has it.</summary>
    public long Length(string name) => Find(name)?.Length(name, _tree) ?? throw new FileNotFoundException(name);

    /// <summary>FileManager::srcPath: the name with its last three letters replaced by "src".</summary>
    public static string SrcPath(string name)
    {
        int slash = name.LastIndexOfAny(['/', '\\']) + 1;
        string baseName = name[slash..];
        return baseName.Length < 3 ? name : name[..slash] + baseName[..^3] + "src";
    }

    /// <summary>Every name the game can open, each once, with where it is found: a tree path or "archive:member".</summary>
    public IEnumerable<(string Name, string Where)> EnumerateFiles()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in _sources)
        {
            foreach (var (name, where) in source.List())
            {
                if (seen.Add(name))
                {
                    yield return (name, where);
                }
            }
        }
    }

    /// <summary>ScummVM's matchString as the file lists use it: '*' and '?' wildcards, any case.</summary>
    public static bool MatchString(string text, string pattern)
    {
        int t = 0, p = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t])))
            {
                t++;
                p++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    private Source? Find(string name) => _sources.FirstOrDefault(s => s.Has(name));

    private void InitializePath(ZVisionGameId gameId)
    {
        AddDirectory(GameFolder);

        // addons (game patches) take search priority over files listed in .zix files
        AddSubDirectoriesMatching(GameFolder, "addon");
        foreach (var (name, _) in EnumerateFiles().Where(f => MatchString(f.Name, "*.zfs")).ToList())
        {
            AddArchive(name, name);
        }

        if (gameId == ZVisionGameId.Nemesis)
        {
            // the folder that may hold the .zix file in some versions of the game
            AddSubDirectoriesMatching(GameFolder, "znemscr");
        }

        AddSubDirectoriesMatching(GameFolder, "FONTS");

        bool loaded = gameId switch
        {
            ZVisionGameId.GrandInquisitor => LoadZix("INQUIS.ZIX"),

            // NEMESIS.ZIX from the GOG version or the original installer, MEDIUM.ZIX from a copy of
            // the CD or the Grand Inquisitor DVD
            ZVisionGameId.Nemesis => LoadZix("NEMESIS.ZIX") || LoadZix("MEDIUM.ZIX"),
            _ => throw new ArgumentException($"Unknown game {gameId}.", nameof(gameId)),
        };

        if (!loaded)
        {
            throw new FileNotFoundException(gameId == ZVisionGameId.GrandInquisitor
                ? "Unable to load file INQUIS.ZIX"
                : "Unable to load file NEMESIS.ZIX or MEDIUM.ZIX");
        }
    }

    /// <summary>FileManager::loadZix: the folders and archives, then the files, the index lists.</summary>
    private bool LoadZix(string zixName)
    {
        if (!Exists(zixName))
        {
            return false;
        }

        ZixFile = zixName;
        using var reader = new StreamReader(Open(zixName), System.Text.Encoding.Latin1);
        bool nemesisDvd = false;
        string? line;

        // the first block: the discs
        while ((line = reader.ReadLine()) is not null)
        {
            if (MatchString(line, "----------*"))
            {
                break;
            }

            // WORKAROUND: the buggy DVD .zix file for Zork Nemesis
            if (MatchString(line, "005131*"))
            {
                nemesisDvd = true;
            }
        }

        if (line is null)
        {
            throw new InvalidDataException($"Corrupt ZIX file: {zixName}");
        }

        // subdirectories and archives
        int archives = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            line = line.Trim();
            if (MatchString(line, "----------*"))
            {
                break;
            }

            if (MatchString(line, "DIR:*") || MatchString(line, "CD0:*") || MatchString(line, "CD1:*") || MatchString(line, "CD2:*"))
            {
                AddIndexedFolder(line[5..].Trim(), nemesisDvd);
                archives++;
            }
        }

        if (line is null)
        {
            throw new InvalidDataException($"Corrupt ZIX file: {zixName}");
        }

        // the individual resource files
        while ((line = reader.ReadLine()) is not null)
        {
            var parts = line.Trim().Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !uint.TryParse(parts[0], out uint dr) || dr == 0 || dr > archives)
            {
                continue;
            }

            string name = parts[1];
            if (GenExcluded.Any(excluded => MatchString(name, excluded)))
            {
                continue;
            }

            bool allowSrc = ZgiAlternates.Any(alternate => MatchString(name, alternate));
            if (allowSrc ? !Exists(name) && !Exists(SrcPath(name)) : !Exists(name))
            {
                _missingFiles.Add(name);
            }

            if (MatchString(name, "*.zfs"))
            {
                AddArchive(name, name);
            }
        }

        if (_missingFiles.Count > 0)
        {
            _log.Debug("zvision.file", $"{zixName}: {_missingFiles.Count} listed files missing, first {_missingFiles[0]}");
        }

        return true;
    }

    /// <summary>A DIR: or CDn: line of the index: an archive, or a folder to search.</summary>
    private void AddIndexedFolder(string written, bool nemesisDvd)
    {
        string asWritten = written.Replace('\\', '/');
        string line = asWritten;

        // NEMESIS.ZIX/MEDIUM.ZIX and INQUIS.ZIX name the game's own folder; ScummVM looks in the game folder instead
        foreach (var prefix in new[] { "znemesis/", "zgi/", "zgi_e/" })
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                line = line[prefix.Length..];
            }
        }

        if (line.StartsWith('.'))
        {
            line = line[1..];
        }

        if (line.StartsWith('/'))
        {
            line = line[1..];
        }

        if (line.EndsWith('/'))
        {
            line = line[..^1];
        }

        if (MatchString(line, "*.zfs"))
        {
            // the search is flat, so an archive is found by its name alone
            AddArchive(line, line[(line.LastIndexOf('/') + 1)..]);
            return;
        }

        // WORKAROUND for a missing line in the DVD version of Zork Nemesis
        if (nemesisDvd && line.EndsWith("global", StringComparison.OrdinalIgnoreCase) && line.LastIndexOf('/') > 0)
        {
            AddFolderOrFallback(line[..line.LastIndexOf('/')], asWritten[..asWritten.LastIndexOf('/')]);
        }

        AddFolderOrFallback(line, asWritten);
    }

    private void AddFolderOrFallback(string relativeToGame, string asWritten)
    {
        if (AddSubDirectoriesMatching(GameFolder, relativeToGame) > 0)
        {
            return;
        }

        // GUE: the folder as the disc had it, from the top of the tree (the DVD image)
        string fromTop = asWritten.TrimStart('.', '/').TrimEnd('/');
        if (fromTop.Length > 0 && AddSubDirectoriesMatching(string.Empty, fromTop) > 0)
        {
            return;
        }

        _missingDirectories.Add(asWritten);
    }

    /// <summary>SearchMan.addDirectory(..., depth 1, flat): the files directly in a folder of the tree.</summary>
    private void AddDirectory(string folder) => _sources.Add(new FolderSource(folder, _index.FilesIn(folder)));

    /// <summary>SearchMan.addSubDirectoriesMatching: every folder matching a slash-separated pattern, any case. Returns how many.</summary>
    private int AddSubDirectoriesMatching(string folder, string pattern)
    {
        var matches = new List<string> { folder };
        foreach (var component in pattern.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            matches = matches.SelectMany(m => _index.SubfoldersOf(m).Where(sub => MatchString(sub[(sub.LastIndexOf('/') + 1)..], component))).ToList();
        }

        foreach (var match in matches)
        {
            AddDirectory(match);
        }

        return matches.Count;
    }

    /// <summary>new ZfsArchive(name) added to SearchMan under <paramref name="key"/>, unless one already is.</summary>
    private void AddArchive(string key, string name)
    {
        if (!_archiveKeys.Add(key))
        {
            return;
        }

        var folder = _sources.OfType<FolderSource>().FirstOrDefault(f => f.Has(name));
        if (folder is null)
        {
            // ScummVM warns; the DVD's MEDIUM.ZIX names znemscr\cursor.zfs, which its file list then
            // finds in zassets\global, so it is only worth a debug line
            _log.Debug("zvision.file", $"ZFSArchive::ZFSArchive(): Could not find the archive file {name}");
            return;
        }

        // the index can list an archive both as a folder line and as a file; ScummVM opens it twice,
        // but the first copy always wins a search
        string path = folder.PathOf(name);
        if (_sources.OfType<ArchiveSource>().Any(a => a.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _sources.Add(new ArchiveSource(new ZfsArchive(name, () => _tree.Open(path)), path));
    }

    private abstract class Source
    {
        public abstract bool Has(string name);

        public abstract Stream Open(string name, IGameContainer tree);

        public abstract long Length(string name, IGameContainer tree);

        public abstract IEnumerable<(string Name, string Where)> List();
    }

    private sealed class FolderSource(string folder, IReadOnlyDictionary<string, string> files) : Source
    {
        public string Folder { get; } = folder;

        public override bool Has(string name) => files.ContainsKey(name);

        public string PathOf(string name) => files[name];

        public override Stream Open(string name, IGameContainer tree) => tree.Open(files[name]);

        public override long Length(string name, IGameContainer tree) => tree.GetLength(files[name]);

        public override IEnumerable<(string Name, string Where)> List() => files.Select(f => (f.Key, f.Value));
    }

    private sealed class ArchiveSource(ZfsArchive archive, string path) : Source
    {
        public ZfsArchive Archive { get; } = archive;

        /// <summary>Where the archive is in the tree.</summary>
        public string Path { get; } = path;

        public override bool Has(string name) => Archive.HasFile(name);

        public override Stream Open(string name, IGameContainer tree) => new MemoryStream(Archive.Read(name)!, writable: false);

        public override long Length(string name, IGameContainer tree) => Archive.GetEntry(name)!.Size;

        public override IEnumerable<(string Name, string Where)> List() => Archive.Entries.Select(e => (e.Name, $"{Archive.Name}:{e.Name}"));
    }

    /// <summary>The tree's folders and the files directly in each, from its list of file paths.</summary>
    private sealed class FolderIndex
    {
        private readonly Dictionary<string, Dictionary<string, string>> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SortedSet<string>> _subfolders = new(StringComparer.OrdinalIgnoreCase);

        public FolderIndex(IGameContainer tree)
        {
            foreach (var file in tree.EnumerateFiles())
            {
                string path = file.Replace('\\', '/');
                int slash = path.LastIndexOf('/');
                string folder = slash < 0 ? string.Empty : path[..slash];
                Folder(folder).TryAdd(path[(slash + 1)..], file);

                // every folder on the way down, so that folders holding only folders are found
                while (folder.Length > 0)
                {
                    int up = folder.LastIndexOf('/');
                    string parent = up < 0 ? string.Empty : folder[..up];
                    if (!_subfolders.TryGetValue(parent, out var children))
                    {
                        _subfolders[parent] = children = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                    }

                    if (!children.Add(folder))
                    {
                        break;
                    }

                    folder = parent;
                }
            }
        }

        public IReadOnlyDictionary<string, string> FilesIn(string folder)
            => _files.TryGetValue(folder, out var files) ? files : new Dictionary<string, string>();

        public IEnumerable<string> SubfoldersOf(string folder)
            => _subfolders.TryGetValue(folder, out var children) ? children : [];

        private Dictionary<string, string> Folder(string folder)
        {
            if (!_files.TryGetValue(folder, out var files))
            {
                _files[folder] = files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            return files;
        }
    }
}
