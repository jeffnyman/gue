using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Text;

/// <summary>StyledTTFont's styles.</summary>
[Flags]
internal enum FontStyles
{
    None = 0x00,
    Bold = 0x01,
    Italic = 0x02,
    Underline = 0x04,
    Strikethrough = 0x08,

    /// <summary>Drawn without anti-aliasing.</summary>
    Sharp = 0x10,
}

/// <summary>
/// Port of ScummVM's <c>StyledTTFont</c> (<c>text/truetype_font.cpp</c>): the font a style tag
/// names, matched to the TrueType file the original used (<c>times.ttf</c>, <c>arial.ttf</c> and
/// so on) or, when the game's files do not have it, to the Liberation font of the same shape,
/// with underline and strikethrough drawn over the text. The Liberation fonts come with GUE, as
/// they come with ScummVM in its <c>fonts.dat</c>.
/// </summary>
internal sealed class StyledTtfFont(ZVisionEngine engine)
{
    // the fonts the games name, the original's file and the Liberation one
    private static readonly (string ZorkFont, string FontBase, string LiberationFontBase)[] SystemFonts =
    [
        ("*times new roman*", "times", "LiberationSerif"),
        ("*times*", "times", "LiberationSerif"),
        ("*century schoolbook*", "censcbk", "LiberationSerif"),
        ("*garamond*", "gara", "LiberationSerif"),
        ("*courier new*", "cour", "LiberationMono"),
        ("*courier*", "cour", "LiberationMono"),
        ("*ZorkDeath*", "cour", "LiberationMono"),
        ("*arial*", "arial", "LiberationSans"),
        ("*ZorkNormal*", "arial", "LiberationSans"),
    ];

    private TrueTypeFont? _font;
    private int _lineHeight;
    private FontStyles _style;
    private string _fontName = string.Empty;

    public bool IsLoaded => _font is not null;

    /// <summary>loadFont: false when no font could be made, and the one loaded before is kept.</summary>
    public bool LoadFont(string fontName, int point, FontStyles style)
    {
        // an empty name loads again, so as to default to Arial
        if (fontName.Length > 0 && _fontName.Equals(fontName, StringComparison.OrdinalIgnoreCase) && _lineHeight == point && _style == style)
        {
            return true;
        }

        _style = style;
        string? newFontName = null;
        string? liberationFontName = null;
        foreach (var (zorkFont, fontBase, liberationFontBase) in SystemFonts)
        {
            if (GameFiles.MatchString(fontName, zorkFont))
            {
                (newFontName, liberationFontName) = (style & (FontStyles.Bold | FontStyles.Italic)) switch
                {
                    FontStyles.Bold | FontStyles.Italic => (fontBase + "bi", liberationFontBase + "-BoldItalic"),
                    FontStyles.Bold => (fontBase + "bd", liberationFontBase + "-Bold"),
                    FontStyles.Italic => (fontBase + "i", liberationFontBase + "-Italic"),
                    _ => (fontBase, liberationFontBase + "-Regular"),
                };
                newFontName += ".ttf";
                liberationFontName += ".ttf";
                break;
            }
        }

        if (newFontName is null || liberationFontName is null)
        {
            engine.Log.Warning("zvision.text", $"Could not identify font: {fontName}. Reverting to Arial");
            newFontName = "arial.ttf";
            liberationFontName = "LiberationSans-Regular.ttf";
        }

        bool sharp = (style & FontStyles.Sharp) != 0;
        var newFont = engine.Fonts.Load(newFontName, liberationFontName, point, sharp);
        if (newFont is null)
        {
            return false;
        }

        _font = newFont;
        _fontName = fontName;
        _lineHeight = point;
        return true;
    }

    public int FontHeight => _font?.Height ?? 0;

    public int MaxCharWidth => _font?.MaxCharWidth ?? 0;

    public int GetCharWidth(int chr) => _font?.GetCharWidth(chr) ?? 0;

    public int GetKerningOffset(int left, int right) => _font?.GetKerningOffset(left, right) ?? 0;

    public int GetStringWidth(string str) => _font?.GetStringWidth(str) ?? 0;

