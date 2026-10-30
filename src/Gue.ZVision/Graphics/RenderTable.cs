namespace Gue.ZVision.Graphics;

/// <summary>How the view is drawn: RenderTable::RenderState.</summary>
public enum RenderState
{
    Panorama,
    Tilt,
    Flat,
}

/// <summary>
/// The view's projection and its options, which a location's pana, tilt and flat controls set:
/// the settings half of ScummVM's <c>RenderTable</c> (<c>zvision/graphics/render_table.cpp</c>).
/// The warp itself comes with the renderer (stage Z2).
/// </summary>
public sealed class RenderTable
{
    public RenderState State { get; private set; } = RenderState.Flat;

    /// <summary>The panorama's vertical field of view, in radians.</summary>
    public float PanoramaFoV { get; private set; }

    public float PanoramaScale { get; private set; }

    public bool PanoramaReverse { get; set; }

    public ushort PanoramaZeroPoint { get; set; }

    /// <summary>The tilt's vertical field of view, in radians.</summary>
    public float TiltFoV { get; private set; }

    public float TiltScale { get; private set; }

    public bool TiltReverse { get; set; }

    /// <summary>setRenderState: a panorama or tilt starts from its defaults.</summary>
    public void SetRenderState(RenderState state)
    {
        State = state;
        switch (state)
        {
            case RenderState.Panorama:
                PanoramaFoV = DegreesToRadians(27.0f);
                PanoramaScale = 0.55f;
                PanoramaReverse = false;
                PanoramaZeroPoint = 0;
                break;
            case RenderState.Tilt:
                TiltFoV = DegreesToRadians(27.0f);
                TiltScale = 0.65f;
                TiltReverse = false;
                break;
        }
    }

    public void SetPanoramaFoV(float fov) => PanoramaFoV = DegreesToRadians(fov);

    public void SetPanoramaScale(float scale) => PanoramaScale = scale;

    public void SetTiltFoV(float fov) => TiltFoV = DegreesToRadians(fov);

    public void SetTiltScale(float scale) => TiltScale = scale;

    /// <summary>generateRenderTable: the warp is computed by the renderer in stage Z2.</summary>
    public void GenerateRenderTable()
    {
    }

    private static float DegreesToRadians(float degrees) => degrees * MathF.PI / 180.0f;
}
