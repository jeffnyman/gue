using Gue.Core.Hosting;
using Gue.ZVision.Graphics;
using Gue.ZVision.Text;

namespace Gue.ZVision.Scripting.Effects;

/// <summary>
/// ttyTextNode (<c>scripting/effects/ttytext_effect.cpp</c>): a text file typed out into a
/// rectangle of the background a character at a time, a word moved to the next line when it
/// would not fit and the text scrolled up when it reaches the bottom, in a font drawn without
/// anti-aliasing. Its key is 1 while it types and 2 once it is done. ScummVM also types
/// right-to-left text from the right; the games' text is left to right.
/// </summary>
internal sealed class TtyTextEffect : ScriptingEffect
{
    private readonly ZRect _r;
    private readonly TextStyleState _state = new() { Sharp = true };
    private readonly StyledTtfFont _fnt;
    private readonly string _txtbuf = string.Empty;
    private readonly int _delay;
    private readonly Surface555 _img;
    private int _txtpos;
    private int _lineStartPos;
    private int _nexttime;
    private short _dx;
    private short _startX;
    private short _dy;

    public TtyTextEffect(ZVisionEngine engine, uint key, string fileName, ZRect r, int delay)
        : base(engine, key, ScriptingEffectType.TtyText)
    {
        FileName = fileName;
        _delay = delay;
        _r = r;
        _fnt = new StyledTtfFont(engine);

        // ScummVM would stop on a file it cannot open
        using (var file = engine.Files.OpenFile(fileName))
        {
            if (file is not null)
            {
                var data = new byte[file.Length];
                file.ReadExactly(data);
                foreach (string line in StringManager.ReadWideLines(data))
                {
                    if (line.Length > 0)
                    {
                        _txtbuf += engine.Description.Language == "ru" ? StringManager.FixPseudo1251(line) : line;
                    }
                }
            }
            else
            {
                engine.Log.Warning("zvision.text", $"ttytext: {fileName} could not be opened");
            }
        }

        _img = new Surface555(Math.Max(_r.Width, 0), Math.Max(_r.Height, 0));
        _state.ReadAllStyles(_txtbuf);
        _state.UpdateFontWithTextState(_fnt);
        ScriptManager.SetStateValue(Key, 1);
    }

    public string FileName { get; }

    /// <summary>The text typed so far, for tests: how far into the file it is.</summary>
    public int Position => _txtpos;

    public int Length => _txtbuf.Length;

    public override bool Process(uint deltaTimeInMillis)
    {
        _nexttime -= (int)deltaTimeInMillis;
        if (_nexttime >= 0)
        {
            return false;
        }

        if (_txtpos >= _txtbuf.Length)
        {
            return Stop();
        }

        if (_txtbuf[_txtpos] == '<')
        {
            int start = _txtpos;
            while (_txtpos < _txtbuf.Length && _txtbuf[_txtpos] != '>')
            {
                _txtpos++;
            }

            int end = _txtpos;
            var ret = TextChange.None;
            if (end - start - 1 > 0)
            {
                string buf = _txtbuf.Substring(start + 1, end - start - 1);
                ret = _state.ParseStyle(buf, buf.Length);
            }

            if ((ret & (TextChange.FontType | TextChange.FontStyle)) != 0)
            {
                _state.UpdateFontWithTextState(_fnt);
            }
            else if ((ret & TextChange.Newline) != 0)
            {
                NewLine();
            }

            if ((ret & TextChange.HasStateBox) != 0)
            {
                foreach (char c in ScriptManager.GetStateValue((uint)_state.StateBox).ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    OutChar(c);
                }
            }

            _txtpos++;
            _lineStartPos = _txtpos;
            _startX = _dx;
        }
        else
        {
            // how much of the line fits: up to the space before the first word that would not
            int pos = _lineStartPos;
            int dx = _startX;
            while (pos < _txtbuf.Length && _txtbuf[pos] != '<')
            {
                char chr = _txtbuf[pos];
                if (chr == ' ')
                {
                    int i = pos + 1;
                    int width = _fnt.GetCharWidth(chr);
                    while (i < _txtbuf.Length && _txtbuf[i] != ' ' && _txtbuf[i] != '<')
                    {
                        width += _fnt.GetCharWidth(_txtbuf[i]);
                        i++;
                    }

                    if (dx + (ushort)width > _r.Width)
                    {
                        break;
                    }
                }

                dx += _fnt.GetCharWidth(chr);
                pos++;
            }

            if (pos == _txtpos)
            {
                NewLine();
            }
            else
            {
                OutChar(_txtbuf[_txtpos]);
            }

            _txtpos++;
        }

        _nexttime = _delay;
        Engine.RenderManager.BlitSurfaceToBkg(_img, _r.Left, _r.Top);
        return false;
    }

    public override void Dispose()
    {
        ScriptManager.SetStateValue(Key, 2);
        base.Dispose();
    }

    /// <summary>scroll: up by whole lines, until the next line fits at the bottom.</summary>
    private void Scroll()
    {
        int scrl = 0;
        while (_dy - scrl > _r.Height - _fnt.FontHeight)
        {
            scrl += _fnt.FontHeight;
        }

        for (int h = scrl; h < _img.Height; h++)
        {
            _img.Row(h).CopyTo(_img.Row(h - scrl));
        }

        _img.FillRect(new ZRect(0, _img.Height - scrl, _img.Width, _img.Height), 0);
        _dy = (short)(_dy - scrl);
    }

    private void NewLine()
    {
        _dy = (short)(_dy + _fnt.FontHeight);
        _dx = 0;
        _lineStartPos = _txtpos + 1;
        _startX = _dx;
    }

    private void OutChar(char chr)
    {
        if (_dx + _fnt.GetCharWidth(chr) > _r.Width)
        {
            NewLine();
        }

        if (_dy + _fnt.FontHeight >= _r.Height)
        {
            Scroll();
        }

        _fnt.DrawChar(_img, chr, _dx, _dy, _state.TextColor);
        _dx = (short)(_dx + _fnt.GetCharWidth(chr));
    }
}
