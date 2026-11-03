using Gue.Core.Input;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Text;
using Gue.ZVision.Video;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// A line of text the player types or picks, port of ScummVM's <c>InputControl</c>
/// (<c>input_control.cpp</c>): the save and restore screens' slot names. On the save screen the
/// slot clicked takes the typing, with a blinking cursor animation after the text, while the
/// game's keys are off; on the restore screen (read only) a named slot is picked with a click or
/// Enter. Tab moves to the next slot. The text is drawn onto the background in the styles the
/// string_init and chooser_init_string lines name from the game's strings.
/// </summary>
internal sealed class InputControl : Control
{
    private readonly TextStyleState _stringInit = new();
    private readonly TextStyleState _stringChooserInit = new();
    private readonly ZRect _textRectangle;
    private readonly uint _nextTabstop;
    private readonly int _maxTxtWidth;
    private readonly VideoDecoder? _animation;
    private Surface555? _background;
    private bool _focused;
    private bool _textChanged;
    private bool _enterPressed;
    private int _txtWidth;

    public InputControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Input)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "rectangle"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _textRectangle = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "aux_hotspot"))
            {
                // read and not used
            }
            else if (GameFiles.MatchString(param, "string_init"))
            {
                if (CFormat.Scan(values, "%u") is { Count: 1 } number)
                {
                    _stringInit.ReadAllStyles(engine.StringManager.GetTextLine((int)number.UInt(0)));
                }
            }
            else if (GameFiles.MatchString(param, "chooser_init_string"))
            {
                if (CFormat.Scan(values, "%u") is { Count: 1 } number)
                {
                    _stringChooserInit.ReadAllStyles(engine.StringManager.GetTextLine((int)number.UInt(0)));
                }
            }
            else if (GameFiles.MatchString(param, "next_tabstop"))
            {
                if (CFormat.Scan(values, "%u") is { Count: 1 } next)
                {
                    _nextTabstop = next.UInt(0);
                }
            }
            else if (GameFiles.MatchString(param, "cursor_dimensions") || GameFiles.MatchString(param, "cursor_animation_frames"))
            {
                // the animation file's own size and frame count are used
            }
            else if (GameFiles.MatchString(param, "cursor_animation"))
            {
                if (CFormat.Scan(values, "%24s %*u") is { Count: 1 } name)
                {
                    _animation = engine.LoadAnimation(name.String(0));
                    _animation.Start();
                }
            }
            else if (GameFiles.MatchString(param, "focus"))
            {
                _focused = true;
                ScriptManager.SetFocusControlKey(Key);
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
        }

        _maxTxtWidth = _textRectangle.Width - (_animation?.Width ?? 0);
    }

    /// <summary>The restore screen's: the text is picked, not typed.</summary>
    public bool ReadOnly { get; set; }

    public string Text { get; private set; } = string.Empty;

    /// <summary>Where the text is, in the background image.</summary>
    public ZRect TextRectangle => _textRectangle;

    public bool Focused => _focused;

    public void SetText(string text)
    {
        Text = text;
        _textChanged = true;
    }

    /// <summary>enterPress: whether Enter (or a click on the restore screen) picked the text since last asked.</summary>
    public bool EnterPress()
    {
        if (_enterPressed)
        {
            _enterPressed = false;
            return true;
        }

        return false;
    }

    /// <summary>focus: typing goes here, and the game's keys are off while it does.</summary>
    public override void Focus()
    {
        if (!ReadOnly)
        {
            Engine.GameKeymapEnabled = false;
        }

        _focused = true;
        _textChanged = true;
    }

    public override void Unfocus()
    {
        if (!ReadOnly)
        {
            Engine.GameKeymapEnabled = true;
        }

        _focused = false;
        _textChanged = true;
    }

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled)
        {
            return false;
        }

        if (_textRectangle.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y))
        {
            if (!ReadOnly)
            {
                ScriptManager.FocusControl(Key);
                SetVenus();
            }
            else if (Text.Length > 0)
            {
                SetVenus();
                _enterPressed = true;
            }
        }

        return false;
    }

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled)
        {
            return false;
        }

        if (_textRectangle.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y))
        {
            if (!ReadOnly)
            {
                Engine.CursorManager.ChangeCursor(CursorIndex.Active);
                return true;
            }

            if (Text.Length > 0)
            {
                Engine.CursorManager.ChangeCursor(CursorIndex.Active);
                ScriptManager.FocusControl(Key);
                return true;
            }
        }

        return false;
    }

    /// <summary>onKeyDown: Backspace, Enter, Tab to the next control, and the printable characters.</summary>
    public override bool OnKeyDown(InputEvent keyState)
    {
        if (IsDisabled || !_focused)
        {
            return false;
        }

        if (keyState.Key == Gue.Core.Input.Key.Backspace)
        {
            if (!ReadOnly)
            {
                Text = Text.Length > 0 ? Text[..^1] : Text;
                _textChanged = true;
            }
        }
        else if (keyState.Key == Gue.Core.Input.Key.Return)
        {
            _enterPressed = true;
        }
        else if (keyState.Key == Gue.Core.Input.Key.Tab)
        {
            Unfocus();
            ScriptManager.FocusControl(_nextTabstop);
            return true;
        }
        else if (!ReadOnly && keyState.Ascii is >= (char)32 and <= (char)126)
        {
            Text += keyState.Ascii;
            _textChanged = true;
        }

        return false;
    }

    /// <summary>process: the text drawn again when it changed (a character that runs past the box is taken off again), and the cursor animation after it.</summary>
    public override bool Process(uint deltaTimeInMillis)
    {
        if (IsDisabled)
        {
            return false;
        }

        _background ??= Engine.RenderManager.GetBkgRect(_textRectangle);
        if (_textChanged && _background is not null)
        {
            var txt = _background.Clone();
            int oldTxtWidth = _txtWidth;
            _txtWidth = Engine.TextRenderer.DrawText(Text, !ReadOnly || !_focused ? _stringInit : _stringChooserInit, txt);
            if (ReadOnly || _txtWidth <= _maxTxtWidth)
            {
                Engine.RenderManager.BlitSurfaceToBkg(txt, _textRectangle.Left, _textRectangle.Top);
            }
            else
            {
                // the last character made it too long
                Text = Text.Length > 0 ? Text[..^1] : Text;
                _txtWidth = oldTxtWidth;
            }
        }

        if (_animation is not null && !ReadOnly && _focused)
        {
            if (_animation.EndOfVideo)
            {
                _animation.Rewind();
            }

            if (_animation.NeedsUpdate && _animation.DecodeNextFrame() is { } frame)
            {
                int xx = _textRectangle.Left + _txtWidth;
                if (xx >= _textRectangle.Left + (_textRectangle.Width - _animation.Width))
                {
                    xx = _textRectangle.Left + _textRectangle.Width - _animation.Width;
                }

                Engine.RenderManager.BlitSurfaceToBkg(frame, xx, _textRectangle.Top);
            }
        }

        _textChanged = false;
        return false;
    }

    public override void Dispose()
    {
        Unfocus();
        _animation?.Close();
        base.Dispose();
    }
}
