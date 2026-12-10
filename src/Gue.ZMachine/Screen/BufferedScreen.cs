namespace Gue.ZMachine.Screen;

/// <summary>
/// A fixed grid of cells as the screen model's frontend: the model
/// wraps and pages for it, and whatever is showing it paints the grid.
/// </summary>
/// <remarks>
/// Every method changes the <see cref="ScreenBuffer"/> under a lock and
/// asks for a repaint, and a frontend that draws on a thread of its own
/// reads the buffer under the same lock. Nothing here waits. The [MORE]
/// prompt, the pause the standard asks for, puts the prompt up and asks
/// the frontend to keep the screen as it is (<c>pause</c>), and the
/// interpreter prints on: the frontend shows each kept page in turn,
/// each until a key, before the next key reaches the game, so the player
/// sees every page as if the game had stopped at it.
///
/// What differs between one frontend and another is the size of a
/// character in [zm 8.8.1] units, what the screen can do, and the two
/// colors it starts in, so those are given rather than decided here. A
/// frontend that also has to answer to something of its own inherits
/// from this and says so.
/// </remarks>
internal class BufferedScreen : IScreen
{
    private readonly Action _repaint;
    private readonly Action _pause;
    private readonly TextAttributes _blank;

    // the colors the lower window's text was last printed in, which typing is echoed in
    private TextAttributes _typed;

    /// <param name="width">The grid's width in characters.</param>
    /// <param name="height">Its height in characters.</param>
    /// <param name="cursorStartsAtBottom">
    /// Whether the lower window's cursor begins at the foot of the
    /// screen rather than the top, as a console's does.
    /// </param>
    /// <param name="repaint">Asks the frontend to draw again.</param>
    /// <param name="pause">
    /// [zm 8.4.1] Keeps the screen as it is, with a [MORE] prompt on it,
    /// to be shown until a key takes it down.
    /// </param>
    /// <param name="fontWidth">
    /// [zm 8.8.1] How many units wide a character is.
    /// </param>
    /// <param name="fontHeight">How many units tall it is.</param>
    /// <param name="capabilities">What this screen can do.</param>
    /// <param name="foreground">The color text starts in.</param>
    /// <param name="background">The color behind it.</param>
    public BufferedScreen(
        int width,
        int height,
        bool cursorStartsAtBottom,
        Action repaint,
        Action pause,
        int fontWidth,
        int fontHeight,
        ScreenCapabilities capabilities,
        ScreenColor foreground = ScreenColor.White,
        ScreenColor background = ScreenColor.Black)
    {
        ArgumentNullException.ThrowIfNull(repaint);
        ArgumentNullException.ThrowIfNull(pause);

        _repaint = repaint;
        _pause = pause;
        FontWidth = fontWidth;
        FontHeight = fontHeight;
        Capabilities = capabilities;
        DefaultForeground = foreground;
        DefaultBackground = background;
        _blank = new TextAttributes(TextStyle.Roman, foreground, background, TextAttributes.NormalFont);
        Buffer = new ScreenBuffer(width, height, _blank, cursorStartsAtBottom);
        _typed = _blank;
    }

    /// <summary>The grid, to be read under <see cref="Sync"/>.</summary>
    public ScreenBuffer Buffer { get; }

    /// <summary>The lock the buffer is read and written under.</summary>
    public object Sync { get; } = new();

    /// <summary>
    /// What to do with the lower window's text as the game prints it, for
    /// a frontend that tells a screen reader what was printed. A line the
    /// game ends arrives as a newline, and one the width of the window
    /// ended as a space, since the words either side were printed as one
    /// line. The upper window, the status line, and the player's own
    /// typing never arrive. Called on the machine's thread.
    /// </summary>
    public Action<string>? Prose { get; set; }

    /// <summary>
    /// [zm 8.8.6] The pictures the game has drawn and where they went,
    /// to be read under <see cref="Sync"/>. Empty for a game that draws
    /// none, and for every game before Version 6.
    /// </summary>
    public IReadOnlyList<PicturePlacement> Pictures { get; private set; } = [];

    public int Width => Buffer.Width;

    public int Height => Buffer.Height;

    public Cell this[int row, int column] => Buffer[row, column];

