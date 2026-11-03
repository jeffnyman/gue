namespace Gue.ZVision.Graphics.Effects;

/// <summary>
/// A light that brightens and dims part of a region (Nemesis's lamps and candles), port of
/// ScummVM's <c>LightFx</c> (<c>zvision/graphics/effects/light.cpp</c>). The pixels in its effect
/// map, those near the colour of one point of the background, go up or down by the same amount in
/// each component, a step a time between the limits the map leaves room for.
/// </summary>
internal sealed class LightEffect : GraphicsEffect
{
    private readonly List<EffectMapUnit>? _map;
    private readonly int _minD;
    private readonly int _maxD;
    private bool _up = true;
    private int _pos;

    /// <summary>
    /// The LightFx constructor: the limits are the map's, but no further than
    /// <paramref name="delta"/> either way.
    /// </summary>
    public LightEffect(ZVisionEngine engine, uint key, ZRect region, bool ported, List<EffectMapUnit>? map, sbyte delta, sbyte minD = -127, sbyte maxD = 127)
        : base(engine, key, region, ported)
    {
        _map = map;
        Delta = delta;

        // the limits are int8 in ScummVM: -(-128) does not fit and wraps back
        _minD = minD;
        if (_minD < -delta)
        {
            _minD = unchecked((sbyte)-delta);
        }

        _maxD = maxD;
        if (_maxD > delta)
        {
            _maxD = delta;
        }
    }

    /// <summary>How far the light goes either way, as the script gave it (ScummVM keeps but does not use it).</summary>
    public int Delta { get; }

    /// <summary>Whether it has a map: not when its point was off the background, and then it draws nothing.</summary>
    public bool HasMap => _map is not null;

    /// <summary>How far the light is now: added to (or, below zero, taken from) each component of the map's pixels.</summary>
    public int Position => _pos;

    /// <summary>
    /// LightFx::draw: the source with the step added to the map's pixels as one 16-bit number,
    /// grey in RGB 555 (or taken away when the light is dimming), with no clamping: a component
    /// that overflows carries into the next, as it does in ScummVM.
    /// </summary>
    public override Surface555 Draw(Surface555 source)
    {
        Surface.CopyFrom(source);
        if (_map is null || _map.Count == 0)
        {
            // ScummVM would read a null map here; a light whose point was off the background draws nothing
            return Surface;
        }

        int cc = ((_pos < 0 ? -_pos : _pos) & 0x1F) << 3;
        ushort dcolor = Surface555.FromRgb(cc, cc, cc);

        int it = 0;
        int cnt = 0;
        for (int j = 0; j < Surface.Height; j++)
        {
            var lineBuf = Surface.Row(j);
            for (int i = 0; i < Surface.Width; i++)
            {
                if (_map[it].InEffect)
                {
                    lineBuf[i] = _pos < 0 ? unchecked((ushort)(lineBuf[i] - dcolor)) : unchecked((ushort)(lineBuf[i] + dcolor));
                }

                cnt++;
                if (cnt >= _map[it].Count)
                {
                    it++;
                    cnt = 0;
                }

                if (it == _map.Count)
                {
                    break;
                }
            }

            if (it == _map.Count)
            {
                break;
            }
        }

        return Surface;
    }

    /// <summary>LightFx::update: a step up or down, turning round at the limits.</summary>
    public override void Update()
    {
        if (_up)
        {
            _pos++;
        }
        else
        {
            _pos--;
        }

        if (_pos <= _minD)
        {
            _up = !_up;
            _pos = _minD;
        }
        else if (_pos >= _maxD)
        {
            _up = !_up;
            _pos = _maxD;
        }
    }
}
