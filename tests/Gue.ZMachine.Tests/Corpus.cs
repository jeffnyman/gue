namespace Gue.ZMachine.Tests;

/// <summary>
/// Finds the real story files, for tests that want to run against them: the folder named by
/// GUE_ZCODE, or a <c>_gue/_zcode</c> folder above the test binaries.
/// </summary>
/// <remarks>
/// The stories are not part of the repository, so every method here returns an empty list
/// rather than failing when they are absent. Tests that use it return early on an empty list.
/// </remarks>
internal static class Corpus
{
    private static readonly Lazy<string?> Root = new(FindRoot);

    /// <summary>Every Z-code story file, sorted, or empty without the stories.</summary>
    public static List<string> StoryFiles() => Files(IsStoryFile);

    /// <summary>Every Blorb file beside the stories, sorted, or empty without them.</summary>
    public static List<string> BlorbFiles() => Files(f => Path.GetExtension(f) is ".blb" or ".blorb" or ".zblorb");

    /// <summary>Every file that may carry pictures and sounds: here, the Blorb files.</summary>
    public static List<string> ResourceFiles() => BlorbFiles();

    /// <summary>One named story file, or null without the stories.</summary>
    public static string? StoryFile(string name) => StoryFiles().FirstOrDefault(f => Path.GetFileName(f) == name);

    /// <summary>
    /// The Z-machine version a story file was compiled for, taken from its extension, which
    /// is how the files are named.
    /// </summary>
    public static int VersionFromExtension(string file) => file[^1] - '0';

    private static List<string> Files(Func<string, bool> wanted) =>
        Root.Value is { } root
            ? Directory.EnumerateFiles(root).Where(wanted).Order(StringComparer.Ordinal).ToList()
            : [];

    /// <summary>Every icon kept with the stories, in the folders beside them, sorted, or empty without them.</summary>
    public static List<string> IconFiles() =>
        Root.Value is { } root
            ? Directory.EnumerateFiles(root, "*.ico", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList()
            : [];

    private static bool IsStoryFile(string file) =>
        Path.GetExtension(file) is ['.', 'z', >= '1' and <= '8'];

    private static string? FindRoot()
    {
        var fromEnv = Environment.GetEnvironmentVariable("GUE_ZCODE");
        if (!string.IsNullOrEmpty(fromEnv) && Directory.Exists(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "_gue", "_zcode");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
