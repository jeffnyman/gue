using Gue.Audio.Mt32;

namespace Gue.Made.Tests;

/// <summary>
/// Finds the game data: the folder named by GUE_GAMES, or a <c>_gue/_games</c> folder above the
/// test binaries; and the MT-32 ROMs, in GUE_MT32_ROMS or a <c>_mt32-roms</c> folder above them.
/// Tests that need either return early when it is not there.
/// </summary>
internal static class GameLibrary
{
    private static readonly Lazy<string?> Root = new(FindRoot);

    public static string? Folder(string name)
    {
        if (Root.Value is null)
        {
            return null;
        }

        var folder = Path.Combine(Root.Value, name);
        return Directory.Exists(folder) ? folder : null;
    }

    /// <summary>The best MT-32 ROM pair found (CM-32L first, as ScummVM), or null.</summary>
    public static Mt32RomSet? Mt32Roms() => Find("GUE_MT32_ROMS", "_mt32-roms") is { } folder ? Mt32RomSet.FromDirectory(folder) : null;

    private static string? FindRoot() => Find("GUE_GAMES", Path.Combine("_gue", "_games"));

    private static string? Find(string variable, string relative)
    {
        var fromEnv = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrEmpty(fromEnv) && Directory.Exists(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
