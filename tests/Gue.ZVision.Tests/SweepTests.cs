using System.Text.RegularExpressions;
using Gue.Core.Input;
using Gue.ZVision.Scripting;

namespace Gue.ZVision.Tests;

/// <summary>
/// Every location of each game visited headless, a moment each, its videos skipped: what the
/// scripts set going when the player arrives (pictures, sounds, animations, effects, controls)
/// must load and run without the engine failing or complaining. The puzzles themselves are the
/// walkthroughs' and the puzzle tests'. Skipped without the game data.
/// </summary>
public class SweepTests
{
    [Theory]
    [InlineData("zork-nemesis", "znemesis", "ta30", 1028, 3)]
    [InlineData("ZGI_DVD.iso", "zgi", "ps10", 394, 12)]
    public void EveryLocationLoadsAndRuns(string library, string gameId, string start, int count, int transit)
    {
        if (GameLibrary.Path(library) is not { } path)
        {
            return;
        }

        var game = new Game(path, gameId);
        game.GoTo(start);
        var locations = game.Engine.Files.EnumerateFiles().Select(f => f.Name.ToLowerInvariant())
            .Where(n => Regex.IsMatch(n, "^[a-z0-9]{4}\\.scr$")).Select(n => n[..4]).Distinct().Order().ToList();
        Assert.Equal(count, locations.Count);

        var notReached = new List<string>();
        var complaints = new List<string>();
        foreach (string location in locations)
        {
            int logStart = game.Log.Lines.Count;
            game.Scripts.ChangeLocation(new Location(location[0], location[1], location[2], location[3]));
            bool arrived = false;
            for (int i = 0; i < 40; i++)
            {
                if (game.Engine.VideoIsPlaying && i % 5 == 0)
                {
                    game.Host.Input.Push(InputEvent.KeyDown(Key.Space));
                }

                game.Play(1);
                arrived |= game.Scripts.CurrentLocation.ToString() == location;
            }

            if (!arrived)
            {
                notReached.Add(location);
            }

            complaints.AddRange(game.Log.Lines.Skip(logStart)
                .Where(l => l.StartsWith("Warning", StringComparison.Ordinal) || l.StartsWith("Error", StringComparison.Ordinal)
                    || l.Contains("Could not open", StringComparison.Ordinal) || l.Contains("Malformed", StringComparison.Ordinal)
                    || l.Contains("Unhandled", StringComparison.Ordinal) || l.Contains("parsed incorrectly", StringComparison.Ordinal))
                .Select(l => $"{location}: {l}"));
        }

        // the locations that send the player straight on (the "bu" bounce screens, the save and
        // restore screens' variants, and some others) are left before a frame is shown
        Assert.InRange(notReached.Count, 0, transit);

        // the games' own script slips, which ScummVM warns about too: two push toggles with no
        // hotspot, one of them in two locations
        string[] known = gameId == "znemesis"
            ? ["mq10: Debug zvision.control: Push_toggle 16479 was parsed incorrectly", "mq20: Debug zvision.control: Push_toggle 16479 was parsed incorrectly", "tv10: Debug zvision.control: Push_toggle 356 was parsed incorrectly"]
            : [];
        Assert.Equal(known, complaints);
    }
}
