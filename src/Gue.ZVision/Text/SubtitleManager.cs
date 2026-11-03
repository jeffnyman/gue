using Gue.Audio;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.ZVision.Common;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;

namespace Gue.ZVision.Text;

/// <summary>
/// Subtitle (<c>text/subtitle_manager.cpp</c>): lines of text, each shown between a start and a
/// stop count, from a <c>.sub</c> file (a rectangle, the file of lines and their counts), or a
/// single message. The counts are milliseconds for sounds and frames for videos.
/// </summary>
internal class Subtitle
{
    private readonly List<Line> _lines = [];

    /// <summary>A scripted subtitle, from its <c>.sub</c> file.</summary>
    public Subtitle(ZVisionEngine engine, string subName)
    {
        var textOffset = engine.SubtitleManager.TextOffset;
        using var subFile = engine.Files.OpenFile(subName);
        if (subFile is null)
        {
            engine.Log.Warning("zvision.text", $"Failed to open subtitle {subName}");
            ToDelete = true;
            return;
        }

        var data = new byte[subFile.Length];
        subFile.ReadExactly(data);
        var reader = new ScriptReader(data);
        while (!reader.Eos)
        {
            string str = reader.ReadLine();
            if (str.EndsWith('~'))
            {
                str = str[..^1];
            }

            if (GameFiles.MatchString(str, "*Initialization*"))
            {
                // not used
            }
            else if (GameFiles.MatchString(str, "*Rectangle*"))
            {
                // the original's rectangles are in the working window; here in the text area
                if (AfterColon(str) is { } values && CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    TextArea = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3)).Translate(textOffset.X, textOffset.Y);
                }
            }
            else if (GameFiles.MatchString(str, "*TextFile*"))
            {
                if (AfterColon(str) is { } values && CFormat.Scan(values, "%63s") is { Count: 1 } name)
                {
                    using var txtFile = engine.Files.OpenFile(name.String(0));
                    if (txtFile is not null)
                    {
                        var text = new byte[txtFile.Length];
                        txtFile.ReadExactly(text);
                        foreach (string line in StringManager.ReadWideLines(text))
                        {
                            _lines.Add(new Line(-1, -1, engine.Description.Language == "ru" ? StringManager.FixPseudo1251(line) : line));
                        }
                    }
                }
            }
            else if (AfterColon(str) is { } values && CFormat.Scan(values, "(%d,%d)=%d") is { Count: 3 } timing)
            {
                // ScummVM lets the line number be one past the last line, and writes past its array
                int sb = timing.Int(2);
                if (sb >= 0 && sb < _lines.Count)
                {
                    _lines[sb] = _lines[sb] with { Start = timing.Int(0), Stop = timing.Int(1) };
                }
            }
        }
    }

    /// <summary>A message, shown until it is destroyed.</summary>
    public Subtitle(string str, ZRect textArea)
    {
        TextArea = textArea;
        _lines.Add(new Line(-1, 0, str));
    }

    public ZRect TextArea { get; }

    /// <summary>The line on show, or -1.</summary>
    public short LineId { get; private set; } = -1;

    /// <summary>The milliseconds before it goes, or -1 for none.</summary>
    public short Timer { get; set; } = -1;

    public bool ToDelete { get; set; }

    public IReadOnlyList<Line> Lines => _lines;

    /// <summary>update: the first line from the current one on whose span holds the count; true when it changed.</summary>
    public bool Update(int count)
    {
        int j = -1;
        for (int i = LineId >= 0 ? LineId : 0; i < _lines.Count; i++)
        {
            if (count >= _lines[i].Start && count <= _lines[i].Stop)
            {
                j = i;
                break;
            }
        }

        if (j == -1)
        {
            if (LineId != -1)
            {
                LineId = -1;
                Redraw = true;
            }
        }
        else if (j != LineId && _lines[j].Text.Length > 0)
        {
            LineId = (short)j;
            Redraw = true;
        }

        return Redraw;
    }

    public bool Redraw { get; set; }

    /// <summary>process: the countdown; true when the subtitle is to go.</summary>
    public virtual bool Process(int deltaTime)
    {
        if (Timer != -1)
        {
            Timer = (short)(Timer - deltaTime);
            if (Timer <= 0)
            {
                ToDelete = true;
            }
        }

        return ToDelete;
    }

    /// <summary>selfUpdate: true when the subtitle wants drawing again.</summary>
    public virtual bool SelfUpdate() => false;

    /// <summary>The part after the first colon, as sscanf's "%*[^:]:" skips to it; null when there is none or nothing before it.</summary>
    private static string? AfterColon(string str)
    {
        int colon = str.IndexOf(':');
        return colon > 0 ? str[(colon + 1)..] : null;
    }

    public readonly record struct Line(int Start, int Stop, string Text);
}