    /// <summary>
    /// The cursor for input: in the upper window while the game reads
    /// there, as Bureaucracy's form does, and otherwise in the lower.
    /// </summary>
    public (int Row, int Column)? Cursor =>
        Buffer.CursorVisible ? Buffer.InputCursor : null;

    /// <summary>
    /// The buffer is always up to date, since the interpreter writes
    /// its cells directly.
    /// </summary>
    public virtual void Repaint()
    {
    }

    /// <summary>
    /// [zm 8.8.1] How many units wide a character is. A Version 6
    /// screen is measured in units and the unit is the interpreter's to
    /// choose, so this is the frontend's answer rather than a fixed
    /// one: a screen of pixels says how many pixels a character takes,
    /// and a screen of characters says whatever shape suits the games.
    /// </summary>
    public int FontWidth { get; }

    public int FontHeight { get; }

    public ScreenCapabilities Capabilities { get; }

    public ScreenColor DefaultForeground { get; }

    public ScreenColor DefaultBackground { get; }

    /// <summary>
    /// [zm 3.8.5.4.1] Anything but a control code; what the font has
    /// and a box for the rest is the frontend's affair.
    /// </summary>
    public virtual bool CanPrint(char character) => !char.IsControl(character);

    public void Print(string text, TextAttributes attributes)
    {
        lock (Sync)
        {
            Buffer.Print(text, attributes);
            _typed = _blank with { Foreground = attributes.Foreground, Background = attributes.Background };
        }

        Prose?.Invoke(text);
        _repaint();
    }

    public void NewLine()
    {
        lock (Sync)
        {
            Buffer.NewLine();
        }

        Prose?.Invoke("\n");
        _repaint();
    }

    public void WrapLine()
    {
        lock (Sync)
        {
            Buffer.WrapLine();
        }

        Prose?.Invoke(" ");
        _repaint();
    }

    public void SwallowedSpace(TextAttributes attributes)
    {
        // Nothing is drawn, so nothing is repainted. The space is kept
        // only so that the text can be laid out again at a width where
        // it would have been visible.
        lock (Sync)
        {
            Buffer.Swallow(attributes);
        }
    }

    public void EraseLowerWindow(ScreenColor background)
    {
        lock (Sync)
        {
            Buffer.EraseLower(_blank with { Background = background });
        }

        _repaint();
    }

    public void EraseToEndOfLine(ScreenColor background)
    {
        lock (Sync)
        {
            Buffer.EraseToEndOfLine(_blank with { Background = background });
        }

        _repaint();
    }

    /// <summary>Whether [MORE] is on the screen, while the frontend keeps the page.</summary>
    public bool IsShowingMore { get; private set; }

    /// <summary>
    /// [zm 8.4.1] Shows [MORE] at the cursor, has the frontend keep the
    /// page, and takes the prompt away again.
    /// </summary>
    public void MorePrompt()
    {
        int column;
        lock (Sync)
        {
            column = Buffer.CursorColumn;
            Buffer.Print("[MORE]", _blank with { Style = TextStyle.ReverseVideo });
        }

        _repaint();
        IsShowingMore = true;
        try
        {
            _pause();
        }
        finally
        {
            IsShowingMore = false;
        }

        lock (Sync)
        {
            for (var i = 0; i < 6; i++)
            {
                Buffer.Backspace();
            }

            while (Buffer.CursorColumn > column)
            {
                Buffer.Backspace();
            }
        }

        _repaint();
    }

    /// <summary>
    /// [zm 8.8.3.2.6] Shows [MORE] at a cell of a version 6 window, has the frontend keep the page,
    /// and puts back what was there. The cells are set where they are, since the windows' cursors are the
    /// model's and the buffer's own is not where the window's text goes.
    /// </summary>
    public void MorePrompt(int row, int column)
    {
        const string More = "[MORE]";
        var kept = new Cell[More.Length];
        lock (Sync)
        {
            row = Math.Clamp(row, 0, Height - 1);
            column = Math.Clamp(column, 0, Math.Max(Width - More.Length, 0));
            for (var i = 0; i < More.Length && column + i < Width; i++)
            {
                kept[i] = Buffer[row, column + i];
                Buffer.Put(row, column + i, new Cell(More[i], _blank with { Style = TextStyle.ReverseVideo }));
            }
        }

        _repaint();
        IsShowingMore = true;
        try
        {
            _pause();
        }
        finally
        {
            IsShowingMore = false;
        }

        lock (Sync)
        {
            for (var i = 0; i < More.Length && column + i < Width; i++)
            {
                Buffer.Put(row, column + i, kept[i]);
            }
        }

        _repaint();
    }

