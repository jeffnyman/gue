using System.Text;

namespace Gue.Made.Script;

/// <summary>
/// The C <c>printf</c> subset the game's text uses with its 16-bit arguments, for sfDrawText
/// (ScummVM passes the text to <c>Common::String::format</c>). Supports flags, width and the
/// d, i, u, x, X, c and % conversions; anything else is copied as it stands.
/// </summary>
internal static class Printf
{
    public static string Format(string format, ReadOnlySpan<short> args)
    {
        var result = new StringBuilder(format.Length + 16);
        int argIndex = 0;

        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c != '%')
            {
                result.Append(c);
                continue;
            }

            int start = i++;
            bool leftAlign = false, zeroPad = false, plus = false, space = false;
            for (; i < format.Length && "-0+ #".Contains(format[i]); i++)
            {
                switch (format[i])
                {
                    case '-': leftAlign = true; break;
                    case '0': zeroPad = true; break;
                    case '+': plus = true; break;
                    case ' ': space = true; break;
                }
            }

            int width = 0;
            for (; i < format.Length && char.IsAsciiDigit(format[i]); i++)
            {
                width = width * 10 + (format[i] - '0');
            }

            // length modifiers make no difference to 16-bit values
            while (i < format.Length && format[i] is 'h' or 'l')
            {
                i++;
            }

            if (i >= format.Length)
            {
                result.Append(format, start, format.Length - start);
                break;
            }

            char conversion = format[i];
            short arg = argIndex < args.Length ? args[argIndex] : (short)0;
            string text;
            switch (conversion)
            {
                case '%':
                    result.Append('%');
                    continue;
                case 'd' or 'i':
                    text = arg.ToString();
                    if (arg >= 0 && (plus || space))
                    {
                        text = (plus ? "+" : " ") + text;
                    }

                    break;
                case 'u':
                    text = ((ushort)arg).ToString();
                    break;
                case 'x':
                    text = ((ushort)arg).ToString("x");
                    break;
                case 'X':
                    text = ((ushort)arg).ToString("X");
                    break;
                case 'c':
                    text = ((char)(byte)arg).ToString();
                    break;
                default:
                    result.Append(format, start, i - start + 1);
                    continue;
            }

            argIndex++;
            if (text.Length < width)
            {
                text = leftAlign
                    ? text.PadRight(width)
                    : zeroPad && conversion != 'c'
                        ? (text.StartsWith('-') ? "-" + text[1..].PadLeft(width - 1, '0') : text.PadLeft(width, '0'))
                        : text.PadLeft(width);
            }

            result.Append(text);
        }

        return result.ToString();
    }
}
