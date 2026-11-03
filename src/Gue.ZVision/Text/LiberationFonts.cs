namespace Gue.ZVision.Text;

/// <summary>
/// The Liberation fonts (Sans, Serif and Mono, each Regular, Bold, Italic and BoldItalic) built
/// into the assembly, standing in for ScummVM's <c>fonts.dat</c>, which is where
/// <c>loadTTFFontFromArchive</c> finds the fonts StyledTTFont substitutes for the games' own.
/// They are under the SIL Open Font License; see <c>Text/Fonts/LICENSE</c>.
/// </summary>
internal static class LiberationFonts
{
    private const string ResourcePrefix = "Gue.ZVision.Text.Fonts.";

    /// <summary>The file names, e.g. "LiberationSans-Bold.ttf".</summary>
    public static IReadOnlyList<string> FileNames { get; } =
    [
        .. from family in new[] { "Sans", "Serif", "Mono" }
           from style in new[] { "Regular", "Bold", "Italic", "BoldItalic" }
           select $"Liberation{family}-{style}.ttf",
    ];

    /// <summary>The font file's bytes, the name matched without regard to case; null if it is not one of them.</summary>
    public static byte[]? Open(string fileName)
    {
        string? name = FileNames.FirstOrDefault(n => n.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            return null;
        }

        using var stream = typeof(LiberationFonts).Assembly.GetManifestResourceStream(ResourcePrefix + name);
        if (stream is null)
        {
            return null;
        }

        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }
}
