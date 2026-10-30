using Gue.Core.Hosting;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;
using Gue.ZVision.Scripting.Controls;

namespace Gue.ZVision.Scripting;

/// <summary>The script parser: ScummVM's <c>zvision/scripting/scr_file_handling.cpp</c>, with its script workarounds.</summary>
public sealed partial class ScriptManager
{
    /// <summary>Lines of results whose action this port does not know, for the script check; ScummVM warns of them.</summary>
    public List<string> UnhandledActions { get; } = [];

    /// <summary>
    /// Parses a script file on its own, for checking the scripts: the puzzles and controls it
    /// holds, which are then thrown away (stopping whatever their actions started while parsing).
    /// </summary>
    public (int Puzzles, int Controls, int Results) ParseForCheck(string fileName)
    {
        var scope = new ScriptScope(fileName);
        ParseScrFile(fileName, scope);
        var counts = (scope.Puzzles.Count, scope.Controls.Count, scope.Puzzles.Sum(p => p.ResultActions.Count));
        CleanScriptScope(scope);
        return counts;
    }

    /// <summary>
    /// parseScrFile: a location's script file, then its ".aux" file if there is one (ScummVM's
    /// additions, with extra directional sound), into a scope.
    /// </summary>
    private void ParseScrFile(string fileName, ScriptScope scope)
    {
        if (!engine.Files.Exists(fileName))
        {
            throw new FileNotFoundException($"Script file not found: {fileName}", fileName);
        }

        Parse(new ScriptReader(engine.Files.ReadAllBytes(fileName)), scope);

        string auxFileName = fileName.Replace(".scr", ".aux", StringComparison.Ordinal);
        if (engine.Files.Exists(auxFileName))
        {
            Parse(new ScriptReader(engine.Files.ReadAllBytes(auxFileName)), scope);
        }

        scope.ProcCount = 0;
    }

    private void Parse(ScriptReader file, ScriptScope scope)
    {
        while (!file.Eos)
        {
            string line = file.ReadTrimmedLine();
            if (line.Length == 0)
            {
                continue;
            }

            if (GameFiles.MatchString(line, "puzzle:*"))
            {
                if (CFormat.Scan(line, "puzzle:%u") is not { Count: 1 } scan)
                {
                    engine.Log.Debug("zvision.script", $"Malformed puzzle string: {line}");
                    continue;
                }

                var puzzle = new Puzzle { Key = scan.UInt(0) };
                if ((GetStateFlag(puzzle.Key) & PuzzleFlags.OncePerInst) != 0)
                {
                    SetStateValue(puzzle.Key, 0);
                }

                ParsePuzzle(puzzle, file);
                scope.Puzzles.Add(puzzle);
            }
            else if (GameFiles.MatchString(line, "control:*"))
            {
                if (ParseControl(line, file) is { } control)
                {
                    scope.Controls.Add(control);
                }
            }
        }
    }

    private void ParsePuzzle(Puzzle puzzle, ScriptReader stream)
    {
        string line = stream.ReadTrimmedLine();
        while (!stream.Eos && !line.Contains('}'))
        {
            if (GameFiles.MatchString(line, "criteria {"))
            {
                ParseCriteria(stream, puzzle.CriteriaList, puzzle.Key);
            }
            else if (GameFiles.MatchString(line, "results {"))
            {
                ParseResults(stream, puzzle.ResultActions, puzzle.Key);
                AddResultWorkarounds(puzzle);
            }
            else if (GameFiles.MatchString(line, "flags {"))
            {
                SetStateFlag(puzzle.Key, ParseFlags(stream));
            }

            line = stream.ReadTrimmedLine();
        }

        puzzle.AddedBySetState = false;
    }

