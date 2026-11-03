namespace Gue.ZVision.Graphics;

/// <summary>
/// A run of pixels in or out of an effect, row after row across its region: ScummVM's
/// <c>EffectMapUnit</c>.
/// </summary>
internal readonly record struct EffectMapUnit(int Count, bool InEffect);

/// <summary>
/// A visual effect over a region of the view (waves, light, fog), port of ScummVM's
/// <c>GraphicsEffect</c> (<c>zvision/graphics/graphics_effect.h</c>). A "ported" effect works on
/// the background image before the panorama warp, the others on the working window after it.
/// </summary>
internal abstract class GraphicsEffect(ZVisionEngine engine, uint key, ZRect region, bool ported)
{
    protected ZVisionEngine Engine { get; } = engine;

    public uint Key { get; } = key;

    public ZRect Region { get; } = region;

    /// <summary>Applied to the background image before the warp (true), or to the working window after it.</summary>
    public bool IsPort { get; } = ported;

    /// <summary>What <see cref="Draw"/> returns: the region with the effect drawn on it.</summary>
    protected Surface555 Surface { get; } = new(region.Width, region.Height);

    /// <summary>Draws the effect on a copy of <paramref name="source"/> and returns it.</summary>
    public virtual Surface555 Draw(Surface555 source) => Surface;

    /// <summary>Moves the effect on a step; the region action calls it at its own pace.</summary>
    public virtual void Update()
    {
    }
}