/// <summary>AutomaticSubtitle: a sound's subtitles, which follow its playing time in tenths of a second while the subtitles setting is on.</summary>
internal sealed class AutomaticSubtitle : Subtitle
{
    private readonly ZVisionEngine _engine;
    private readonly AudioChannel _channel;

    public AutomaticSubtitle(ZVisionEngine engine, string subName, AudioChannel channel)
        : base(engine, subName)
    {
        _engine = engine;
        _channel = channel;
    }

    public override bool SelfUpdate()
    {
        if (_channel.IsPlaying && _engine.ScriptManager.GetStateValue(StateKey.Subtitles) == 1)
        {
            return Update((int)(_channel.Elapsed.TotalMilliseconds / 100));
        }

        ToDelete = true;
        return false;
    }

    public override bool Process(int deltaTime)
    {
        base.Process(deltaTime);
        if (!_channel.IsPlaying)
        {
            ToDelete = true;
        }

        return ToDelete;
    }
}

/// <summary>
/// Port of ScummVM's <c>SubtitleManager</c>: the subtitles and messages, of which the one most
/// recently created is drawn in the text area below the working window, and the game's
/// questions and messages that wait for the player.
/// </summary>
internal sealed class SubtitleManager(ZVisionEngine engine, ScreenLayout layout)
{
    private readonly Dictionary<ushort, Subtitle> _subsList = [];
    private readonly FocusList<ushort> _subsFocus = [];
    private readonly ZRect _textArea = ZRect.FromSize(layout.TextArea.Width, layout.TextArea.Height);
    private bool _redraw;
    private ushort _subId;

    /// <summary>Where the working window's origin is in the text area.</summary>
    public (int X, int Y) TextOffset { get; } = (layout.WorkingArea.Left - layout.TextArea.Left, layout.WorkingArea.Top - layout.TextArea.Top);

    /// <summary>The subtitles beside a sound or video: its name with "sub" for the last three letters.</summary>
    public static string SubtitleFileName(string fileName) => fileName.Length >= 3 ? fileName[..^3] + "sub" : fileName;

    /// <summary>The subtitles there are, by id.</summary>
    public IReadOnlyDictionary<ushort, Subtitle> Subtitles => _subsList;

    /// <summary>The text of the subtitle on show, or null; for tests.</summary>
    public string? ShownText
    {
        get
        {
            if (_subsFocus.Count == 0 || !_subsList.TryGetValue(_subsFocus.Front, out var sub) || sub.LineId < 0)
            {
                return null;
            }

            return sub.Lines[sub.LineId].Text;
        }
    }

    /// <summary>process: the automatic subtitles follow their sounds, the countdowns run, and the latest subtitle is drawn again if anything changed.</summary>
    public void Process(int deltaTime)
    {
        foreach (var (id, sub) in _subsList.ToList())
        {
            if (sub.SelfUpdate())
            {
                _redraw = true;
            }

            if (sub.Process(deltaTime))
            {
                _subsFocus.Remove(id);
                _subsList.Remove(id);
                _redraw = true;
            }
        }

        if (_subsList.Count == 0 && _subId != 0)
        {
            _subId = 0;
            _subsFocus.Clear();
        }

        if (_redraw)
        {
            engine.RenderManager.ClearTextSurface();
            if (_subsFocus.Count > 0)
            {
                var sub = _subsList[_subsFocus.Front];
                if (sub.LineId >= 0)
                {
                    var textSurface = new Surface555(sub.TextArea.Width, sub.TextArea.Height);
                    textSurface.Fill(RenderManager.TransparentColor);
                    engine.TextRenderer.DrawTextWithWordWrapping(sub.Lines[sub.LineId].Text, textSurface);
                    engine.RenderManager.BlitSurfaceToText(textSurface, sub.TextArea.Left, sub.TextArea.Top, -1);
                    sub.Redraw = false;
                }
            }

            _redraw = false;
        }
    }

    /// <summary>update: the subtitle's count (milliseconds, or a video's frame), and the line for it.</summary>
    public void Update(int count, ushort subId)
    {
        if (_subsList.TryGetValue(subId, out var sub) && sub.Update(count))
        {
            _redraw = true;
        }
    }

    /// <summary>create: a video's subtitles from their file.</summary>
    public ushort Create(string subName) => Add(new Subtitle(engine, subName));

    /// <summary>create: a sound's subtitles, which follow it themselves.</summary>
    public ushort Create(string subName, AudioChannel channel) => Add(new AutomaticSubtitle(engine, subName, channel));