    public void DrawChar(Surface555 dst, int chr, int x, int y, ushort color)
    {
        if (_font is null)
        {
            return;
        }

        _font.DrawChar(dst, chr, x, y, color);
        if ((_style & FontStyles.Underline) != 0)
        {
            int pos = (int)Math.Floor(_font.Height * 0.87);
            int thk = Math.Max((int)(_font.Height * 0.05), 1);
            dst.FillRect(new ZRect(x, y + pos, x + _font.GetCharWidth(chr), y + pos + thk), color);
        }

        if ((_style & FontStyles.Strikethrough) != 0)
        {
            int pos = (int)Math.Floor(_font.Height * 0.60);
            int thk = Math.Max((int)(_font.Height * 0.05), 1);
            dst.FillRect(new ZRect(x, y + pos, x + _font.GetCharWidth(chr), y + pos + thk), color);
        }
    }

    /// <summary>drawString: the text in a line <paramref name="w"/> wide, aligned in it, with its lines over it.</summary>
    public void DrawString(Surface555 dst, string str, int x, int y, int w, ushort color, TextAlign align = TextAlign.Left)
    {
        if (_font is null)
        {
            return;
        }

        // ScummVM puts right-to-left text in display order first; the games' text is left to right
        _font.DrawString(dst, str, x, y, w, color, align);
        if ((_style & FontStyles.Underline) != 0)
        {
            DrawLine(0.87);
        }

        if ((_style & FontStyles.Strikethrough) != 0)
        {
            DrawLine(0.60);
        }

        void DrawLine(double height)
        {
            int pos = (int)Math.Floor(_font.Height * height);
            int wd = Math.Min(_font.GetStringWidth(str), w);
            int stX = x;
            if (align == TextAlign.Center)
            {
                stX += (w - wd) / 2;
            }
            else if (align == TextAlign.Right)
            {
                stX += w - wd;
            }

            int thk = Math.Max((int)(_font.Height * 0.05), 1);
            dst.FillRect(new ZRect(stX, y + pos, stX + wd, y + pos + thk), color);
        }
    }

    /// <summary>renderSolidText: the text on a black surface its own size, or an empty one when it has no width or is 1024 or more wide.</summary>
    public Surface555 RenderSolidText(string str, ushort color)
    {
        if (_font is not null)
        {
            int w = _font.GetStringWidth(str);
            if (w != 0 && w < 1024)
            {
                var tmp = new Surface555(w, _font.Height);
                DrawString(tmp, str, 0, 0, w, color);
                return tmp;
            }
        }

        return new Surface555(0, 0);
    }
}

/// <summary>
/// The fonts the text has loaded, by file and size, so that each is read and rasterized once; ScummVM
/// loads the font again for each piece of text it draws.
/// </summary>
internal sealed class FontCache(ZVisionEngine engine)
{
    private readonly Dictionary<(string File, int Point, bool Sharp), TrueTypeFont?> _fonts = [];
    private readonly Dictionary<string, byte[]?> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The original's font file from the game's files, else the Liberation one by that name from them or from GUE's own.</summary>
    public TrueTypeFont? Load(string fontName, string liberationFontName, int point, bool sharp)
    {
        string file = ReadFile(fontName) is not null ? fontName : liberationFontName;
        if (_fonts.TryGetValue((file, point, sharp), out var font))
        {
            return font;
        }

        var data = ReadFile(file) ?? LiberationFonts.Open(liberationFontName);
        font = data is null ? null : TrueTypeFont.Load(data, point, TtfSizeMode.Cell, monochrome: sharp);
        _fonts[(file, point, sharp)] = font;
        return font;
    }

    private byte[]? ReadFile(string name)
    {
        if (!_files.TryGetValue(name, out var data))
        {
            // ScummVM looks for the fonts quietly; most are not among the game's files
            using var stream = engine.Files.Exists(name) ? engine.Files.OpenFile(name) : null;
            if (stream is not null)
            {
                data = new byte[stream.Length];
                stream.ReadExactly(data);
            }

            _files[name] = data;
        }

        return data;
    }
}
