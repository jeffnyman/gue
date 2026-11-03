using Gue.Core.Hosting;

namespace Gue.Made.Detection;

/// <summary>The MADE games ScummVM knows. GUE runs only Return to Zork.</summary>
internal enum MadeGameId
{
    Rtz = 0,
    Manhole = 1,
    Lgop2 = 2,
    Rodney = 3,
    RsBestNde = 4,
    RsBusyNde = 5,
}

/// <summary>How a release keeps its data, which decides the files the engine opens.</summary>
[Flags]
internal enum MadeFeatures
{
    None = 0,
    Demo = 1 << 0,

    /// <summary>An installed CD: rtzcd.dat on disk beside rtzcd.prj.</summary>
    Cd = 1 << 1,

    /// <summary>A CD as shipped: rtzcd.dat packed inside rtzcd.red.</summary>
    CdCompressed = 1 << 2,
    Floppy = 1 << 3,
}

/// <summary>One file a detection entry checks: the MD5 of its first 5,000 bytes and, when known, its size.</summary>
internal sealed record MadeFileEntry(string Name, string Md5, long Size = -1);

/// <summary>A row of ScummVM's MADE detection table (<c>detection_tables.h</c>).</summary>
internal sealed record MadeGameDescription(
    string GameId,
    string Extra,
    IReadOnlyList<MadeFileEntry> Files,
    string Language,
    MadeGameId Game,
    MadeFeatures Features,
    int Version,
    int SubVersion = 0);

/// <summary>A detection result that carries the table row it matched.</summary>
internal sealed record MadeDetectedGame(MadeGameDescription Description, string Title)
    : DetectedGame(MadeEngineProvider.EngineId, Description.GameId, Title, Description.Extra, Description.Language, "dos");
