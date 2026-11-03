using Gue.Audio;
using Gue.Core.Hosting;
using Gue.ZVision.Graphics;
using Gue.ZVision.Sound;
using Gue.ZVision.Text;

namespace Gue.ZVision.Scripting.Effects;

/// <summary>
/// MusicNodeBASE (<c>scripting/effects/music_effect.cpp</c>): a sound whose volume the attenuate
/// and crossfade actions change and whose direction a pan track follows. The script's volume
/// (0 to 100) goes through the game's volume curve, and with QSound on, the sound's direction
/// sets its balance and takes a little off it from behind.
/// </summary>
internal abstract class MusicEffectBase(ZVisionEngine engine, uint key) : ScriptingEffect(engine, key, ScriptingEffectType.Audio)
{
    private float _azimuth;
    private byte _directionality = 255;

    public byte Volume { get; protected set; }

    /// <summary>-127 (left) to 127 (right).</summary>
    public sbyte Balance { get; protected set; }

    /// <summary>The volume the mixer was last given, after the curve and the direction.</summary>
    public byte VolumeOut { get; private set; }

    public abstract void SetVolume(int volume);

    public abstract void SetFade(int time, int target);

    /// <summary>setBalance: overrides the direction.</summary>
    public virtual void SetBalance(sbyte balance)
    {
        Balance = balance;
        _azimuth = 0;
        _directionality = 255;
        UpdateMixer();
    }

    /// <summary>setDirection: overrides the balance; only with QSound on.</summary>
    public void SetDirection(float azimuthDegrees, byte magnitude = 255)
    {
        if (ScriptManager.GetStateValue(StateKey.Qsound) >= 1)
        {
            _azimuth = azimuthDegrees;
            _directionality = magnitude;
            Balance = (sbyte)((int)(127 * Angle.Sine(_azimuth)) * _directionality / 255);
        }
        else
        {
            SetBalance(0);
        }

        UpdateMixer();
    }

    protected void UpdateMixer()
    {
        VolumeOut = ScriptManager.GetStateValue(StateKey.Qsound) >= 1
            ? Engine.VolumeManager.Convert(Volume, _azimuth, _directionality)
            : Engine.VolumeManager.Convert(Volume);
        OutputMixer();
    }

    protected abstract void OutputMixer();
}

/// <summary>
/// MusicNode: a sound file played once or looped on its own mixer channel. Its key is 1 while
/// it plays and 2 once it is removed; a file that gives nothing to play never sets it to 1 and
/// stops on its first cycle. Fades move the volume a step each cycle.
/// </summary>
internal class MusicEffect : MusicEffectBase
{
    private readonly AudioChannel? _channel;
    private readonly ushort _sub;
    private bool _fade;
    private byte _fadeStartVol;
    private byte _fadeEndVol;
    private uint _fadeTime;
    private uint _fadeElapsed;

    public MusicEffect(ZVisionEngine engine, uint key, string fileName, bool loop, int volume)
        : base(engine, key)
    {
        FileName = fileName;
        Loop = loop;
        Volume = (byte)volume;
        _fadeStartVol = Volume;

        // ScummVM reads a .wav file name as a WAV file; neither game's scripts name one
        var stream = ZorkRaw.Open(engine, fileName, loop);
        if (stream is not null)
        {
            // played at the script's volume until the mixer is updated just below, as in ScummVM
            _channel = new AudioChannel(engine.Mixer.SampleRate);
            _channel.Play(stream, Volume);
            engine.Mixer.Add(_channel);
            if (Key != StateKey.NotSet)
            {
                ScriptManager.SetStateValue(Key, 1);
            }

            // the .sub file beside a sound gives its subtitles, which follow the sound themselves
            string subName = SubtitleManager.SubtitleFileName(fileName);
            if (engine.Files.Exists(subName))
            {
                _sub = engine.SubtitleManager.Create(subName, _channel);
            }

            UpdateMixer();
        }
    }

    public string FileName { get; }

    public bool Loop { get; }

    /// <summary>Whether the file gave something to play.</summary>
    public bool IsLoaded => _channel is not null;

    /// <summary>The mixer channel, for tests.</summary>
    internal AudioChannel? Channel => _channel;

    public override bool Process(uint deltaTimeInMillis)
    {
        if (_channel is not { IsPlaying: true })
        {
            return Stop();
        }

        if (_fade)
        {
            byte newVolume;
            _fadeElapsed += deltaTimeInMillis;
            if (_fadeTime == 0 || _fadeElapsed >= _fadeTime)
            {
                newVolume = _fadeEndVol;
                _fade = false;
            }
            else if (_fadeEndVol > _fadeStartVol)
            {
                newVolume = (byte)(_fadeStartVol + _fadeElapsed * (uint)(_fadeEndVol - _fadeStartVol) / _fadeTime);
            }
            else
            {
                newVolume = (byte)(_fadeStartVol - _fadeElapsed * (uint)(_fadeStartVol - _fadeEndVol) / _fadeTime);
            }

            if (Volume != newVolume)
            {
                SetVolume(newVolume);
            }
        }

        return false;
    }

    public override void SetVolume(int volume)
    {
        if (_channel is not null)
        {
            Volume = (byte)volume;
            UpdateMixer();
        }
    }

