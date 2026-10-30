using System.Globalization;

namespace Gue.ZVision.Scripting;

/// <summary>
/// What C's <c>sscanf</c> and <c>atoi</c> make of the scripts' text, which ScummVM parses with
/// them: the conversions the Z-Vision code uses (<c>%d %u %hd %hu %f %lf %s %c</c>, widths, and
/// <c>*</c> to skip), whitespace in the format matching any run of whitespace, and other
/// characters matching only themselves.
/// </summary>
internal static class CFormat
{
    /// <summary>
    /// sscanf: the values converted, in order, and how many there were. Like the C function the
    /// count is -1 when the input ends before the first conversion.
    /// </summary>
    public static ScanResult Scan(string input, string format)
    {
        var values = new List<object>();
        int i = 0;
        for (int f = 0; f < format.Length; f++)
        {
            char fc = format[f];
            if (char.IsWhiteSpace(fc))
            {
                i = SkipWhiteSpace(input, i);
                continue;
            }

            if (fc != '%' || (f + 1 < format.Length && format[f + 1] == '%'))
            {
                if (fc == '%')
                {
                    f++;
                }

                if (i >= input.Length)
                {
                    return Done(values, input, i);
                }

                if (input[i] != fc)
                {
                    break;
                }

                i++;
                continue;
            }

            // %[*][width][h|l]type
            f++;
            bool suppress = f < format.Length && format[f] == '*';
            if (suppress)
            {
                f++;
            }

            int width = 0;
            while (f < format.Length && char.IsAsciiDigit(format[f]))
            {
                width = width * 10 + (format[f++] - '0');
            }

            bool half = false;
            while (f < format.Length && format[f] is 'h' or 'l')
            {
                half |= format[f] == 'h';
                f++;
            }

            if (f >= format.Length)
            {
                break;
            }

            char type = format[f];
            if (type != 'c')
            {
                i = SkipWhiteSpace(input, i);
            }

            if (i >= input.Length)
            {
                return Done(values, input, i);
            }

            int limit = width > 0 ? Math.Min(input.Length, i + width) : input.Length;
            object? value;
            switch (type)
            {
                case 'd':
                case 'u':
                    {
                        int start = i;
                        if (i < limit && input[i] is '+' or '-')
                        {
                            i++;
                        }

                        int digits = i;
                        while (i < limit && char.IsAsciiDigit(input[i]))
                        {
                            i++;
                        }

                        if (i == digits)
                        {
                            return new ScanResult(values.Count, values);
                        }

                        long number = Parse(input[start..i]);
                        // each boxed as its own type: a conditional would widen the 16-bit ones
                        value = (type, half) switch
                        {
                            ('d', true) => (object)(short)number,
                            ('d', false) => (int)number,
                            (_, true) => (ushort)number,
                            _ => (uint)number,
                        };
                        break;
                    }

                case 'f':
                    {
                        int start = i;
                        if (i < limit && input[i] is '+' or '-')
                        {
                            i++;
                        }

                        int digits = 0;
                        while (i < limit && char.IsAsciiDigit(input[i]))
                        {
                            i++;
                            digits++;
                        }

                        if (i < limit && input[i] == '.')
                        {
                            i++;
                            while (i < limit && char.IsAsciiDigit(input[i]))
                            {
                                i++;
                                digits++;
                            }
                        }

                        if (digits == 0)
                        {
                            return new ScanResult(values.Count, values);
                        }

                        if (i < limit && input[i] is 'e' or 'E')
                        {
                            int mark = i++;
                            if (i < limit && input[i] is '+' or '-')
                            {
                                i++;
                            }

                            int exponent = i;
                            while (i < limit && char.IsAsciiDigit(input[i]))
                            {
                                i++;
                            }

                            if (i == exponent)
                            {
                                i = mark;
                            }
                        }

                        value = double.Parse(input[start..i], NumberStyles.Float, CultureInfo.InvariantCulture);
                        break;
                    }

                case 's':
                    {
                        int start = i;
                        while (i < limit && !char.IsWhiteSpace(input[i]))
                        {
                            i++;
                        }

                        value = input[start..i];
                        break;
                    }

                case 'c':
                    {
                        int count = width > 0 ? width : 1;
                        if (i + count > input.Length)
                        {
                            return new ScanResult(values.Count, values);
                        }

                        value = count == 1 ? input[i] : input.Substring(i, count);
                        i += count;
                        break;
                    }

                default:
                    throw new FormatException($"Unsupported conversion %{type}.");
            }

            if (!suppress)
            {
                values.Add(value);
            }
        }

        return new ScanResult(values.Count, values);
    }

    /// <summary>atoi: leading whitespace, a sign and digits; 0 when there are none.</summary>
    public static int Atoi(string text)
    {
        int i = SkipWhiteSpace(text, 0);
        int start = i;
        if (i < text.Length && text[i] is '+' or '-')
        {
            i++;
        }

        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
        }

        return i > start ? (int)Parse(text[start..i]) : 0;
    }

    private static ScanResult Done(List<object> values, string input, int i)
        => new(values.Count == 0 && i >= input.Length ? -1 : values.Count, values);

    private static int SkipWhiteSpace(string text, int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        return i;
    }

    /// <summary>The digits as a number; past the range of a long, the value C's conversions saturate to.</summary>
    private static long Parse(string digits)
    {
        if (digits is "+" or "-" || digits.Length == 0)
        {
            return 0;
        }

        return long.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value)
            ? value
            : digits[0] == '-' ? long.MinValue : long.MaxValue;
    }
}

/// <summary>What <see cref="CFormat.Scan"/> converted: the count sscanf returns, and the values.</summary>
internal readonly record struct ScanResult(int Count, IReadOnlyList<object> Values)
{
    public int Int(int index) => Values[index] switch
    {
        int i => i,
        uint u => (int)u,
        short s => s,
        ushort us => us,
        var other => throw new InvalidCastException($"{other} is not an integer conversion."),
    };

    public uint UInt(int index) => (uint)Int(index);

    public short Short(int index) => (short)Values[index];

    public ushort UShort(int index) => (ushort)Values[index];

    public float Float(int index) => (float)(double)Values[index];

    public double Double(int index) => (double)Values[index];

    public string String(int index) => (string)Values[index];

    public char Char(int index) => (char)Values[index];
}
