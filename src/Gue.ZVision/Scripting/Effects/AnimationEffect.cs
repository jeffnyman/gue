using Gue.ZVision.Graphics;
using Gue.ZVision.Video;

namespace Gue.ZVision.Scripting.Effects;

/// <summary>
/// An animation drawn onto the background, port of ScummVM's <c>AnimationEffect</c>
/// (<c>animation_effect.cpp</c>). The play nodes the actions add are played in turn, each from
/// its start to its stop frame as many times as it loops (0 for ever), its slot 1 while it plays
/// and 2 when it ends. AVI animations have no pictures until stage Z5.
/// </summary>
internal sealed class AnimationEffect : ScriptingEffect
{
    private readonly List<PlayNode> _playList = [];
    private readonly int _mask;
    private readonly bool _disposeAfterUse;
    private readonly VideoDecoder _animation;
    private readonly int _frmDelayOverride;

    public AnimationEffect(ZVisionEngine engine, uint controlKey, string fileName, int mask, int frameRate, bool disposeAfterUse = true)
        : base(engine, controlKey, ScriptingEffectType.Anim)
    {
        FileName = fileName;
        _mask = mask;
        _disposeAfterUse = disposeAfterUse;
        _animation = engine.LoadAnimation(fileName);
        if (frameRate > 0)
        {
            // WORKAROUND: no more than 66 ms a frame (15 frames a second at the least)
            _frmDelayOverride = Math.Min((int)(1000.0 / frameRate), 66);
        }
    }

    public string FileName { get; }

    public override bool Process(uint deltaTimeInMillis)
    {
        var renderManager = Engine.RenderManager;
        bool isPanorama = renderManager.RenderTable.State == RenderState.Panorama;
        short velocity = (short)(Engine.MouseVelocity + Engine.KeyboardVelocity);

        // the option not to animate while a panorama turns
        if (ScriptManager.GetStateValue(StateKey.NoTurnAnim) == 1 && isPanorama && velocity != 0)
        {
            return false;
        }

        if (_playList.Count == 0)
        {
            return false;
        }

        var nod = _playList[0];
        if (nod.CurFrame == -1)
        {
            // the node is just beginning playback
            nod.CurFrame = nod.Start;
            _animation.Start();
            _animation.SeekToFrame(nod.Start);
            _animation.SetEndFrame(nod.Stop);

            // the first frame is drawn at once
            nod.Delay = (int)deltaTimeInMillis;
            if (nod.Slot != 0)
            {
                ScriptManager.SetStateValue((uint)nod.Slot, 1);
            }
        }
        else if (_animation.EndOfVideo)
        {
            // the end of the node: loop, or finish
            nod.Loop--;
            if (nod.Loop == 0)
            {
                if (nod.Slot >= 0)
                {
                    ScriptManager.SetStateValue((uint)nod.Slot, 2);
                }

                _playList.RemoveAt(0);
                return _disposeAfterUse;
            }

            nod.CurFrame = nod.Start;
            _animation.SeekToFrame(nod.Start);
        }

        bool needsUpdate = false;
        if (_frmDelayOverride == 0)
        {
            needsUpdate = _animation.NeedsUpdate;
        }
        else
        {
            nod.Delay -= (int)deltaTimeInMillis;
            if (nod.Delay <= 0)
            {
                nod.Delay += _frmDelayOverride;
                needsUpdate = true;
            }
        }

        if (needsUpdate && _animation.DecodeNextFrame() is { } frame)
        {
            int dstw = isPanorama ? nod.Pos.Height : nod.Pos.Width;
            int dsth = isPanorama ? nod.Pos.Width : nod.Pos.Height;

            // scaled down to fit its frame, never up (which would distort Nemesis's cz1e visor or
            // aa10 planet), except when it is exactly half the size (Nemesis's alchemists)
            if (frame.Width > dstw || frame.Height > dsth || (frame.Width == dstw / 2 && frame.Height == dsth / 2))
            {
                if (nod.Scaled is null || nod.Scaled.Width != dstw || nod.Scaled.Height != dsth)
                {
                    nod.Scaled = new Surface555(dstw, dsth);
                }

                RenderManager.ScaleBuffer(frame, nod.Scaled);
                frame = nod.Scaled;
            }

            if (isPanorama)
            {
                renderManager.BlitSurfaceToBkg(RenderManager.TransposeSurface(frame), nod.Pos.Left, nod.Pos.Top, _mask);
            }
            else
            {
                renderManager.BlitSurfaceToBkg(frame, nod.Pos.Left, nod.Pos.Top, _mask);
            }
        }

        return false;
    }

    public void AddPlayNode(int slot, int x, int y, int x2, int y2, int startFrame, int endFrame, int loops = 1)
    {
        // CLIP, which gives 0 for an animation with no frames
        int last = _animation.FrameCount - 1;
        int stop = endFrame < 0 ? 0 : endFrame > last ? last : endFrame;
        _playList.Add(new PlayNode
        {
            Loop = loops,
            Pos = new ZRect(x, y, x2 + 1, y2 + 1),
            Start = startFrame,
            Stop = stop,
            Slot = slot,
            CurFrame = -1,
        });
    }

    public override bool Stop()
    {
        if (_playList.Count > 0)
        {
            ScriptManager.SetStateValue((uint)_playList[0].Slot, 2);
        }

        _playList.Clear();

        // not removed: it may be played again
        return false;
    }

    public override void Dispose()
    {
        _animation.Close();
        ScriptManager.SetStateValue(Key, 2);
        if (_playList.Count > 0)
        {
            ScriptManager.SetStateValue((uint)_playList[0].Slot, 2);
        }

        _playList.Clear();
        base.Dispose();
    }

    private sealed class PlayNode
    {
        public ZRect Pos { get; init; }

        public int Slot { get; init; }

        public int Start { get; init; }

        public int Stop { get; init; }

        public int Loop { get; set; }

        public int CurFrame { get; set; }

        public int Delay { get; set; }

        public Surface555? Scaled { get; set; }
    }
}
