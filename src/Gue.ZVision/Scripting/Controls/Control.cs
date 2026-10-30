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
/// (<c>zvision/scripting/control.cpp</c>). The kinds are ported with stage Z3; until then a
/// control keeps its key, its kind and the lines of its block.
/// </summary>
public class Control(ZVisionEngine engine, uint key, ControlType type) : IDisposable
{
    protected ZVisionEngine Engine { get; } = engine;

    public uint Key { get; } = key;

    public ControlType Type { get; } = type;

    /// <summary>The block's lines, comments and surrounding whitespace removed, until the kind is ported.</summary>
    public List<string> Lines { get; } = [];

    public virtual void Focus()
    {
    }

    public virtual void Unfocus()
    {
    }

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
