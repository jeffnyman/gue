using Gue.Audio.Mt32;

namespace Gue.Audio.Tests;

/// <summary>
/// Finds MT-32 ROMs: the folder named by GUE_MT32_ROMS, or a <c>_mt32-roms</c> folder above the
/// test binaries. Tests that need them return early when they are not there.
/// </summary>
internal static class Mt32Roms
{
    private static readonly Lazy<Mt32RomSet?> RomSet = new(Load);

    /// <summary>The best ROM pair found (CM-32L first, as ScummVM), or null.</summary>
    public static Mt32RomSet? Set => RomSet.Value;

    public static string? Folder()
    {
        var fromEnv = Environment.GetEnvironmentVariable("GUE_MT32_ROMS");
        if (!string.IsNullOrEmpty(fromEnv) && Directory.Exists(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "_mt32-roms");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static Mt32RomSet? Load()
    {
        var folder = Folder();
        return folder is null ? null : Mt32RomSet.FromDirectory(folder);
    }
}