    private void AddResultWorkarounds(Puzzle puzzle)
    {
        switch (engine.GameId, puzzle.Key)
        {
            case (ZVisionGameId.Nemesis, 19398):
                // Nemesis ve5e (the tuning fork box): leaving with the box open plays it closing but
                // leaves its state (19397) open (ScummVM bug #6803)
                puzzle.ResultActions.Add(new ActionAssign(engine, 11, "19397, 0"));
                break;
            case (ZVisionGameId.GrandInquisitor, 10836) when (engine.Description.Features & ZVisionFeatures.Dvd) != 0:
                // Grand Inquisitor DVD: looking at the cigar box when Antharia Jack comes back for
                // the lamp leaves pp1f_video_flag at 1 and the player stuck in a dark room later
                // (ScummVM bug #10604); first, because the location change ends the script
                puzzle.ResultActions.Insert(0, new ActionAssign(engine, 11, "10803, 0"));
                break;
            case (ZVisionGameId.GrandInquisitor, 2341 or 2344 or 17545):
                // Grand Inquisitor dc10: the heartbeat never stops on leaving
                puzzle.ResultActions.Insert(0, new ActionKill(engine, 11, "02310"));
                break;
        }
    }

    /// <summary>parseCriteria: one list of comparisons, "[key] op value" or "[key] op [key]", into the puzzle's lists. False when there was none.</summary>
    private bool ParseCriteria(ScriptReader stream, List<List<CriteriaEntry>> criteriaList, uint key)
    {
        string line = stream.ReadTrimmedLine();

        // commented out criteria are skipped; if they all were, the list could end up wrong (ScummVM bug #6776)
        while (line.Length == 0 && !stream.Eos)
        {
            line = stream.ReadTrimmedLine();
        }

        // criteria can be empty
        if (line.Contains('}'))
        {
            return false;
        }

        var entries = new List<CriteriaEntry>();
        criteriaList.Add(entries);

        // WORKAROUND for Nemesis td9e (the fist puzzle): with the patch below, also check the left
        // fist's sound, so that it is not killed as the left fist's animation starts (ScummVM bug #6783)
        if (engine.GameId == ZVisionGameId.Nemesis && key == 3594)
        {
            entries.Add(new CriteriaEntry(567, CriteriaOperator.NotEqualTo, 1, false));
        }

        // WORKAROUND for Grand Inquisitor me2j (closing the time tunnels): the lever was drawn when
        // only the tunnel is shown (ScummVM bug #6770); 9404 is me2j_time_tunnel_open
        if (engine.GameId == ZVisionGameId.GrandInquisitor && key == 9536)
        {
            entries.Add(new CriteriaEntry(9404, CriteriaOperator.EqualTo, 0, false));
        }

        while (!stream.Eos && !line.Contains('}'))
        {
            // Common::StringTokenizer splits on spaces alone
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string token = tokens.Length > 0 ? tokens[0] : string.Empty;
            if (CFormat.Scan(token, "[%u]") is not { Count: 1 } id)
            {
                engine.Log.Debug("zvision.script", $"Malformed criteria ID string {token}");
                return false;
            }

            uint entryKey = id.UInt(0);

            // WORKAROUND for Nemesis td9e: check the left fist's animation (567) for its fingers (ScummVM bug #6783)
            if (engine.GameId == ZVisionGameId.Nemesis && key is 3582 or 3583 && entryKey == 568)
            {
                entryKey = 567;
            }

            token = tokens.Length > 1 ? tokens[1] : string.Empty;
            var op = (token.Length > 0 ? token[0] : '\0') switch
            {
                '=' => CriteriaOperator.EqualTo,
                '!' => CriteriaOperator.NotEqualTo,
                '>' => CriteriaOperator.GreaterThan,
                '<' => CriteriaOperator.LessThan,

                // ScummVM leaves the operator unset, which reads as EQUAL_TO in practice
                _ => CriteriaOperator.EqualTo,
            };

            // three tokens are meant, but the operator and the value may run together (ScummVM bug #6774)
            token = token.Length == 1 ? (tokens.Length > 2 ? tokens[2] : string.Empty) : (token.Length > 0 ? token[1..] : token);

            uint argument;
            bool argumentIsAKey = token.Contains('[');
            var value = CFormat.Scan(token, argumentIsAKey ? "[%u]" : "%u");
            if (value.Count != 1)
            {
                engine.Log.Debug("zvision.script", $"Malformed token string {token}");
                return false;
            }

            argument = value.UInt(0);

            // WORKAROUND for Grand Inquisitor: the fire timer killed with less than 10 left never
            // times out; "greater than 10" becomes "greater than 0 but not 2", 2 being the time-out
            if (engine.GameId == ZVisionGameId.GrandInquisitor && key == 17162)
            {
                entries.Add(new CriteriaEntry(17161, CriteriaOperator.GreaterThan, 0, false));
                op = CriteriaOperator.NotEqualTo;
                argument = 2;
            }

            entries.Add(new CriteriaEntry(entryKey, op, argument, argumentIsAKey));
            line = stream.ReadTrimmedLine();
        }

        return true;
    }

