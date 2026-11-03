namespace Gue.ZVision.Graphics;

/// <summary>How the view is drawn: RenderTable::RenderState.</summary>
internal enum RenderState
{
    Panorama,
    Tilt,
    Flat,
}

/// <summary>
/// The warp that turns a strip of a flat panorama (or a tilt) into a view through a cylinder,
/// port of ScummVM's <c>RenderTable</c> (<c>zvision/graphics/render_table.cpp</c>): for each pixel
/// of the working window, where in the strip it comes from, computed for one quarter and mirrored.
/// High quality interpolates between the four pixels around that point; low quality takes the
/// nearest.
/// </summary>
internal sealed class RenderTable
{
    private readonly int _numColumns;
    private readonly int _numRows;
    private readonly int _halfRows;
    private readonly int _halfColumns;
    private readonly float _halfWidth;
    private readonly float _halfHeight;
    private readonly FilterPixel[] _internalBuffer;
    private bool _highQuality;

    public RenderTable(int numColumns, int numRows)
    {
        _numColumns = numColumns;
        _numRows = numRows;
        _internalBuffer = new FilterPixel[numRows * numColumns];
        _halfRows = (numRows - 1) / 2;
        _halfColumns = (numColumns - 1) / 2;
        _halfWidth = numColumns / 2.0f - 0.5f;
        _halfHeight = numRows / 2.0f - 0.5f;
    }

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

    /// <summary>How far from the top and bottom of a tilt image the view centre may go.</summary>
    public float TiltGap { get; private set; }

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

    /// <summary>getAngle: the view's field of view in degrees, 1 when flat.</summary>
    public float Angle => State switch
    {
        RenderState.Tilt => RadiansToDegrees(TiltFoV),
        RenderState.Panorama => RadiansToDegrees(PanoramaFoV),
        _ => 1.0f,
    };

    /// <summary>getLinscale.</summary>
    public float Linscale => State switch
    {
        RenderState.Tilt => TiltScale,
        RenderState.Panorama => PanoramaScale,
        _ => 1.0f,
    };

    public void SetPanoramaFoV(float fov) => PanoramaFoV = DegreesToRadians(fov);

    public void SetPanoramaScale(float scale) => PanoramaScale = scale;

    public void SetTiltFoV(float fov) => TiltFoV = DegreesToRadians(fov);

    public void SetTiltScale(float scale) => TiltScale = scale;

    /// <summary>convertWarpedCoordToFlatCoord: where a point of the working window comes from in the unwarped strip.</summary>
    public (int X, int Y) ConvertWarpedCoordToFlatCoord(int x, int y)
    {
        if (x >= _numColumns || y >= _numRows || x < 0 || y < 0)
        {
            return (Math.Clamp(x, 0, _numColumns), Math.Clamp(y, 0, _numRows));
        }

        ref readonly var pixel = ref _internalBuffer[y * _numColumns + x];
        return (x + (pixel.XDir ? pixel.SrcRight : pixel.SrcLeft), y + (pixel.YDir ? pixel.SrcBottom : pixel.SrcTop));
    }

    /// <summary>mutateImage: the warped view of <paramref name="source"/>, both the working window's size.</summary>
    public void MutateImage(Surface555 destination, Surface555 source, bool highQuality)
    {
        if (highQuality != _highQuality)
        {
            _highQuality = highQuality;
            GenerateRenderTable();
        }

        var src = source.Data;
        var dst = destination.Data;
        int destOffset = destination.Offset;
        if (_highQuality)
        {
            // bilinear interpolation
            for (int y = 0; y < source.Height; ++y)
            {
                int sourceOffset = y * _numColumns;
                for (int x = 0; x < source.Width; ++x)
                {
                    ref readonly var p = ref _internalBuffer[sourceOffset + x];
                    int yt = source.Offset + (y + p.SrcTop) * source.Pitch;
                    int yb = source.Offset + (y + p.SrcBottom) * source.Pitch;
                    int xl = x + p.SrcLeft;
                    int xr = x + p.SrcRight;
                    ushort tl = src[yt + xl], tr = src[yt + xr], bl = src[yb + xl], br = src[yb + xr];
                    uint low = (uint)(p.FTL * (tl & 0x001F) + p.FTR * (tr & 0x001F) + p.FBL * (bl & 0x001F) + p.FBR * (br & 0x001F));
                    uint mid = (uint)(p.FTL * (tl & 0x03E0) + p.FTR * (tr & 0x03E0) + p.FBL * (bl & 0x03E0) + p.FBR * (br & 0x03E0));
                    uint high = (uint)(p.FTL * (tl & 0x7C00) + p.FTR * (tr & 0x7C00) + p.FBL * (bl & 0x7C00) + p.FBR * (br & 0x7C00));
                    dst[destOffset + x] = (ushort)(low | (mid & 0x03E0) | (high & 0x7C00));
                }

                destOffset += destination.Pitch;
            }
        }
        else
        {
            // nearest neighbour
            for (int y = 0; y < source.Height; ++y)
            {
                int sourceOffset = y * _numColumns;
                for (int x = 0; x < source.Width; ++x)
                {
                    ref readonly var p = ref _internalBuffer[sourceOffset + x];
                    int srcX = x + (p.XDir ? p.SrcRight : p.SrcLeft);
                    int srcY = y + (p.YDir ? p.SrcBottom : p.SrcTop);
                    dst[destOffset + x] = src[source.Offset + srcY * source.Pitch + srcX];
                }

                destOffset += destination.Pitch;
            }
        }
    }

