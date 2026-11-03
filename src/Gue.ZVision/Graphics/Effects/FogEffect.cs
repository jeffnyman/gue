using Gue.ZVision.Scripting;

namespace Gue.ZVision.Graphics.Effects;

/// <summary>
/// Drifting coloured gas (Nemesis's mixing chamber in the tt5e gas puzzle), port of ScummVM's
/// <c>FogFx</c> (<c>zvision/graphics/effects/fog.cpp</c>). A cloud image scrolls sideways through
/// the pixels of the mask's effect map, its blue channel used as a 0 to 31 intensity that picks a
/// colour, black up to the fog's colour, which is added to the picture. The colour eases a step a
/// update towards the one the scripts set in the EF9 R, G and B keys, the scroll moves by the EF9
/// speed key, and each cloud pixel's intensity pulses up and down by one an update.
/// </summary>
internal sealed class FogEffect : GraphicsEffect
{
    private readonly List<EffectMapUnit> _map;
    private readonly Surface555 _fog;
    private readonly bool[] _mp;
    private readonly ushort[] _colorMap = new ushort[32];
    private byte _r;
    private byte _g;
    private byte _b;
    private int _pos;

    /// <summary>
    /// The FogFx constructor: the cloud image (cloud.tga when the one named is not there), every
    /// pixel of it starting on the way up, and every colour black.
    /// </summary>
    public FogEffect(ZVisionEngine engine, uint key, ZRect region, bool ported, List<EffectMapUnit> map, string clouds)
        : base(engine, key, region, ported)
    {
        _map = map;
        var fileName = Engine.Files.Exists(clouds) ? clouds : "cloud.tga";

        // a missing image leaves ScummVM's surface empty
        _fog = Engine.RenderManager.ReadImageToSurface(fileName) ?? new Surface555(0, 0);
        _mp = new bool[_fog.Width * _fog.Height];
        Array.Fill(_mp, true);
    }

    /// <summary>The cloud image as it is now, its intensities pulsing.</summary>
    public Surface555 Clouds => _fog;

    /// <summary>How far the clouds have scrolled.</summary>
    public int Position => _pos;

    /// <summary>The fog's colour now, each component 0 to 31.</summary>
    public (byte R, byte G, byte B) Color => (_r, _g, _b);

    /// <summary>
    /// FogFx::draw: for each pixel in the map, the colour the cloud's intensity there picks, added
    /// to the picture's in 8-bit components capped at 255 ("not 100% equivalent, but looks nice
    /// and not buggy", says ScummVM).
    /// </summary>
    public override Surface555 Draw(Surface555 source)
    {
        Surface.CopyFrom(source);
        if (_map.Count == 0)
        {
            return Surface;
        }

        int it = 0;
        int cnt = 0;
        for (int j = 0; j < Surface.Height; j++)
        {
            var lineBuf = Surface.Row(j);
            for (int i = 0; i < Surface.Width; i++)
            {
                if (_map[it].InEffect)
                {
                    var (sr, sg, sb) = Surface555.ToRgb(lineBuf[i]);

                    // a cloud image smaller than the region (ScummVM reads past it) gives no fog
                    // there, and a scroll gone negative (a negative speed) wraps round
                    ushort fogColor = 0;
                    if (_fog.Width > 0 && j < _fog.Height)
                    {
                        int x = (i + _pos) % _fog.Width;
                        fogColor = _fog[x < 0 ? x + _fog.Width : x, j];
                    }

                    var (dr, dg, db) = Surface555.ToRgb(_colorMap[fogColor & 0x1F]);
                    int fr = Math.Min(dr + sr, 255);
                    int fg = Math.Min(dg + sg, 255);
                    int fb = Math.Min(db + sb, 255);
                    lineBuf[i] = Surface555.FromRgb(fr, fg, fb);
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

    /// <summary>
    /// FogFx::update: the clouds scroll on by the speed key; the colour moves a step towards the
    /// keys' (each clipped to 0 to 31) and, when it does, the 32 shades are made again; and each
    /// cloud pixel's intensity goes on up to 31 or down to 0, turning round there.
    /// </summary>
    public override void Update()
    {
        var scripts = Engine.ScriptManager;
        if (_fog.Width > 0)
        {
            _pos += scripts.GetStateValue(StateKey.Ef9Speed);
            _pos %= _fog.Width;
        }

        // read into uint8 first, then clipped: a key of 256 is 0, as in ScummVM
        byte dr = (byte)Math.Clamp((int)unchecked((byte)scripts.GetStateValue(StateKey.Ef9R)), 0, 31);
        byte dg = (byte)Math.Clamp((int)unchecked((byte)scripts.GetStateValue(StateKey.Ef9G)), 0, 31);
        byte db = (byte)Math.Clamp((int)unchecked((byte)scripts.GetStateValue(StateKey.Ef9B)), 0, 31);

        if (dr != _r || dg != _g || db != _b)
        {
            _r = Step(_r, dr);
            _g = Step(_g, dg);
            _b = Step(_b, db);

            _colorMap[31] = Surface555.FromRgb(_r << 3, _g << 3, _b << 3);
            for (int i = 0; i < 31; i++)
            {
                float perc = (float)(i / 31.0);
                byte cr = (byte)(_r * perc);
                byte cg = (byte)(_g * perc);
                byte cb = (byte)(_b * perc);
                _colorMap[i] = Surface555.FromRgb(cr << 3, cg << 3, cb << 3);
            }
        }

        for (int j = 0; j < _fog.Height; j++)
        {
            var pix = _fog.Row(j);
            for (int i = 0; i < _fog.Width; i++)
            {
                int index = j * _fog.Width + i;
                if (_mp[index])
                {
                    if ((pix[i] & 0x1F) == 0x1F)
                    {
                        pix[i]--;
                        _mp[index] = false;
                    }
                    else
                    {
                        pix[i]++;
                    }
                }
                else
                {
                    if ((pix[i] & 0x1F) == 0)
                    {
                        pix[i]++;
                        _mp[index] = true;
                    }
                    else
                    {
                        pix[i]--;
                    }
                }
            }
        }
    }

    private static byte Step(byte current, byte target) => current > target ? (byte)(current - 1) : current < target ? (byte)(current + 1) : current;
}
