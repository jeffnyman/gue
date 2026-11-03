using Gue.ZVision.Files;
using Gue.ZVision.Text;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// The save and restore screens' slots, port of ScummVM's <c>SaveControl</c>
/// (<c>save_control.cpp</c>): each savebox ties a save slot to an input control, which shows the
/// slot's save name. Enter on the save screen saves there (asking first over a save, and saying
/// so after) and goes back; on the restore screen it restores.
/// </summary>
internal sealed class SaveControl : Control
{
    private readonly List<SaveElement> _inputs = [];
    private readonly bool _saveControl;

    public SaveControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Save)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "savebox"))
            {
                if (CFormat.Scan(values, "%d %d") is { Count: 2 } box)
                {
                    _inputs.Add(new SaveElement(box.Int(0), (uint)box.Int(1)));
                }
            }
            else if (GameFiles.MatchString(param, "control_type"))
            {
                _saveControl = values.Contains("save", StringComparison.Ordinal);
            }
        }

        foreach (var element in _inputs)
        {
            if (ScriptManager.GetControl(element.InputKey) is InputControl input)
            {
                input.ReadOnly = !_saveControl;
                using var save = engine.SaveManager.GetSlotFile(element.SaveId);
                if (save is not null && engine.SaveManager.ReadSaveGameHeader(save) is { } header)
                {
                    input.SetText(header.SaveName);
                    element.Exist = true;
                }
            }
        }
    }

    /// <summary>Whether this is the save screen's control rather than the restore screen's.</summary>
    public bool IsSave => _saveControl;

    public override bool Process(uint deltaTimeInMillis) => throw new InvalidOperationException("The save control waits on frames: use ProcessAsync.");

    public override async ValueTask<bool> ProcessAsync(uint deltaTimeInMillis)
    {
        foreach (var element in _inputs)
        {
            if (ScriptManager.GetControl(element.InputKey) is InputControl input && input.EnterPress())
            {
                var strings = Engine.StringManager;
                var subtitles = Engine.SubtitleManager;
                if (_saveControl)
                {
                    if (input.Text.Length > 0)
                    {
                        bool toSave = !element.Exist || await subtitles.AskQuestionAsync(strings.GetTextLine(StringManager.SaveExist));
                        if (toSave)
                        {
                            Engine.SaveManager.SaveGame(element.SaveId, input.Text, useSaveBuffer: true);
                            await subtitles.DelayedMessageAsync(strings.GetTextLine(StringManager.Saved), 2000);
                            ScriptManager.ChangeLocation(ScriptManager.LastMenuLocation);
                        }
                    }
                    else
                    {
                        subtitles.TimedMessage(strings.GetTextLine(StringManager.SaveEmpty), 2000);
                    }
                }
                else
                {
                    await Engine.SaveManager.LoadGameAsync(element.SaveId);
                    return true;
                }

                break;
            }
        }

        return false;
    }

    private sealed class SaveElement(int saveId, uint inputKey)
    {
        public int SaveId { get; } = saveId;

        public uint InputKey { get; } = inputKey;

        public bool Exist { get; set; }
    }
}
