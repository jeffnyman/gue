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
///
/// The question is printed through the game's screen model, so that it goes where the game's own
/// text would, in the window in use at its margins: in version 6 the screen's cells are the
/// model's, and text put in them behind its back would be scrolled out from under the pictures.
/// The answer is echoed as it is typed, as a command is, and handed to the model afterwards, as
/// the read opcode hands it a command.
/// </remarks>
internal sealed class SaveFiles(BufferedScreen screen, BufferedInput input, Func<IScreenModel> model, ISaveStore store, string gameId) : IFileChooser
{
    private string _lastSave = "save";

    public async ValueTask<TextWriter?> OpenTranscriptAsync() =>
        await AskAsync("Write the transcript to", "transcript") is { } name ? Writer(name + ".txt") : null;

    public async ValueTask<TextWriter?> OpenCommandRecordAsync() =>
        await AskAsync("Record the commands to", "commands") is { } name ? Writer(name + ".cmd") : null;

    public async ValueTask<TextReader?> OpenCommandFileAsync() =>
        await AskAsync("Take commands from", "commands") is { } name && Reading(name + ".cmd") is { } stream ? new StreamReader(stream) : null;

    public async ValueTask<Stream?> OpenSaveFileAsync()
    {
        if (await AskAsync("Save the game as", _lastSave) is not { } name)
        {
            return null;
        }

        _lastSave = name;
        return Writing(name + ".sav");
    }

    public async ValueTask<Stream?> OpenRestoreFileAsync()
    {
        var saved = store.List(gameId + "-")
            .Where(n => n.EndsWith(".sav", StringComparison.OrdinalIgnoreCase))
            .Select(n => n[(gameId.Length + 1)..^4])
            .ToList();
        if (saved.Count > 0)
        {
            Say($"Saved: {string.Join(", ", saved)}");
        }

        if (await AskAsync("Restore the game from", saved.Contains(_lastSave) ? _lastSave : saved.LastOrDefault() ?? _lastSave) is not { } name)
        {
            return null;
        }

        _lastSave = name;
        return Reading(name + ".sav");
    }

    public async ValueTask<Stream?> OpenAuxiliaryFileAsync(string name, bool forWriting, bool prompt)
    {
        // [zm 7.6] the name has already been made safe; the player confirms it only when asked to
        if (prompt && await AskAsync("File name", name) is { } answer)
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
    private async ValueTask<string?> AskAsync(string question, string suggestion)
    {
        Say($"{question}: ", newLine: false);
        var display = model();
        display.PrepareForInput(suppressPaging: false);
        foreach (var character in suggestion)
        {
            screen.Echo(character);
        }

        var typed = new StringBuilder(suggestion);
        while (true)
        {
            var key = await input.WaitForAnyKeyAsync();

            // [zm 3.8.2.2] escape means the player changed their mind, and the save or restore fails
            if (key == Zscii.Newline || key == Zscii.Escape)
            {
                screen.EchoNewLine();
                display.InputEnded(new LineInput([.. typed.ToString().Select(c => (ushort)c)], Zscii.Newline));
                if (key == Zscii.Escape)
                {
                    return null;
                }

                break;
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

    private void Say(string text, bool newLine = true)
    {
        var display = model();
        display.NewLine();
        foreach (var character in text)
        {
            display.Print(character);
        }

        if (newLine)
        {
            display.NewLine();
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
