using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;

namespace Gue.ZVision.Text;

/// <summary>TextJustification.</summary>
internal enum TextJustification
{
    Center = 0,
    Left = 1,
    Right = 2,
}

/// <summary>TextChange: what a style tag changed.</summary>
[Flags]
internal enum TextChange
{
    None = 0x0,
    FontType = 0x1,
    FontStyle = 0x2,
    Newline = 0x4,
    HasStateBox = 0x8,
}

/// <summary>
/// TextStyleState (<c>text/text.cpp</c>): the font, size, colour, styles and justification the
/// games' text tags set, such as <c>&lt;FONT "Times New Roman" BOLD on POINT 22 RED 75&gt;</c>.
/// </summary>
internal sealed class TextStyleState
{
    public string FontName { get; set; } = "Arial";

    public TextJustification Justification { get; set; } = TextJustification.Left;

    public short Size { get; set; } = 12;

    public byte Red { get; set; } = 255;

    public byte Green { get; set; } = 255;

    public byte Blue { get; set; } = 255;

    public bool Italic { get; set; }

    public bool Bold { get; set; }

    public bool Underline { get; set; }

    public bool Strikeout { get; set; }

    /// <summary>The state key whose value a statebox tag shows.</summary>
    public int StateBox { get; set; }

    /// <summary>Drawn without anti-aliasing (the ttytext effect's).</summary>
    public bool Sharp { get; set; }

    public ushort TextColor => Surface555.FromRgb(Red, Green, Blue);

    /// <summary>parseStyle: the words of one tag (without its brackets), and what they changed.</summary>
    public TextChange ParseStyle(string str, int len)
    {
        string buf = str[..Math.Min(len, str.Length)];
        var retval = TextChange.None;
        var tokenizer = new Tokenizer(buf);
        while (!tokenizer.Empty)
        {
            string token = tokenizer.NextToken();
            if (Is(token, "font"))
            {
                token = tokenizer.NextToken();
                if (token.StartsWith('"'))
                {
                    string tmp = token[1..];
                    while (!token.EndsWith('"') && !tokenizer.Empty)
                    {
                        token = tokenizer.NextToken();
                        tmp += " " + token;
                    }

                    if (tmp.EndsWith('"'))
                    {
                        tmp = tmp[..^1];
                    }

                    FontName = tmp;
                }
                else if (!tokenizer.Empty)
                {
                    // a name that is the tag's last word is not taken, as in ScummVM
                    FontName = token;
                }

                retval |= TextChange.FontType;
            }
            else if (Is(token, "blue") || Is(token, "red") || Is(token, "green"))
            {
                if (!tokenizer.Empty)
                {
                    int tmp = CFormat.Atoi(tokenizer.NextToken());
                    byte current = Is(token, "blue") ? Blue : Is(token, "red") ? Red : Green;
                    if (current != tmp)
                    {
                        if (Is(token, "blue"))
                        {
                            Blue = (byte)tmp;
                        }
                        else if (Is(token, "red"))
                        {
                            Red = (byte)tmp;
                        }
                        else
                        {
                            Green = (byte)tmp;
                        }

                        retval |= TextChange.FontStyle;
                    }
                }
            }
            else if (Is(token, "newline"))
            {
                retval |= TextChange.Newline;
            }
            else if (Is(token, "point"))
            {
                if (!tokenizer.Empty)
                {
                    int tmp = CFormat.Atoi(tokenizer.NextToken());
                    if (Size != tmp)
                    {
                        Size = (short)tmp;
                        retval |= TextChange.FontType;
                    }
                }
            }
            else if (Is(token, "escapement") || Is(token, "skipcolor"))
            {
                // read and not used
                if (!tokenizer.Empty)
                {
                    tokenizer.NextToken();
                }
            }
            else if (Is(token, "italic") || Is(token, "underline") || Is(token, "strikeout") || Is(token, "bold"))
            {
                if (!tokenizer.Empty)
                {
                    string onOff = tokenizer.NextToken();
                    bool? value = Is(onOff, "on") ? true : Is(onOff, "off") ? false : null;
                    if (value is { } set && SetStyle(token, set))
                    {
                        retval |= TextChange.FontStyle;
                    }
                }
            }
            else if (Is(token, "statebox"))
            {
                if (!tokenizer.Empty)
                {
                    StateBox = CFormat.Atoi(tokenizer.NextToken());
                    retval |= TextChange.HasStateBox;
                }
            }
            else if (Is(token, "justify"))
            {
                if (!tokenizer.Empty)
                {
                    token = tokenizer.NextToken();
                    if (Is(token, "center"))
                    {
                        Justification = TextJustification.Center;
                    }
                    else if (Is(token, "left"))
                    {
                        Justification = TextJustification.Left;
                    }
                    else if (Is(token, "right"))
                    {
                        Justification = TextJustification.Right;
                    }
                }
            }

            // "image" is not used
        }

        return retval;
    }

    /// <summary>readAllStyles: every tag in the text, in order, for the style the text ends with.</summary>
    public void ReadAllStyles(string txt)
    {
        int startTextPosition = -1;
        for (int i = 0; i < txt.Length; i++)
        {
            if (txt[i] == '<')
            {
                startTextPosition = i;
            }
            else if (txt[i] == '>')
            {
                int endTextPosition = i;
                if (startTextPosition != -1 && endTextPosition - startTextPosition - 1 > 0)
                {
                    ParseStyle(txt[(startTextPosition + 1)..], endTextPosition - startTextPosition - 1);
                }
            }
        }
    }

    /// <summary>updateFontWithTextState: the font loaded for the state's name, size and styles.</summary>
    public void UpdateFontWithTextState(StyledTtfFont font)
    {
        var style = FontStyles.None;
        if (Bold)
        {
            style |= FontStyles.Bold;
        }

        if (Italic)
        {
            style |= FontStyles.Italic;
        }

        if (Underline)
        {
            style |= FontStyles.Underline;
        }

        if (Strikeout)
        {
            style |= FontStyles.Strikethrough;
        }

        if (Sharp)
        {
            style |= FontStyles.Sharp;
        }

        font.LoadFont(FontName, Size, style);
    }

    private bool SetStyle(string token, bool value)
    {
        bool changed;
        if (Is(token, "italic"))
        {
            changed = Italic != value;
            Italic = value;
        }
        else if (Is(token, "underline"))
        {
            changed = Underline != value;
            Underline = value;
        }
        else if (Is(token, "strikeout"))
        {
            changed = Strikeout != value;
            Strikeout = value;
        }
        else
        {
            changed = Bold != value;
            Bold = value;
        }

        return changed;
    }

    private static bool Is(string token, string word) => GameFiles.MatchString(token, word);

    /// <summary>Common::StringTokenizer on spaces: the words, with the empty ones between spaces skipped.</summary>
    private sealed class Tokenizer(string text)
    {
        private int _pos;

        public bool Empty
        {
            get
            {
                while (_pos < text.Length && text[_pos] == ' ')
                {
                    _pos++;
                }

                return _pos >= text.Length;
            }
        }

        public string NextToken()
        {
            if (Empty)
            {
                return string.Empty;
            }

            int start = _pos;
            while (_pos < text.Length && text[_pos] != ' ')
            {
                _pos++;
            }

            return text[start.._pos];
        }
    }
}