    /// <summary>create: a message filling the text area.</summary>
    public ushort CreateMessage(string str) => Add(new Subtitle(str, _textArea));

    /// <summary>destroy: the subtitle goes on the next cycle.</summary>
    public void Destroy(ushort id)
    {
        if (_subsList.TryGetValue(id, out var sub))
        {
            sub.ToDelete = true;
        }
    }

    /// <summary>destroy: the subtitle goes after the delay.</summary>
    public void Destroy(ushort id, short delay)
    {
        if (_subsList.TryGetValue(id, out var sub))
        {
            sub.Timer = delay;
        }
    }

    /// <summary>timedMessage: a message shown for the time, while the game goes on.</summary>
    public void TimedMessage(string str, ushort milliseconds)
    {
        ushort msgId = CreateMessage(str);
        Update(0, msgId);
        Process(0);
        Destroy(msgId, (short)milliseconds);
    }

    /// <summary>showDebugMsg: the cheats' messages, as a timed message.</summary>
    public void ShowDebugMessage(string message, short delay = 3000)
    {
        ushort msgId = CreateMessage(message);
        Update(0, msgId);
        Process(0);
        Destroy(msgId, delay);
    }

    /// <summary>
    /// askQuestion: the question shown with the game stopped until the player answers it with a
    /// key: yes in the game's language (Y; J in German, S in Spanish, O in French Grand
    /// Inquisitor, F4 in French Nemesis, where any other key is no) or N. Quitting answers with
    /// <paramref name="safeDefault"/>.
    /// </summary>
    public async ValueTask<bool> AskQuestionAsync(string str, bool safeDefault = false)
    {
        ushort msgId = CreateMessage(str);
        Update(0, msgId);
        Process(0);
        engine.RenderManager.RenderSceneToScreen();
        engine.PresentScreen();
        engine.StopClock();
        int result = 0;
        while (result == 0)
        {
            while (engine.TryDequeueEvent(out var e))
            {
                if (ZVisionEngine.IsQuitKey(e))
                {
                    engine.Quit();
                    return safeDefault;
                }

                if (e.Type == InputEventType.KeyDown)
                {
                    result = AnswerKey(e.Key);
                }
            }

            if (engine.ShouldQuit)
            {
                return safeDefault;
            }

            engine.RenderManager.RenderSceneToScreen();
            engine.PresentScreen();
            await engine.Scheduler.Delay(TimeSpan.FromMilliseconds(66));
        }

        Destroy(msgId);
        engine.StartClock();
        return result == 2;
    }

    /// <summary>
    /// delayedMessage: the message shown with the game stopped for the time. ScummVM's Space,
    /// Enter and Escape only end that pass over the events, so the message stays its full time.
    /// </summary>
    public async ValueTask DelayedMessageAsync(string str, ushort milliseconds)
    {
        ushort msgId = CreateMessage(str);
        Update(0, msgId);
        Process(0);
        engine.RenderManager.RenderSceneToScreen();
        engine.PresentScreen();
        engine.StopClock();

        uint stopTime = engine.Millis + milliseconds;
        while (engine.Millis < stopTime && !engine.ShouldQuit)
        {
            while (engine.TryDequeueEvent(out var e))
            {
                if (e.Type == InputEventType.KeyDown && e.Key is Key.Space or Key.Return or Key.Escape)
                {
                    break;
                }

                if (ZVisionEngine.IsQuitKey(e))
                {
                    engine.Quit();
                }
            }

            engine.RenderManager.RenderSceneToScreen();
            engine.PresentScreen();
            await engine.Scheduler.Delay(TimeSpan.FromMilliseconds(33));
        }

        Destroy(msgId);
        engine.StartClock();
    }

    private int AnswerKey(Key key)
    {
        string language = engine.Description.Language;
        bool frenchNemesis = language == "fr" && engine.GameId == ZVisionGameId.Nemesis;
        return key switch
        {
            Key.Y when language is "en" or "ru" => 2,
            Key.J when language == "de" => 2,
            Key.S when language == "es" => 2,
            Key.O when language == "fr" && engine.GameId == ZVisionGameId.GrandInquisitor => 2,
            Key.F4 when frenchNemesis => 2,
            Key.N => 1,
            _ when frenchNemesis && key is not (Key.Y or Key.J or Key.S or Key.O) => 1,
            _ => 0,
        };
    }

    private ushort Add(Subtitle subtitle)
    {
        _subId++;
        _subsList[_subId] = subtitle;
        _subsFocus.Set(_subId);
        return _subId;
    }
}
