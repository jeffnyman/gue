namespace Gue.ZVision.Tests;

/// <summary>
/// Finds the game data: the folder named by GUE_GAMES, or a <c>_gue/_games</c> folder above the
/// test binaries. Tests that need a game return early when it is not there.
/// </summary>
internal static class GameLibrary
{
    private static readonly Lazy<string?> Root = new(FindRoot);

    /// <summary>A folder or file in the library, or null when it is not there.</summary>
    public static string? Path(string name)
    {
        if (Root.Value is null)
        {
            return null;
        }

        var path = System.IO.Path.Combine(Root.Value, name);
        return Directory.Exists(path) || File.Exists(path) ? path : null;
    }

    private static string? FindRoot()
    {
        var fromEnv = Environment.GetEnvironmentVariable("GUE_GAMES");
        if (!string.IsNullOrEmpty(fromEnv) && Directory.Exists(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = System.IO.Path.Combine(dir.FullName, "_gue", "_games");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
