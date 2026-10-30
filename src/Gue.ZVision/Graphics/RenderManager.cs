namespace Gue.ZVision.Graphics;

/// <summary>
/// What the scripts ask of the screen so far: the background they set, where in it the view is,
/// and the projection. ScummVM's <c>RenderManager</c> (<c>zvision/graphics/render_manager.cpp</c>)
/// arrives with stage Z2; until then these calls are only recorded.
/// </summary>
public sealed class RenderManager
{
    public RenderTable RenderTable { get; } = new();

    /// <summary>The background image the last set_screen named.</summary>
    public string? BackgroundImage { get; private set; }

    /// <summary>The offset into the background the location change asked for.</summary>
    public int BackgroundPosition { get; private set; }

    /// <summary>Images drawn onto the background since it was set, with where they went.</summary>
    public List<(string FileName, int X, int Y)> PartialImages { get; } = [];

    public void SetBackgroundImage(string fileName)
    {
        BackgroundImage = fileName;
        PartialImages.Clear();
    }

    public void SetBackgroundPosition(int offset) => BackgroundPosition = offset;

    public void RenderImageToBackground(string fileName, int x, int y) => PartialImages.Add((fileName, x, y));

    /// <summary>rotateTo: turns the panorama to a position over a time; here it jumps there.</summary>
    public void RotateTo(int toPos, int time) => BackgroundPosition = toPos;
}
