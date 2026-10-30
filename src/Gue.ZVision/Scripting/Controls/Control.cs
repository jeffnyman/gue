using Gue.Core.Input;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>Control::ControlType.</summary>
public enum ControlType
{
    Unknown,
    Input,
    PushToggle,
    Slot,
    Lever,
    Save,
    Safe,
    Fist,
    Titler,
    HotMovie,
    Paint,
}

/// <summary>
/// Something in a location the player works with: ScummVM's <c>Control</c>
/// (<c>zvision/scripting/control.cpp</c>). The mouse and key handlers return true to stop the
/// controls after them from seeing the event. The input, save and titler controls come with
/// stage Z6; until then they keep their key, kind and the lines of their block.
/// </summary>
public class Control(ZVisionEngine engine, uint key, ControlType type) : IDisposable
{
    protected ZVisionEngine Engine { get; } = engine;

    protected ScriptManager ScriptManager => Engine.ScriptManager;

    public uint Key { get; } = key;

    public ControlType Type { get; } = type;

    /// <summary>The block's lines, comments and surrounding whitespace removed, for a kind not ported yet.</summary>
    public List<string> Lines { get; } = [];

    /// <summary>The state key set to this control's key when the player uses it (venus_id), or -1.</summary>
    protected int VenusId { get; set; } = -1;

    /// <summary>Whether the scripts have disabled the control.</summary>
    protected bool IsDisabled => (ScriptManager.GetStateFlag(Key) & PuzzleFlags.Disabled) != 0;

    public virtual void Focus()
    {
    }

    public virtual void Unfocus()
    {
    }

    /// <summary>onMouseDown: the left button pressed, with where in the background image.</summary>
    public virtual bool OnMouseDown((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos) => false;

    /// <summary>onMouseUp: the left button let go.</summary>
    public virtual bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos) => false;

