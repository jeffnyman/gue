using Gue.ZVision.Graphics;

namespace Gue.ZVision.Text;

/// <summary>
/// Port of ScummVM's <c>TextRenderer</c> (<c>text/text.cpp</c>): a line of text in a style, and
/// text with style tags wrapped into a rectangle, each line justified as the tags say.
/// </summary>
internal sealed class TextRenderer(ZVisionEngine engine)
{
    public static void DrawTextWithJustification(string text, StyledTtfFont font, ushort color, Surface555 dest, int lineY, TextJustification justify)
    {
        var align = justify switch
        {
            TextJustification.Center => TextAlign.Center,
            TextJustification.Right => TextAlign.Right,
            _ => TextAlign.Left,
        };
        font.DrawString(dest, text, 0, lineY, dest.Width, color, align);
    }

    /// <summary>drawText: one line, tags not read, in the state's style; its width.</summary>
    public int DrawText(string text, TextStyleState state, Surface555 dest)
    {
        var font = new StyledTtfFont(engine);
        state.UpdateFontWithTextState(font);
        DrawTextWithJustification(text, font, state.TextColor, dest, 0, state.Justification);
        return font.GetStringWidth(text);
    }

    /// <summary>
    /// drawTextWithWordWrapping: the text, its tags applied as they come, broken into lines at the
    /// spaces before a word that would not fit, and drawn onto the surface with black left out
    /// (or drawn as it is, black frame and all, when <paramref name="blackFrame"/>). A statebox tag
    /// makes room for the value it names, which ScummVM does not draw.
    /// </summary>
    public void DrawTextWithWordWrapping(string text, Surface555 dest, bool blackFrame = false)
    {
        var textSurfaces = new List<(Surface555 Surface, short X, short Y, int LineNumber)>();
        var lineWidths = new List<uint>();
        var lineJustifications = new List<TextJustification>();

        var currentState = new TextStyleState();
        var font = new StyledTtfFont(engine);
        currentState.UpdateFontWithTextState(font);

        // not a sentence as such: the words so far that go in one piece in one style
        string currentSentence = string.Empty;
        string currentWord = string.Empty;
        int sentenceWidth = 0;
        int wordWidth = 0;
        int lineWidth = 0;
        int lineHeight = font.FontHeight;
        int currentLineNumber = 0;
        uint numSpaces = 0;
        int spaceWidth = 0;
        short sentenceX = 0;
        short sentenceY = 0;

        void NewLine()
        {
            lineWidths.Add((uint)(lineWidth + sentenceWidth - (int)(numSpaces * (uint)spaceWidth)));
            currentSentence = string.Empty;
            sentenceWidth = 0;
            sentenceX = 0;
            sentenceY = (short)(sentenceY + lineHeight);
            lineHeight = font.FontHeight;
            lineWidth = 0;
            ++currentLineNumber;
            lineJustifications.Add(currentState.Justification);
        }

        int i = 0;
        int stringlen = text.Length;
        while (i < stringlen)
        {
            if (text[i] == '<')
            {
                // a tag: the word so far goes into the sentence
                currentSentence += currentWord;
                sentenceWidth += wordWidth;
                currentWord = string.Empty;
                wordWidth = 0;

                int startTextPosition = i;
                while (i < stringlen && text[i] != '>')
                {
                    ++i;
                }

                int endTextPosition = i;
                ushort textColor = currentState.TextColor;
                var stateChanges = TextChange.None;
                if (endTextPosition - startTextPosition - 1 > 0)
                {
                    stateChanges = currentState.ParseStyle(text[(startTextPosition + 1)..], endTextPosition - startTextPosition - 1);
                }

                if ((stateChanges & (TextChange.FontType | TextChange.FontStyle)) != 0)
                {
                    // the sentence so far in the style before the tag
                    if (currentSentence.Length > 0)
                    {
                        textSurfaces.Add((font.RenderSolidText(currentSentence, textColor), sentenceX, sentenceY, currentLineNumber));
                        lineWidth += sentenceWidth;
                        sentenceX = (short)(sentenceX + sentenceWidth);
                        currentSentence = string.Empty;
                        sentenceWidth = 0;
                    }

                    currentState.UpdateFontWithTextState(font);
                    lineHeight = Math.Max(lineHeight, font.FontHeight);
                    spaceWidth = font.GetCharWidth(' ');
                }

                if ((stateChanges & TextChange.Newline) != 0)
                {
                    if (currentSentence.Length > 0)
                    {
                        textSurfaces.Add((font.RenderSolidText(currentSentence, textColor), sentenceX, sentenceY, currentLineNumber));
                    }

                    NewLine();
                }

                if ((stateChanges & TextChange.HasStateBox) != 0)
                {
                    string temp = engine.ScriptManager.GetStateValue((uint)currentState.StateBox).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    wordWidth += font.GetStringWidth(temp);

                    // a value that runs over starts a new line
                    if (lineWidth + sentenceWidth + wordWidth > dest.Width)
                    {
                        textSurfaces.Add((font.RenderSolidText(currentSentence, textColor), sentenceX, sentenceY, currentLineNumber));
                        NewLine();
                    }
                }
            }
            else
            {
                currentWord += text[i];
                wordWidth += font.GetCharWidth(text[i]);
                if (text[i] == ' ')
                {
                    // the first space puts the word into the sentence
                    if (currentWord.Length > 0)
                    {
                        currentSentence += currentWord;
                        sentenceWidth += wordWidth;
                        currentWord = string.Empty;
                        wordWidth = 0;
                    }

                    // the spaces at the end of a line do not count towards its width
                    ++numSpaces;
                }
                else
                {
                    // a word that runs over: the sentence before it ends the line
                    if (lineWidth + sentenceWidth + wordWidth > dest.Width)
                    {
                        if (currentSentence.Length > 0)
                        {
                            textSurfaces.Add((font.RenderSolidText(currentSentence, currentState.TextColor), sentenceX, sentenceY, currentLineNumber));
                        }

                        NewLine();
                    }

                    numSpaces = 0;
                }
            }

            i++;
        }

        if (currentWord.Length > 0 || currentSentence.Length > 0)
        {
            currentSentence += currentWord;
            sentenceWidth += wordWidth;
            textSurfaces.Add((font.RenderSolidText(currentSentence, currentState.TextColor), sentenceX, sentenceY, currentLineNumber));
        }

        lineWidths.Add((uint)(lineWidth + sentenceWidth));
        lineJustifications.Add(currentState.Justification);

        foreach (var (surface, x, y, lineNumber) in textSurfaces)
        {
            // the unsigned sums of ScummVM's arithmetic, for a line wider than the surface
            short xpos = x;
            switch (lineJustifications[lineNumber])
            {
                case TextJustification.Center:
                    xpos = unchecked((short)((uint)xpos + (uint)(dest.Width - (int)lineWidths[lineNumber]) / 2));
                    break;
                case TextJustification.Right:
                    xpos = unchecked((short)((uint)xpos + (uint)(dest.Width - (int)lineWidths[lineNumber])));
                    break;
            }

            if (blackFrame)
            {
                RenderManager.BlitSurfaceToSurface(surface, ZRect.Empty, dest, xpos, y);
            }
            else
            {
                RenderManager.BlitSurfaceToSurface(surface, ZRect.Empty, dest, xpos, y, 0);
            }
        }
    }
}
