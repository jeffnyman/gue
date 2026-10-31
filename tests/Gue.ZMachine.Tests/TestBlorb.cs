using System.Text;

namespace Gue.ZMachine.Tests;

/// <summary>
/// Builds small Blorb files in memory, with pictures of any size and
/// format, for tests that need a resource file without shipping one.
/// </summary>
internal static class TestBlorb
{
    /// <summary>
    /// A Blorb with the given pictures, and optionally data resources,
    /// sounds, a resolution chunk, and a release number. A data resource
    /// of type FORM is written as a form whose contents the bytes are;
    /// a sound is written as a plain chunk of its type, so an AIFF,
    /// which is a form, is not what this builds.
    /// </summary>
    public static byte[] Build(IReadOnlyList<(int Number, string Type, byte[] Data)> pictures, byte[]? resolution = null, int release = 0, IReadOnlyList<(int Number, string Type, byte[] Data)>? data = null, IReadOnlyList<(int Number, string Type, byte[] Data)>? sounds = null, IReadOnlyList<int>? adaptive = null, (int Version, int Mode)? arcImage = null)
    {
        data ??= [];
        sounds ??= [];
        var others = new List<(string Id, byte[] Data)>();

        // [blorb 11.3] The pictures that take their colors from
        // whatever was plotted before them, four bytes to a number.
        if (adaptive is not null)
        {
            var numbers = new byte[adaptive.Count * 4];
            for (var i = 0; i < adaptive.Count; i++)
            {
                var number = (uint)adaptive[i];
                numbers[(i * 4) + 0] = (byte)(number >> 24);
                numbers[(i * 4) + 1] = (byte)(number >> 16);
                numbers[(i * 4) + 2] = (byte)(number >> 8);
                numbers[(i * 4) + 3] = (byte)number;
            }

            others.Add(("APal", numbers));
        }
        if (release != 0)
        {
            others.Add(("RelN", [(byte)(release >> 8), (byte)release]));
        }

        // [arc blorb] Arcturus's own declaration: the extension version
        // and the band mode, which says these pictures are a game's
        // scenes rather than an ordinary Blorb's artwork.
        if (arcImage is { } declared)
        {
            others.Add(("ARCI", [(byte)declared.Version, (byte)declared.Mode]));
        }

        if (resolution is not null)
        {
            others.Add(("Reso", resolution));
        }

        // [blorb 1] The form header, then the resource index, then the
        // other chunks, then the pictures, each entry in the index
        // pointing at its chunk's header.
        var indexLength = 4 + (12 * (pictures.Count + data.Count + sounds.Count));
        var cursor = 12 + 8 + indexLength;
        foreach (var (_, bytes) in others)
        {
            cursor += 8 + bytes.Length + (bytes.Length & 1);
        }

        var pictureStarts = new Dictionary<int, int>();
        foreach (var (number, _, bytes) in pictures)
        {
            pictureStarts[number] = cursor;
            cursor += 8 + bytes.Length + (bytes.Length & 1);
        }

        var dataStarts = new Dictionary<int, int>();
        foreach (var (number, _, bytes) in data)
        {
            dataStarts[number] = cursor;
            cursor += 8 + bytes.Length + (bytes.Length & 1);
        }

        var soundStarts = new Dictionary<int, int>();
        foreach (var (number, _, bytes) in sounds)
        {
            soundStarts[number] = cursor;
            cursor += 8 + bytes.Length + (bytes.Length & 1);
        }

        var output = new List<byte>();
        output.AddRange("FORM"u8.ToArray());
        Word(output, cursor - 8);
        output.AddRange("IFRS"u8.ToArray());

        var index = new List<byte>();
        Word(index, pictures.Count + data.Count + sounds.Count);
        foreach (var (number, _, _) in pictures)
        {
            index.AddRange("Pict"u8.ToArray());
            Word(index, number);
            Word(index, pictureStarts[number]);
        }

        foreach (var (number, _, _) in data)
        {
            index.AddRange("Data"u8.ToArray());
            Word(index, number);
            Word(index, dataStarts[number]);
        }

        foreach (var (number, _, _) in sounds)
        {
            index.AddRange("Snd "u8.ToArray());
            Word(index, number);
            Word(index, soundStarts[number]);
        }

        Chunk(output, "RIdx", index.ToArray());
        foreach (var (id, bytes) in others)
        {
            Chunk(output, id, bytes);
        }

        foreach (var (_, type, bytes) in pictures)
        {
            Chunk(output, type, bytes);
        }

        foreach (var (_, type, bytes) in data)
        {
            Chunk(output, type, bytes);
        }

        foreach (var (_, type, bytes) in sounds)
        {
            Chunk(output, type, bytes);
        }

        return output.ToArray();
    }

    /// <summary>
    /// The start of a PNG file: the signature and an IHDR chunk.
    /// </summary>
    public static byte[] Png(int width, int height)
    {
        var bytes = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Word(bytes, 13);
        bytes.AddRange("IHDR"u8.ToArray());
        Word(bytes, width);
        Word(bytes, height);
        bytes.AddRange([8, 3, 0, 0, 0]);
        Word(bytes, 0);
        return bytes.ToArray();
    }

    /// <summary>A JPEG file reduced to its frame header.</summary>
    public static byte[] Jpeg(int width, int height) =>
    [
        0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x0B, 0x08,
        (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
        0x01, 0x01, 0x11, 0x00, 0xFF, 0xD9,
    ];

    /// <summary>[blorb 2.3] A placeholder rectangle.</summary>
    public static byte[] Rect(int width, int height)
    {
        var bytes = new List<byte>();
        Word(bytes, width);
        Word(bytes, height);
        return bytes.ToArray();
    }

    /// <summary>
    /// [blorb 11.2] A resolution chunk: the standard window size, no
    /// limits, and an entry for each picture that scales.
    /// </summary>
    public static byte[] Resolution(int width, int height, params (int Number, int StandardNumerator, int StandardDenominator, int MinimumNumerator, int MinimumDenominator, int MaximumNumerator, int MaximumDenominator)[] entries)
    {
        var bytes = new List<byte>();
        Word(bytes, width);
        Word(bytes, height);
        for (var i = 0; i < 4; i++)
        {
            Word(bytes, 0);
        }

        foreach (var entry in entries)
        {
            Word(bytes, entry.Number);
            Word(bytes, entry.StandardNumerator);
            Word(bytes, entry.StandardDenominator);
            Word(bytes, entry.MinimumNumerator);
            Word(bytes, entry.MinimumDenominator);
            Word(bytes, entry.MaximumNumerator);
            Word(bytes, entry.MaximumDenominator);
        }

        return bytes.ToArray();
    }

    private static void Word(List<byte> bytes, int value) =>
        bytes.AddRange([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

    private static void Chunk(List<byte> output, string id, byte[] data)
    {
        output.AddRange(Encoding.ASCII.GetBytes(id));
        Word(output, data.Length);
        output.AddRange(data);
        if ((data.Length & 1) == 1)
        {
            output.Add(0);
        }
    }
}