    public override void SetFade(int time, int target)
    {
        _fadeStartVol = Volume;
        _fadeEndVol = (byte)target;
        _fadeElapsed = 0;
        _fadeTime = time <= 0 ? 0 : (uint)time;
        _fade = true;
    }

    protected override void OutputMixer()
    {
        if (_channel is not null)
        {
            _channel.Balance = Balance;
            _channel.Volume = VolumeOut;
        }
    }

    public override void Dispose()
    {
        if (_channel is not null)
        {
            _channel.Stop();
            Engine.Mixer.Remove(_channel);
        }

        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        if (_sub != 0)
        {
            Engine.SubtitleManager.Destroy(_sub);
        }

        base.Dispose();
    }
}

/// <summary>SyncSoundNode (<c>syncsound_effect.cpp</c>): a sound at full volume that ends when the animation it goes with does.</summary>
internal sealed class SyncSoundEffect(ZVisionEngine engine, uint key, string fileName, int syncTo)
    : MusicEffect(engine, key, fileName, false, AudioChannel.MaxVolume)
{
    public override bool Process(uint deltaTimeInMillis)
        => ScriptManager.GetSideFX((uint)syncTo) is null ? Stop() : base.Process(deltaTimeInMillis);
}

/// <summary>
/// MusicMidiNode: a note held on a free MIDI channel (Nemesis's flute and piano puzzles, tj4e,
/// ve6f and vr), its key 1 while it lasts. With no channel free the note is not played.
/// </summary>
internal sealed class MusicMidiEffect : MusicEffectBase
{
    private readonly int _channel;

    public MusicMidiEffect(ZVisionEngine engine, uint key, int program, int note, int volume)
        : base(engine, key)
    {
        Program = (byte)program;
        Note = (byte)note;
        Volume = (byte)volume;
        _channel = engine.MidiManager.GetFreeChannel();
        if (_channel >= 0)
        {
            UpdateMixer();
            engine.MidiManager.SetProgram(_channel, Program);
            engine.MidiManager.NoteOn(_channel, Note, Volume);
        }

        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 1);
        }
    }

    public byte Program { get; }

    public byte Note { get; }

    /// <summary>The MIDI channel holding the note, or -1.</summary>
    public int Channel => _channel;

    public override void SetVolume(int volume)
    {
        if (_channel >= 0)
        {
            Volume = (byte)volume;
            UpdateMixer();
        }
    }

    public override void SetFade(int time, int target)
    {
    }

    protected override void OutputMixer()
    {
        // ScummVM would assert on a balance set for a note that found no channel
        if (_channel >= 0)
        {
            Engine.MidiManager.SetBalance(_channel, Balance);
            Engine.MidiManager.SetPan(_channel, 0);
            Engine.MidiManager.SetVolume(_channel, VolumeOut);
        }
    }

    public override void Dispose()
    {
        if (_channel >= 0)
        {
            Engine.MidiManager.NoteOff(_channel);
        }

        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        base.Dispose();
    }
}

/// <summary>
/// PanTrackNode: points the sound in a slot at a place in the panorama, so it moves round the
/// player as the view turns. Its key is 1 while it lasts and 2 once removed.
/// </summary>
internal sealed class PanTrackEffect : ScriptingEffect
{
    private readonly bool _resetMixerOnDelete;

    public PanTrackEffect(ZVisionEngine engine, uint key, uint slot, int pos, int mag, bool resetMixerOnDelete, bool staticScreen)
        : base(engine, key, ScriptingEffectType.PanTrack)
    {
        Slot = slot;
        Position = (short)pos;
        Magnitude = (byte)mag;
        StaticScreen = staticScreen;
        _resetMixerOnDelete = resetMixerOnDelete;
        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 1);
        }

        // the sound is pointed at once
        Process(0);
    }

    public uint Slot { get; }

    public short Position { get; }

    public byte Magnitude { get; }

    public bool StaticScreen { get; }

    public override bool Process(uint deltaTimeInMillis)
    {
        if (ScriptManager.GetSideFX(Slot) is MusicEffectBase { Type: ScriptingEffectType.Audio } music
            && ScriptManager.GetStateValue(Key) != 0)
        {
            float sourcePos = 0, viewPos = 0;
            if (!StaticScreen)
            {
                // the original scripts: the sound's place in a panorama against the view's
                if (Engine.RenderManager.RenderTable.State == RenderState.Panorama)
                {
                    int width = (short)Engine.RenderManager.BackgroundWidth;
                    if (width != 0)
                    {
                        sourcePos = 360 * Position / width;
                        viewPos = 360 * ScriptManager.GetStateValue(StateKey.ViewPos) / width;
                    }
                    else
                    {
                        Engine.Log.Warning("zvision.sound", "Encountered zero background width whilst processing PanTrackNode in panoramic mode!");
                    }
                }
            }
            else
            {
                // ScummVM's own scripts give the angle itself
                sourcePos = Position;
            }

            // the source's place relative to the player, clockwise from straight ahead
            music.SetDirection(sourcePos - viewPos, Magnitude);
        }

        return false;
    }

    public override void Dispose()
    {
        if (ScriptManager.GetSideFX(Slot) is MusicEffectBase { Type: ScriptingEffectType.Audio } music && _resetMixerOnDelete)
        {
            music.SetBalance(0);
        }

        if (Key != StateKey.NotSet)
        {
            ScriptManager.SetStateValue(Key, 2);
        }

        base.Dispose();
    }
}
