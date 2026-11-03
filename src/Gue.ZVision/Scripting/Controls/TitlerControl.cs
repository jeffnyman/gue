using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Text;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// Port of ScummVM's <c>TitlerControl</c> (<c>titler_control.cpp</c>), only in Nemesis's death
/// screen with its Restore and Exit buttons: lines of text from a strings file, one of which the
/// display_message action draws, wrapped, onto the background in a black rectangle.
/// </summary>
internal sealed class TitlerControl : Control
{
    private readonly List<string> _strings = [];
    private readonly ZRect _rectangle;
    private readonly Surface555? _surface;
    private int _curString = -1;

    public TitlerControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Titler)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "string_resource_file"))
            {
                ReadStringsFile(values);
            }
            else if (GameFiles.MatchString(param, "rectangle"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _rectangle = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
        }

        if (!_rectangle.IsEmpty)
        {
            _surface = new Surface555(_rectangle.Width, _rectangle.Height);
        }
    }

    public IReadOnlyList<string> Strings => _strings;

    /// <summary>The line on show, or -1.</summary>
    public int CurrentString => _curString;

    /// <summary>setString: the line drawn, when it is another one and there is such a line.</summary>
    public void SetString(int strLine)
    {
        if (strLine != _curString && strLine >= 0 && strLine < _strings.Count && _surface is not null)
        {
            _surface.Fill(0);
            Engine.TextRenderer.DrawTextWithWordWrapping(_strings[strLine], _surface);
            Engine.RenderManager.BlitSurfaceToBkg(_surface, _rectangle.Left, _rectangle.Top);
            _curString = strLine;
        }
    }

    private void ReadStringsFile(string fileName)
    {
        using var file = Engine.Files.OpenFile(fileName);
        if (file is null)
        {
            Engine.Log.Warning("zvision.control", $"String_resource_file {fileName} could could be opened");
            return;
        }

        var data = new byte[file.Length];
        file.ReadExactly(data);
        _strings.Clear();
        _strings.AddRange(StringManager.ReadWideLines(data));
    }
}
