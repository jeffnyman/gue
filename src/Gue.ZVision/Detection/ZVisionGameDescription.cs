using Gue.Core.Hosting;

namespace Gue.ZVision.Detection;

/// <summary>ScummVM's <c>ZVisionGameId</c>.</summary>
internal enum ZVisionGameId
{
    None = 0,
    Nemesis = 1,
    GrandInquisitor = 2,
}

/// <summary>The release flags of a detection row that the engine acts on.</summary>
[Flags]
internal enum ZVisionFeatures
{
    None = 0,
    Demo = 1 << 0,

    /// <summary>ADGF_DVD: Grand Inquisitor's DVD, with high-resolution MPEG-2 movies beside the AVIs.</summary>
    Dvd = 1 << 1,
}

/// <summary>One file a detection entry checks: the MD5 of its first 5,000 bytes and its size.</summary>
internal sealed record ZVisionFileEntry(string Name, string Md5, long Size);

/// <summary>A row of ScummVM's Z-Vision detection table (<c>detection_tables.h</c>).</summary>
internal sealed record ZVisionGameDescription(
    string GameId,
    string Extra,
    IReadOnlyList<ZVisionFileEntry> Files,
    string Language,
    string Platform,
    ZVisionFeatures Features,
    ZVisionGameId Game);

/// <summary>A detection result that carries the table row it matched.</summary>
internal sealed record ZVisionDetectedGame(ZVisionGameDescription Description, string Title)
    : DetectedGame(ZVisionEngineProvider.EngineId, Description.GameId, Title, Description.Extra, Description.Language, Description.Platform);
