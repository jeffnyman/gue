using System.Text;
using Gue.Core.Hosting;
using Gue.ZVision.Detection;

namespace Gue.ZVision.Text;

/// <summary>
/// Port of ScummVM's <c>StringManager</c> (<c>text/string_manager.cpp</c>): the game's own
/// messages, from <c>nemesis.str</c> or <c>inquis.str</c>, a line each, with the style tags they
/// are drawn with. The scripts' input controls read their text styles from here too.
/// </summary>
internal sealed class StringManager
{
    /// <summary>The overwrite question, "Game saved.", the empty-name message and the quit question.</summary>
    public const int SaveExist = 23;
    public const int Saved = 4;
    public const int SaveEmpty = 21;
    public const int ExitPrompt = 6;

    // the most lines a .str file has: Nemesis uses 42 and Grand Inquisitor 56
    private const int NumTextLines = 56;

    private readonly string[] _lines = Enumerable.Repeat(string.Empty, NumTextLines).ToArray();

    /// <summary>initialize: the game's strings; ScummVM stops with an error when the file is missing, GUE logs it.</summary>
    public void Initialize(ZVisionEngine engine)
    {
        string fileName = engine.GameId == ZVisionGameId.Nemesis ? "nemesis.str" : "inquis.str";
        using var stream = engine.Files.OpenFile(fileName);
        if (stream is null)
        {
            engine.Log.Warning("zvision.text", $"{fileName} does not exist. String parsing failed");
            return;
        }

        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        var lines = ReadWideLines(data);

        // ScummVM asserts there are no more than it keeps
        for (int lineNumber = 0; lineNumber < Math.Min(lines.Count, NumTextLines); lineNumber++)
        {
            _lines[lineNumber] = engine.Description.Language == "ru" ? FixPseudo1251(lines[lineNumber]) : lines[lineNumber];
        }
    }

    public string GetTextLine(int stringNumber) => stringNumber >= 0 && stringNumber < NumTextLines ? _lines[stringNumber] : string.Empty;

    /// <summary>
    /// readWideLine: UTF-16 characters to the end of the line, which the games' files mark with the
    /// bytes 0D 0A 00 (a carriage return and line feed read as one character, and a byte over).
    /// <paramref name="eos"/> is set when a read ran into the end of the data, as the stream's
    /// end-of-stream flag is.
    /// </summary>
    public static string ReadWideLine(ReadOnlySpan<byte> data, ref int pos, out bool eos)
    {
        var line = new StringBuilder();
        eos = false;
        while (true)
        {
            if (pos + 2 > data.Length)
            {
                pos = data.Length;
                eos = true;
                break;
            }

            int value = data[pos] | data[pos + 1] << 8;
            pos += 2;
            if (value == 0x0A0D)
            {
                // the NUL after it
                if (pos >= data.Length)
                {
                    eos = true;
                }

                pos = Math.Min(pos + 1, data.Length);
                break;
            }

            line.Append((char)value);
        }

        return line.ToString();
    }

    /// <summary>
    /// A whole file's lines, read until the end of the stream is hit: a file that ends with the
    /// end-of-line bytes gives an empty line after them, as in ScummVM.
    /// </summary>
    public static List<string> ReadWideLines(ReadOnlySpan<byte> data)
    {
        var lines = new List<string>();
        int pos = 0;
        bool eos = false;
        while (!eos)
        {
            lines.Add(ReadWideLine(data, ref pos, out eos));
        }

        return lines;
    }

    /// <summary>fixPseudo1251: the Russian versions keep Windows-1251 bytes in their UTF-16 text.</summary>
    public static string FixPseudo1251(string text)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= (char)0x80 and < (char)0x100)
            {
                chars[i] = Windows1251.GetString([(byte)chars[i]])[0];
            }
        }

        return new string(chars);
    }

    private static readonly Encoding Windows1251 = CodePagesEncodingProvider.Instance.GetEncoding(1251)!;
}