    /// <summary>parseResults: "action:name(arguments)", "action:name:slot(arguments)", also with event: and background:, in lower case.</summary>
    private void ParseResults(ScriptReader stream, List<ResultAction> actionList, uint key)
    {
        string line = stream.ReadTrimmedLine().ToLowerInvariant();
        while (!stream.Eos && !line.Contains('}'))
        {
            if (line.Length > 0 && ParseResult(line, key) is { } action)
            {
                actionList.Add(action);
            }

            // ScummVM goes round again without reading on for a line that is none of the three
            // kinds, which never happens in the games' scripts; GUE reads on
            line = stream.ReadTrimmedLine().ToLowerInvariant();
        }
    }

    private ResultAction? ParseResult(string line, uint key)
    {
        int pos;
        if (GameFiles.MatchString(line, "action:*"))
        {
            pos = 6;
        }
        else if (GameFiles.MatchString(line, "event:*"))
        {
            pos = 5;
        }
        else if (GameFiles.MatchString(line, "background:*"))
        {
            pos = 10;
        }
        else
        {
            return null;
        }

        if (pos >= line.Length)
        {
            return null;
        }

        // the name runs to a colon (a slot follows) or an opening bracket
        int start = pos + 1;
        for (pos = start; pos < line.Length; pos++)
        {
            if (line[pos] is ':' or '(')
            {
                break;
            }
        }

        int slot = (int)StateKey.NotSet;
        string args = string.Empty;
        string act = line[start..pos];
        if (pos < line.Length)
        {
            start = pos + 1;
            if (line[pos] == ':')
            {
                for (pos = start; pos < line.Length; pos++)
                {
                    if (line[pos] == '(')
                    {
                        break;
                    }
                }

                slot = CFormat.Atoi(line[start..pos]);
                start = pos + 1;
            }

            if (pos < line.Length)
            {
                for (pos = start; pos < line.Length; pos++)
                {
                    if (line[pos] == ')')
                    {
                        break;
                    }
                }

                args = line[start..pos];
            }
        }

        switch (act)
        {
            case "add": return new ActionAdd(engine, slot, args);
            case "animplay": return new ActionPlayAnimation(engine, slot, args);
            case "animpreload": return new ActionPreloadAnimation(engine, slot, args);
            case "animunload": return new ActionUnloadAnimation(engine, slot, args);
            case "attenuate": return new ActionAttenuate(engine, slot, args);
            case "assign":
                // WORKAROUND for Grand Inquisitor tp1e: the looping background sound restarted every
                // cycle because the puzzle reset itself to zero; the assignment is left out
                return engine.GameId == ZVisionGameId.GrandInquisitor && key == 17761 ? null : new ActionAssign(engine, slot, args);
            case "change_location": return new ActionChangeLocation(engine, slot, args);
            case "crossfade": return new ActionCrossfade(engine, slot, args);
            case "cursor": return new ActionCursor(engine, slot, args);
            case "delay_render": return new ActionDelayRender(engine, slot, args);
            case "disable_control": return new ActionDisableControl(engine, slot, args);
            case "display_message": return new ActionDisplayMessage(engine, slot, args);
            case "dissolve": return new ActionDissolve(engine);
            case "distort": return new ActionDistort(engine, slot, args);
            case "enable_control": return new ActionEnableControl(engine, slot, args);
            case "flush_mouse_events": return new ActionFlushMouseEvents(engine, slot);
            case "inventory": return new ActionInventory(engine, slot, args);
            case "kill": return new ActionKill(engine, slot, args);
            case "menu_bar_enable": return new ActionMenuBarEnable(engine, slot, args);
            case "music": return new ActionMusic(engine, slot, args, false);
            case "pan_track": return new ActionPanTrack(engine, slot, args);
            case "playpreload": return new ActionPlayPreloadAnimation(engine, slot, args);
            case "preferences": return new ActionPreferences(engine, slot, args);
            case "quit": return new ActionQuit(engine, slot);
            case "random": return new ActionRandom(engine, slot, args);
            case "region": return new ActionRegion(engine, slot, args);
            case "restore_game": return new ActionRestoreGame(engine, slot, args);
            case "rotate_to": return new ActionRotateTo(engine, slot, args);
            case "set_partial_screen": return new ActionSetPartialScreen(engine, slot, args);
            case "set_screen": return new ActionSetScreen(engine, slot, args);
            case "stop": return new ActionStop(engine, slot, args);
            case "streamvideo": return new ActionStreamVideo(engine, slot, args);
            case "syncsound": return new ActionSyncSound(engine, slot, args);
            case "timer": return new ActionTimer(engine, slot, args);
            case "ttytext": return new ActionTtyText(engine, slot, args);
            case "universe_music": return new ActionMusic(engine, slot, args, true);

            // not used, and left out on purpose
            case "debug" or "disable_venus" or "save_game" or "set_venus" or "copy_file":
                return null;
            default:
                engine.Log.Warning("zvision.script", $"Unhandled result action type: {line}");
                UnhandledActions.Add(line);
                return null;
        }
    }

