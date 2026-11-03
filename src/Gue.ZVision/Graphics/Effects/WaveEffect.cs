namespace Gue.ZVision.Graphics.Effects;

/// <summary>
/// Ripples over a region (Nemesis's water and heat haze), port of ScummVM's <c>WaveFx</c>
/// (<c>zvision/graphics/effects/wave.cpp</c>). The offsets of every frame are worked out up front
/// for a quarter of the region, and each quarter of it is drawn from the source moved by them:
/// right and down by the same amount, clamped to the region.
/// </summary>
internal sealed class WaveEffect : GraphicsEffect
{
    private readonly int _frameCount;
    private readonly int _halfWidth;
    private readonly int _halfHeight;
    private readonly sbyte[][] _ampls;
    private int _frame;

    /// <summary>
    /// The WaveFx constructor: for each frame, the offset at each point of a quarter of the region,
    /// a sine of its distance from the quarter's centre (stretched by <paramref name="centerX"/>
    /// and <paramref name="centerY"/>) over the wave length, its phase moved on by
    /// <paramref name="speed"/> a frame.
    /// </summary>
    public WaveEffect(ZVisionEngine engine, uint key, ZRect region, bool ported, short frames, short centerX, short centerY, float amplitude, float waveLength, float speed)
        : base(engine, key, region, ported)
    {
        _frameCount = frames;
        _ampls = new sbyte[Math.Max(_frameCount, 0)][];
        _halfWidth = (short)(Region.Width / 2);
        _halfHeight = (short)(Region.Height / 2);

        int frameSize = _halfWidth * _halfHeight;
        float phase = 0;
        int quarterWidth = (short)(_halfWidth / 2);
        int quarterHeight = (short)(_halfHeight / 2);
        for (int i = 0; i < _ampls.Length; i++)
        {
            _ampls[i] = new sbyte[frameSize];
            for (int y = 0; y < _halfHeight; y++)
            {
                for (int x = 0; x < _halfWidth; x++)
                {
                    int dx = (short)(x - quarterWidth);
                    int dy = (short)(y - quarterHeight);

                    // as the C++ types it: the distance in float (sqrt of a float is the float
                    // overload), divided by a double, so the sine and the product in double
                    float distance = MathF.Sqrt(dx * dx / (float)centerX + dy * dy / (float)centerY);
                    _ampls[i][x + y * _halfWidth] = unchecked((sbyte)(amplitude * Math.Sin(distance / (-waveLength * 3.1415926) + phase)));
                }
            }

            phase += speed;
        }
    }

    /// <summary>
    /// WaveFx::draw: each pixel of each quarter from the source at the point the frame's offset
    /// moves it to, clamped to the region. An odd last row or column is not drawn, as in ScummVM.
    /// </summary>
    public override Surface555 Draw(Surface555 source)
    {
        // the clamp is to the region; a source clipped smaller (an effect off the edge of the view)
        // is clamped to that too, where ScummVM would read past it
        int maxX = Math.Min(Region.Width, source.Width) - 1;
        int maxY = Math.Min(Region.Height, source.Height) - 1;
        if (maxX < 0 || maxY < 0 || _frameCount <= 0)
        {
            return Surface;
        }

        var ampls = _ampls[_frame];
        for (int y = 0; y < _halfHeight; y++)
        {
            var top = Surface.Row(y);
            var bottom = Surface.Row(_halfHeight + y);
            for (int x = 0; x < _halfWidth; x++)
            {
                int amount = ampls[x + _halfWidth * y];

                // top left, top right, bottom left, bottom right
                top[x] = source[Math.Clamp(x + amount, 0, maxX), Math.Clamp(y + amount, 0, maxY)];
                top[_halfWidth + x] = source[Math.Clamp(x + amount + _halfWidth, 0, maxX), Math.Clamp(y + amount, 0, maxY)];
                bottom[x] = source[Math.Clamp(x + amount, 0, maxX), Math.Clamp(y + amount + _halfHeight, 0, maxY)];
                bottom[_halfWidth + x] = source[Math.Clamp(x + amount + _halfWidth, 0, maxX), Math.Clamp(y + amount + _halfHeight, 0, maxY)];
            }
        }

        return Surface;
    }

    /// <summary>WaveFx::update: the next frame, round and round.</summary>
    public override void Update()
    {
        if (_frameCount > 0)
        {
            _frame = (_frame + 1) % _frameCount;
        }
    }
}
