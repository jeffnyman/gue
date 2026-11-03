using Gue.ZVision.Graphics;

namespace Gue.ZVision.Scripting.Effects;

/// <summary>
/// The view breathing in and out, port of ScummVM's <c>DistortNode</c>
/// (<c>distort_effect.cpp</c>): only Nemesis's "treatment" in the Sanitarium (aj30). The
/// panorama or tilt's field of view and linear scale swing between their start and end values
/// and back, faster for a higher speed; they are put back as they were when it ends. Its key is 1
/// while it lasts.
/// </summary>
internal sealed class DistortEffect : ScriptingEffect
{
    private readonly float _angle;
    private readonly float _linScale;
    private readonly float _startAngle;
    private readonly float _startLineScale;
    private readonly float _diffAngle;
    private readonly float _diffLinScale;
    private readonly float _frmSpeed;
    private readonly int _frames;
    private bool _incr = true;
    private float _curFrame = 1.0f;

    public DistortEffect(ZVisionEngine engine, uint key, int speed, float startAngle, float endAngle, float startLineScale, float endLineScale)
        : base(engine, key, ScriptingEffectType.Distort)
    {
        var table = engine.RenderManager.RenderTable;
        _angle = table.Angle;
        _linScale = table.Linscale;
        Speed = (short)speed;
        _startAngle = startAngle;
        _startLineScale = startLineScale;
        _diffAngle = endAngle - startAngle;
        _diffLinScale = endLineScale - startLineScale;
        _frmSpeed = (float)(Speed / 15.0);
        _frames = (int)Math.Ceiling((5.0 - _frmSpeed * 2.0) / _frmSpeed);
        if (_frames <= 0)
        {
            _frames = 1;
        }

        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 1);
        }
    }

    public short Speed { get; }

    public override bool Process(uint deltaTimeInMillis)
    {
        float updTime = (float)(deltaTimeInMillis / (1000.0 / 60.0));
        _curFrame += _incr ? updTime : -updTime;
        if (_curFrame < 1.0f)
        {
            _curFrame = 1.0f;
            _incr = true;
        }
        else if (_curFrame > _frames)
        {
            _curFrame = _frames;
            _incr = false;
        }

        float diff = (float)((1.0 / (5.0 - (_curFrame * _frmSpeed))) / (5.0 - _frmSpeed));
        SetParams(_startAngle + diff * _diffAngle, _startLineScale + diff * _diffLinScale);
        return false;
    }

    public override void Dispose()
    {
        SetParams(_angle, _linScale);
        base.Dispose();
    }

    private void SetParams(float angle, float linScale)
    {
        var table = Engine.RenderManager.RenderTable;
        switch (table.State)
        {
            case RenderState.Panorama:
                table.SetPanoramaFoV(angle);
                table.SetPanoramaScale(linScale);
                break;
            case RenderState.Tilt:
                table.SetTiltFoV(angle);
                table.SetTiltScale(linScale);
                break;
            default:
                return;
        }

        table.GenerateRenderTable();
        Engine.RenderManager.MarkDirty();
    }
}