    public void UpdateUpperWindow(ScreenModel model)
    {
        lock (Sync)
        {
            Buffer.UpdateUpper(model);
        }

        _repaint();
    }

    /// <summary>
    /// [arc contract 3] Which picture the band is showing, or 0 while
    /// there is no band. What to make of the number is whatever paints
    /// this screen; the grid only knows how many rows it lost.
    /// </summary>
    public int BandPicture { get; private set; }

    public bool DrawImageBand(int picture, int mode, bool paging)
    {
        var rows = picture == 0 ? 0 : mode;

        IReadOnlyList<IReadOnlyList<Cell>>? page = null;
        bool moved;

        lock (Sync)
        {
            // [arc contract 3] No line on the page has been read,
            // since no input has intervened, so the band may not
            // cover any of it. What is on it is taken now, while the
            // window is still the size it was written at.
            if (rows > Buffer.BandRows)
            {
                page = Buffer.Page();
            }

            BandPicture = picture;
            moved = Buffer.SetBand(rows);
        }

        if (!moved)
        {
            _repaint();

            return false;
        }

        var paused = page is not null && Repage(page, paging);

        lock (Sync)
        {
            // [arc contract 3] The last frame is the same tail either
            // way: the newest lines, bottom-anchored above the prompt.
            Buffer.Settle();
        }

        _repaint();

        return paused;
    }

    /// <summary>
    /// [arc contract 3] Shows a page that no longer fits below the
    /// band, a window-full at a time from its top, behind honest
    /// [MORE]s, so that every line passes the player's eyes.
    /// </summary>
    /// <remarks>
    /// The frontend keeps each frame by drawing it, which takes the
    /// lock, so each frame is put on the grid under the lock and the
    /// pause is made outside it.
    /// </remarks>
    private bool Repage(IReadOnlyList<IReadOnlyList<Cell>> page, bool paging)
    {
        int window;

        lock (Sync)
        {
            window = Math.Max(Buffer.Height - Buffer.LowerTop, 1);
        }

        var at = 0;

        // A page that fits below the band goes there whole and the
        // player is held up for nothing, which is the same statement
        // as this loop not running: whether they were held up is
        // whether anything was shown behind a prompt.
        while (paging && page.Count - at > window)
        {
            lock (Sync)
            {
                at += Buffer.ShowFrom(page, at);
            }

            _repaint();
            MorePrompt();
        }

        return at > 0;
    }

    public void UpdateWindows(WindowedScreenModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (Sync)
        {
            Buffer.UpdateWindows(model);

            // [zm op:draw_picture] Where every picture went, kept for
            // whatever is showing the screen. A frontend of characters
            // has nothing to do with these; one with pixels draws them.
            //
            // Copied rather than shared. The model's own list goes on
            // being added to by the machine's thread, and whatever
            // paints reads this one on another, so handing over the
            // list itself is a crash waiting for a game that draws
            // while the screen is being painted.
            Pictures = [.. model.Pictures];

            // typing is echoed in the colors of the window it goes in
            _typed = _blank with { Foreground = model.Attributes.Foreground, Background = model.Attributes.Background };
        }

        _repaint();
    }

    /// <summary>Shows a typed character at the cursor.</summary>
    public void Echo(char character)
    {
        lock (Sync)
        {
            // in the game's colors, as Infocom's interpreters echoed it
            Buffer.Print(character.ToString(), _typed);
        }

        _repaint();
    }

    /// <summary>Takes back the last typed character.</summary>
    public void EchoBackspace()
    {
        lock (Sync)
        {
            Buffer.Backspace();
        }

        _repaint();
    }

    /// <summary>
    /// The return key, as the player sees it. Not prose, since it is the
    /// player's own.
    /// </summary>
    public void EchoNewLine()
    {
        lock (Sync)
        {
            Buffer.NewLine();
        }

        _repaint();
    }

    /// <summary>Fits the grid to a new terminal size.</summary>
    public void Resize(int width, int height)
    {
        lock (Sync)
        {
            Buffer.Resize(width, height);
        }

        _repaint();
    }
}