    /// <summary>onMouseMove: true when the control changed the cursor.</summary>
    public virtual bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos) => false;

    public virtual bool OnKeyDown(InputEvent keyState) => false;

    public virtual bool OnKeyUp(InputEvent keyState) => false;

    /// <summary>Called every cycle; true stops the controls after it from being processed.</summary>
    public virtual bool Process(uint deltaTimeInMillis) => false;

    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
    }

    /// <summary>A control of a kind not ported yet: reads its block, to the line with the closing brace.</summary>
    public static Control ReadUnported(ZVisionEngine engine, uint key, ControlType type, ScriptReader stream)
    {
        var control = new Control(engine, key, type);
        string line = stream.ReadTrimmedLine();
        while (!stream.Eos && !line.Contains('}'))
        {
            control.Lines.Add(line);
            line = stream.ReadTrimmedLine();
        }

        return control;
    }

    /// <summary>setVenus: when the venus key is set, it is set to this control's venus id.</summary>
    protected void SetVenus()
    {
        if (VenusId >= 0 && ScriptManager.GetStateValue((uint)VenusId) > 0)
        {
            ScriptManager.SetStateValue(StateKey.Venus, VenusId);
        }
    }

    /// <summary>
    /// getParams: "parameter(values)". A line without both brackets leaves the last line's
    /// parameter and values as they were, as in ScummVM.
    /// </summary>
    protected static void GetParams(string inputStr, ref string parameter, ref string values)
        => GetParams(inputStr, '(', ')', ref parameter, ref values);

    /// <summary>The same split between two other characters, as the description files' "parameter:values~".</summary>
    protected static void GetParams(string inputStr, char open, char close, ref string parameter, ref string values)
    {
        int lbr = inputStr.IndexOf(open);
        if (lbr < 0)
        {
            return;
        }

        int rbr = inputStr.IndexOf(close, lbr + 1);
        if (rbr < 0)
        {
            return;
        }

        parameter = inputStr[..lbr];
        values = inputStr[(lbr + 1)..rbr];
    }

    /// <summary>The control's block a line at a time, each split by <see cref="GetParams(string, ref string, ref string)"/>, to the closing brace.</summary>
    protected static IEnumerable<(string Line, string Param, string Values)> ReadBlock(ScriptReader stream)
    {
        string param = string.Empty;
        string values = string.Empty;
        string line = stream.ReadTrimmedLine();
        GetParams(line, ref param, ref values);
        while (!stream.Eos && !line.Contains('}'))
        {
            yield return (line, param, values);
            line = stream.ReadTrimmedLine();
            GetParams(line, ref param, ref values);
        }
    }

    /// <summary>
    /// A description file (a lever's .lev, a fist's .puz) a line at a time, "parameter:values~"
    /// split as their own getParams do; null when the file cannot be opened.
    /// </summary>
    protected IEnumerable<(string Line, string Param, string Values)>? ReadDescFile(string fileName)
    {
        using var stream = Engine.Files.OpenFile(fileName);
        if (stream is null)
        {
            return null;
        }

        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Lines(new ScriptReader(data));

        static IEnumerable<(string, string, string)> Lines(ScriptReader file)
        {
            string param = string.Empty;
            string values = string.Empty;

            // the last line is read too: the loop checks for the end before reading, not after
            while (!file.Eos)
            {
                string line = file.ReadLine();
                GetParams(line, ':', '~', ref param, ref values);
                yield return (line, param, values);
            }
        }
    }

    /// <summary>eligible_objects: the item numbers, separated by spaces, read as atoi reads each.</summary>
    protected static List<int> ParseEligibleObjects(string values)
    {
        var objects = new List<int>();
        string buf = values.Length > 255 ? values[..255] : values;
        int curpos = 0;
        while (curpos < buf.Length)
        {
            int end = buf.IndexOf(' ', curpos);
            if (end < 0)
            {
                end = buf.Length;
            }

            objects.Add(CFormat.Atoi(buf[curpos..end]));
            curpos = end + 1;
        }

        return objects;
    }

    /// <summary>parseFlatControl: the view is drawn flat. The block is left to the script parser, as ScummVM leaves it.</summary>
    public static void ParseFlatControl(ZVisionEngine engine) => engine.RenderManager.RenderTable.SetRenderState(RenderState.Flat);

    /// <summary>parsePanoramaControl: the view is a panorama, with the block's angle, linscale, reversepana and zeropoint.</summary>
    public static void ParsePanoramaControl(ZVisionEngine engine, ScriptReader stream)
    {
        var table = engine.RenderManager.RenderTable;
        table.SetRenderState(RenderState.Panorama);

        string line = stream.ReadTrimmedLine();
        while (!stream.Eos && !line.Contains('}'))
        {
            if (GameFiles.MatchString(line, "angle*"))
            {
                if (CFormat.Scan(line, "angle(%f)") is { Count: 1 } fov)
                {
                    table.SetPanoramaFoV(fov.Float(0));
                }
            }
            else if (GameFiles.MatchString(line, "linscale*"))
            {
                if (CFormat.Scan(line, "linscale(%f)") is { Count: 1 } scale)
                {
                    table.SetPanoramaScale(scale.Float(0));
                }
            }
            else if (GameFiles.MatchString(line, "reversepana*"))
            {
                if (CFormat.Scan(line, "reversepana(%u)") is { Count: 1 } reverse && reverse.UInt(0) == 1)
                {
                    table.PanoramaReverse = true;
                }
            }
            else if (GameFiles.MatchString(line, "zeropoint*"))
            {
                if (CFormat.Scan(line, "zeropoint(%u)") is { Count: 1 } point)
                {
                    table.PanoramaZeroPoint = (ushort)point.UInt(0);
                }
            }

            line = stream.ReadTrimmedLine();
        }

        table.GenerateRenderTable();
    }

    /// <summary>parseTiltControl: the view tilts up and down (Nemesis only), with the block's angle, linscale and reversepana.</summary>
    public static void ParseTiltControl(ZVisionEngine engine, ScriptReader stream)
    {
        var table = engine.RenderManager.RenderTable;
        table.SetRenderState(RenderState.Tilt);

        string line = stream.ReadTrimmedLine();
        while (!stream.Eos && !line.Contains('}'))
        {
            if (GameFiles.MatchString(line, "angle*"))
            {
                if (CFormat.Scan(line, "angle(%f)") is { Count: 1 } fov)
                {
                    table.SetTiltFoV(fov.Float(0));
                }
            }
            else if (GameFiles.MatchString(line, "linscale*"))
            {
                if (CFormat.Scan(line, "linscale(%f)") is { Count: 1 } scale)
                {
                    table.SetTiltScale(scale.Float(0));
                }
            }
            else if (GameFiles.MatchString(line, "reversepana*"))
            {
                if (CFormat.Scan(line, "reversepana(%u)") is { Count: 1 } reverse && reverse.UInt(0) == 1)
                {
                    table.TiltReverse = true;
                }
            }

            line = stream.ReadTrimmedLine();
        }

        table.GenerateRenderTable();
    }
}