    private static PuzzleFlags ParseFlags(ScriptReader stream)
    {
        var flags = PuzzleFlags.None;
        string line = stream.ReadTrimmedLine();
        while (!stream.Eos && !line.Contains('}'))
        {
            if (GameFiles.MatchString(line, "ONCE_PER_INST"))
            {
                flags |= PuzzleFlags.OncePerInst;
            }
            else if (GameFiles.MatchString(line, "DO_ME_NOW"))
            {
                flags |= PuzzleFlags.DoMeNow;
            }
            else if (GameFiles.MatchString(line, "DISABLED"))
            {
                flags |= PuzzleFlags.Disabled;
            }

            line = stream.ReadTrimmedLine();
        }

        return flags;
    }

    /// <summary>parseControl: "control:key kind {" and the kind's block.</summary>
    private Control? ParseControl(string line, ScriptReader stream)
    {
        if (CFormat.Scan(line, "control:%u %s {") is not { Count: >= 2 } scan)
        {
            engine.Log.Debug("zvision.script", $"Malformed control string: {line}");
            return null;
        }

        uint key = scan.UInt(0);
        switch (scan.String(1).ToLowerInvariant())
        {
            case "push_toggle":
                // WORKAROUND for Grand Inquisitor em1h (bottom of the tower): a hotspot leads to a
                // missing script, em1n, and led nowhere in the original either (ScummVM bug #6780);
                // its block is left to the script parser, as ScummVM leaves it
                return engine.GameId == ZVisionGameId.GrandInquisitor && key == 5653
                    ? null
                    : Control.ReadUnported(engine, key, ControlType.PushToggle, stream);
            case "flat":
                Control.ParseFlatControl(engine);
                return null;
            case "pana":
                Control.ParsePanoramaControl(engine, stream);
                return null;
            case "tilt":
                Control.ParseTiltControl(engine, stream);
                return null;
            case "slot": return Control.ReadUnported(engine, key, ControlType.Slot, stream);
            case "input": return Control.ReadUnported(engine, key, ControlType.Input, stream);
            case "save": return Control.ReadUnported(engine, key, ControlType.Save, stream);
            case "lever": return Control.ReadUnported(engine, key, ControlType.Lever, stream);
            case "safe": return Control.ReadUnported(engine, key, ControlType.Safe, stream);
            case "hotmovie": return Control.ReadUnported(engine, key, ControlType.HotMovie, stream);
            case "fist": return Control.ReadUnported(engine, key, ControlType.Fist, stream);
            case "paint": return Control.ReadUnported(engine, key, ControlType.Paint, stream);
            case "titler": return Control.ReadUnported(engine, key, ControlType.Titler, stream);
            default:
                return null;
        }
    }
}
