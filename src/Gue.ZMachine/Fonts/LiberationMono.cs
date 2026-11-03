namespace Gue.ZMachine.Fonts;

/// <summary>
/// Liberation Mono (Regular, Bold, Italic and BoldItalic), built into the assembly: the face the
/// screen is set in. Under the SIL Open Font License; see <c>Fonts/LICENSE</c>.
/// </summary>
internal static class LiberationMono
{
    private const string ResourcePrefix = "Gue.ZMachine.Fonts.";

    /// <summary>The font file's bytes, in the style a Z-machine style asks for.</summary>
    public static byte[] Open(bool bold, bool italic)
    {
        var name = (bold, italic) switch
        {
            (false, false) => "LiberationMono-Regular.ttf",
            (true, false) => "LiberationMono-Bold.ttf",
            (false, true) => "LiberationMono-Italic.ttf",
            (true, true) => "LiberationMono-BoldItalic.ttf",
        };

        using var stream = typeof(LiberationMono).Assembly.GetManifestResourceStream(ResourcePrefix + name)
            ?? throw new InvalidOperationException($"{name} is not built in.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }
}
