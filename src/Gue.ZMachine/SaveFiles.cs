using System.Text;
using Gue.Core.Storage;
using Gue.ZMachine.Input;
using Gue.ZMachine.Screen;
using Gue.ZMachine.Streams;
using Gue.ZMachine.Text;

namespace Gue.ZMachine;

/// <summary>
/// [zm 7.6] The files a game asks for, kept in GUE's save store, with the name typed into the
/// game's own window: Rezrov's <c>GridFiles</c>, which asks where the game already is, as
/// Infocom's own interpreters did.
/// </summary>
/// <remarks>
/// A name the player types becomes a file named for the game, <c>zork1-r88-cellar.sav</c> for
/// "cellar" in Zork I, so the games share one folder, as GUE's other engines' saves do. A saved
/// game is a Quetzal file, which the interpreter writes. What is suggested is the last name used,
/// so that pressing return alone saves over it or restores it.
/// </remarks>
internal sealed class SaveFiles(BufferedScreen screen, BufferedInput input, ISaveStore store, string gameId) : IFileChooser
{
    private string _lastSave = "save";

    public TextWriter? OpenTranscript() => Ask("Write the transcript to", "transcript") is { } name ? Writer(name + ".txt") : null;

    public TextWriter? OpenCommandRecord() => Ask("Record the commands to", "commands") is { } name ? Writer(name + ".cmd") : null;

    public TextReader? OpenCommandFile() =>
        Ask("Take commands from", "commands") is { } name && Reading(name + ".cmd") is { } stream ? new StreamReader(stream) : null;

    public Stream? OpenSaveFile()
    {
        if (Ask("Save the game as", _lastSave) is not { } name)
        {
            return null;
        }

        _lastSave = name;
        return Writing(name + ".sav");
    }

    public Stream? OpenRestoreFile()
    {
        var saved = store.List(gameId + "-")
            .Where(n => n.EndsWith(".sav", StringComparison.OrdinalIgnoreCase))
            .Select(n => n[(gameId.Length + 1)..^4])
            .ToList();
        if (saved.Count > 0)
        {
            Say($"Saved: {string.Join(", ", saved)}");
        }

        if (Ask("Restore the game from", saved.Contains(_lastSave) ? _lastSave : saved.LastOrDefault() ?? _lastSave) is not { } name)
        {
            return null;
        }

        _lastSave = name;
        return Reading(name + ".sav");
    }

    public Stream? OpenAuxiliaryFile(string name, bool forWriting, bool prompt)
    {
        // [zm 7.6] the name has already been made safe; the player confirms it only when asked to
        if (prompt && Ask("File name", name) is { } answer)
        {
            name = answer;
        }
        else if (prompt)
        {
            return null;
        }

        return forWriting ? Writing(name + ".aux") : Reading(name + ".aux");
    }

    /// <summary>
    /// Prints the question into the screen and reads the answer a key at a time; null if the player
    /// pressed escape or gave no name.
    /// </summary>
    private string? Ask(string question, string suggestion)
    {
        Say($"{question}: ", newLine: false);
        screen.Print(suggestion, Plain);
        var typed = new StringBuilder(suggestion);

        while (true)
        {
            var key = input.WaitForAnyKey();
            if (key == Zscii.Newline)
            {
                screen.EchoNewLine();
                break;
            }

            // [zm 3.8.2.2] escape means the player changed their mind, and the save or restore fails
            if (key == Zscii.Escape)
            {
                screen.EchoNewLine();
                return null;
            }

            if (key == Zscii.Delete)
            {
                if (typed.Length > 0)
                {
                    typed.Length--;
                    screen.EchoBackspace();
                }

                continue;
            }

            if (key is >= ' ' and <= '~' && typed.Length < 40)
            {
                typed.Append((char)key);
                screen.Echo((char)key);
            }
        }

        // a name is kept to what a file name in any save folder can be
        var name = string.Concat(typed.ToString().Trim().Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return name.Length == 0 ? null : name;
    }

    private TextAttributes Plain => new(TextStyle.Roman, screen.DefaultForeground, screen.DefaultBackground, TextAttributes.NormalFont);

    private void Say(string text, bool newLine = true)
    {
        screen.NewLine();
        screen.Print(text, Plain);
        if (newLine)
        {
            screen.NewLine();
        }
    }

    private string FileName(string name) => $"{gameId}-{name}";

    private StreamWriter? Writer(string name) => Writing(name) is { } stream ? new StreamWriter(stream) : null;

    private Stream? Writing(string name)
    {
        try
        {
            return store.OpenWrite(FileName(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private Stream? Reading(string name)
    {
        try
        {
            return store.OpenRead(FileName(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