    public void GenerateRenderTable()
    {
        switch (State)
        {
            case RenderState.Panorama:
                GenerateLookupTable(tilt: false);
                break;
            case RenderState.Tilt:
                GenerateLookupTable(tilt: true);
                break;
        }
    }

    private void GenerateLookupTable(bool tilt)
    {
        float cosAlpha = 0, polarCoordInCylinderCoords = 0, cylinderRadius;

        // polarCoord runs in the direction the camera turns, halfPolarSize from the axis to the
        // outermost pixel that way; alpha is the angle from the view axis to the pixel's centre
        void OuterLoop(int polarCoord, float halfPolarSize, float scale)
        {
            float alpha = MathF.Atan((polarCoord - halfPolarSize) / cylinderRadius);

            // the arc length on the cylinder, scaled by the linear scale
            polarCoordInCylinderCoords = (cylinderRadius * scale * alpha) + halfPolarSize;
            cosAlpha = MathF.Cos(alpha);
        }

        // the pixel and its three mirror images: the warp is symmetrical about both axes
        void InnerLoop(int polarCoord, int linearCoord, float halfLinearSize, bool polarIsX, int indexTL, int indexBL, int indexTR, int indexBR)
        {
            float linearCoordInCylinderCoords = halfLinearSize + ((linearCoord - halfLinearSize) * cosAlpha);
            float linearOffset = linearCoordInCylinderCoords - linearCoord;
            float polarOffset = polarCoordInCylinderCoords - polarCoord;
            var pixel = polarIsX ? new FilterPixel(polarOffset, linearOffset, _highQuality) : new FilterPixel(linearOffset, polarOffset, _highQuality);
            _internalBuffer[indexTL] = pixel;
            _internalBuffer[indexBL] = pixel.FlipV();
            _internalBuffer[indexTR] = pixel.FlipH();
            _internalBuffer[indexBR] = pixel.FlipV().FlipH();
        }

        if (tilt)
        {
            cylinderRadius = (_halfWidth + 0.5f) / MathF.Tan(TiltFoV);
            TiltGap = cylinderRadius * MathF.Atan2(_halfHeight / cylinderRadius, 1.0f) * TiltScale;
            for (int y = 0; y <= _halfRows; ++y)
            {
                OuterLoop(y, _halfHeight, TiltScale);
                int columnIndexTL = y * _numColumns;
                int columnIndexBL = (_numRows - (y + 1)) * _numColumns;
                int columnIndexTR = columnIndexTL + (_numColumns - 1);
                int columnIndexBR = columnIndexBL + (_numColumns - 1);
                for (int x = 0; x <= _halfColumns; ++x)
                {
                    InnerLoop(y, x, _halfWidth, polarIsX: false, columnIndexTL + x, columnIndexBL + x, columnIndexTR - x, columnIndexBR - x);
                }
            }
        }
        else
        {
            cylinderRadius = (_halfHeight + 0.5f) / MathF.Tan(PanoramaFoV);
            for (int x = 0; x <= _halfColumns; ++x)
            {
                int columnIndexL = x;
                int columnIndexR = (_numColumns - 1) - x;
                int rowIndexT = 0;
                int rowIndexB = _numColumns * (_numRows - 1);
                OuterLoop(x, _halfWidth, PanoramaScale);
                for (int y = 0; y <= _halfRows; ++y)
                {
                    InnerLoop(x, y, _halfHeight, polarIsX: true, rowIndexT + columnIndexL, rowIndexB + columnIndexL, rowIndexT + columnIndexR, rowIndexB + columnIndexR);
                    rowIndexT += _numColumns;
                    rowIndexB -= _numColumns;
                }
            }
        }
    }

    /// <summary>Math::deg2rad, ScummVM's degrees to radians in float.</summary>
    internal static float DegreesToRadians(float degrees) => degrees * (float)0.0174532925199433;

    /// <summary>Math::rad2deg.</summary>
    internal static float RadiansToDegrees(float radians) => radians * (float)57.2957795130823;

    /// <summary>
    /// FilterPixel: the offsets to the four strip pixels around a window pixel, and either the
    /// bilinear weights or which of them is nearest.
    /// </summary>
    private readonly struct FilterPixel
    {
        public FilterPixel(float x, float y, bool highQuality)
        {
            SrcLeft = (short)MathF.Floor(x);
            SrcRight = (short)MathF.Ceiling(x);
            SrcTop = (short)MathF.Floor(y);
            SrcBottom = (short)MathF.Ceiling(y);
            if (highQuality)
            {
                float fx = x - SrcLeft;
                float fy = y - SrcTop;
                FTL = (1 - fx) * (1 - fy);
                FTR = fx * (1 - fy);
                FBL = (1 - fx) * fy;
                FBR = fx * fy;
            }
            else
            {
                XDir = x - SrcLeft > 0.5f;
                YDir = y - SrcTop > 0.5f;
            }
        }

        public short SrcLeft { get; init; }

        public short SrcRight { get; init; }

        public short SrcTop { get; init; }

        public short SrcBottom { get; init; }

        /// <summary>Nearest is to the right (false: left).</summary>
        public bool XDir { get; init; }

        /// <summary>Nearest is below (false: above).</summary>
        public bool YDir { get; init; }

        public float FTL { get; init; }

        public float FTR { get; init; }

        public float FBL { get; init; }

        public float FBR { get; init; }

        public FilterPixel FlipH() => this with { SrcLeft = (short)-SrcLeft, SrcRight = (short)-SrcRight };

        public FilterPixel FlipV() => this with { SrcTop = (short)-SrcTop, SrcBottom = (short)-SrcBottom };
    }
}
