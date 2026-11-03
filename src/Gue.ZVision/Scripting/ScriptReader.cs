namespace Gue.ZVision.Scripting;

/// <summary>
/// Reads a script a line at a time as ScummVM's <c>ReadStream::readLine</c> does: a line ends at
/// a line feed or a carriage return (one following line feed is taken with it), and the end of
/// the stream is only noticed by a read that runs into it. So a file ending in a newline gives a
/// last, empty line, and one that does not sets <see cref="Eos"/> with its last line, which the
/// block parsers then never look at.
/// </summary>
internal sealed class ScriptReader(byte[] data)
{
    private int _pos;

    public bool Eos { get; private set; }

    public string ReadLine()
    {
        var line = new System.Text.StringBuilder();
        while (!Eos)
        {
            if (_pos >= data.Length)
            {
                Eos = true;
                break;
            }

            char ch = (char)data[_pos++];
            if (ch == '\r')
            {
                if (_pos < data.Length && data[_pos] == '\n')
                {
                    _pos++;
                }

                break;
            }

            if (ch == '\n')
            {
                break;
            }

            line.Append(ch);
        }

        return line.ToString();
    }

    /// <summary>
    /// trimCommentsAndWhiteSpace: everything from the first '#' goes, then the whitespace at both
    /// ends.
    /// </summary>
    public static string TrimCommentsAndWhiteSpace(string line)
    {
        int hash = line.IndexOf('#');
        return (hash >= 0 ? line[..hash] : line).Trim(CSpace);
    }

    /// <summary>What C's isspace counts as whitespace, which String::trim removes.</summary>
    internal static readonly char[] CSpace = [' ', '\t', '\n', '\v', '\f', '\r'];

    /// <summary>The next line with its comment and surrounding whitespace removed.</summary>
    public string ReadTrimmedLine() => TrimCommentsAndWhiteSpace(ReadLine());
}
