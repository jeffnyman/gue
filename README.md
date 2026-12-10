<h1 align="center">
  <img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/gue-title.png" width="380" alt="GUE">
</h1>

<p align="center">
  <a href="https://github.com/jeffnyman/gue/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/jeffnyman/gue/build.yml?branch=main&style=for-the-badge&label=build" alt="Build"></a>
  <a href="https://www.nuget.org/packages/Gue.Player"><img src="https://img.shields.io/nuget/v/Gue.Player?style=for-the-badge&label=nuget" alt="NuGet"></a>
</p>

<p align="center">
  ✨ Long live the classics.
</p>

**GUE**, the Great Underground Emulator: a C# implementation of the engines behind the Zork
games. It is a limited port of ScummVM's `engines/made` (Return to Zork) and `engines/zvision` (Zork Nemesis
and Zork: Grand Inquisitor), and carries a Z-machine interpreter for Infocom's text games (the
Zork trilogy, the Enchanter trilogy, Wishbringer, Beyond Zork, Zork Zero and Zork: The
Undiscovered Underground), copied from [Rezrov](https://github.com/jeffnyman/rezrov). Its host
contract and SDL host started as copies of [Daventry](https://github.com/jeffnyman/daventry)'s,
but GUE depends on neither project and each evolves separately.

GUE is not a ScummVM fork.

## Screenshots

Taken by the headless player from the games' own data, at their native sizes: Return to Zork's
320×200, the Z-Vision games' 640×480, and the Z-machine's window.

<table>
<tr><th colspan="3">Return to Zork (MADE, 1993)</th></tr>
<tr>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/rtz-west-of-house.png" width="280" alt="West of House, as the opening recalls it"><br>West of House, as the opening recalls it</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/rtz-arch.png" width="280" alt="The opening, in live action"><br>The opening, in live action</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/rtz-path.png" width="280" alt="The Valley of the Vultures"><br>The Valley of the Vultures</td>
</tr>
<tr><th colspan="3">Zork Nemesis (Z-Vision, 1996)</th></tr>
<tr>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/znemesis-title.png" width="280" alt="The title"><br>The title</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/znemesis-stone.png" width="280" alt="The opening"><br>The opening</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/znemesis-temple.png" width="280" alt="The Temple"><br>The Temple</td>
</tr>
<tr><th colspan="3">Zork: Grand Inquisitor (Z-Vision, 1997)</th></tr>
<tr>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zgi-newspaper.png" width="280" alt="The opening's newsreel"><br>The opening's newsreel</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zgi-white-house.png" width="280" alt="The condemned White House"><br>The condemned White House</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zgi-dusk.png" width="280" alt="Port Foozle at curfew"><br>Port Foozle at curfew</td>
</tr>
<tr><th colspan="3">Infocom's Z-machine games</th></tr>
<tr>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zork1-west-of-house.png" width="280" alt="Zork I (1980)"><br>Zork I (1980)</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/beyondzork-hilltop.png" width="280" alt="Beyond Zork (1987)"><br>Beyond Zork (1987)</td>
<td align="center" valign="top"><img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zork0-banquet-hall.png" width="280" alt="Zork Zero (1988)"><br>Zork Zero (1988)</td>
</tr>
</table>

## Installing

**To play without installing anything**, open [jeffnyman.github.io/gue](https://jeffnyman.github.io/gue/) in a desktop
browser and pick a game's folder or a story file. The page is this repository's browser host,
published with every release; the game's files stay in your browser (see [In the browser](#in-the-browser)).

The player is a download for each system, and also a dotnet tool; the engines are libraries, all
on nuget.org. The player is run from a terminal (PowerShell or Windows Terminal on Windows,
Terminal on macOS).

### The player

The simplest way: download the player for your system from the
[latest release](https://github.com/jeffnyman/gue/releases/latest) (Windows, Linux, and macOS for
Apple silicon or Intel) and unpack it. It needs nothing else installed: from a terminal in the
folder it was unpacked to, `gue <game folder, .iso or story file>` plays a game. On macOS the
player is not notarised: run `xattr -d com.apple.quarantine gue` once after unpacking, then
`./gue`. The release notes say more.

Or, with .NET, install it as a .NET tool, which `dotnet tool update` keeps current:

1. Install the .NET 10 SDK, once, from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0)
   (the SDK, not just the runtime: installing a tool needs the SDK). From a terminal instead:
   `winget install Microsoft.DotNet.SDK.10` on Windows, `brew install --cask dotnet-sdk` on macOS
   with Homebrew; on Linux, see
   [Install .NET on Linux](https://learn.microsoft.com/dotnet/core/install/linux) for your
   distribution. `dotnet --version` should then print 10 or later.
2. Install the player:

   ```
   dotnet tool install -g Gue.Player
   ```

3. Play, pointing it at a game's folder, a disc image or a story file (see [Game data](#game-data)):

   ```
   gue <game folder, .iso or story file>
   ```

If the terminal says `gue` is not found, open a new one: the first tool installed adds .NET's
tools folder (`%USERPROFILE%\.dotnet\tools`, `~/.dotnet/tools`) to the path, and a terminal
already open does not see that. On macOS and Linux with zsh, if a new terminal still does not
find it, `dotnet tool install` printed the line to add to `~/.zprofile`.

`dotnet tool update -g Gue.Player` moves to the latest release, and `dotnet tool uninstall -g
Gue.Player` removes it. `gue --help` lists the options.

### The library

The engines, each with the host contract (`Gue.Core`) it runs behind, and a host for a window
(`Gue.Host.Sdl`) or a web page (`Gue.Host.Browser`) if it shows the game:

```
dotnet add package Gue.Made
dotnet add package Gue.ZVision
dotnet add package Gue.ZMachine
```

## Game data

GUE ships no game data: point it at a game as it came on its disc, or as ScummVM keeps it.

| Game | What GUE needs |
|---|---|
| Return to Zork | The CD's `RTZCD.DAT` and `RTZCD.PRJ` (or the V1.0 `RTZCD.RED`), its `.PMV` movies, and its CD audio as `Track01.flac` and on, as ScummVM wants them. Every DOS release in ScummVM's table is recognised. |
| Zork Nemesis | The game's data and art: `znemscr` with `medium.zix`, `zassets`, `Disc2` and `Disc3`, as the Grand Inquisitor DVD carries it, with the Liberation TrueType fonts ScummVM uses in place of the Windows fonts. |
| Zork: Grand Inquisitor | The game's folder from its CD or DVD, or the DVD's `.iso` itself, read in place (the DVD carries Zork Nemesis too). |
| Infocom's games | The story files (`.z3`, `.z5`, `.z6`); Beyond Zork's and Zork Zero's pictures from their Blorb file beside the story, with the same name (`zork0-r393-s890714.blb`). |

## Running

`gue <game>` plays the game in a window. Started with no game, as it is when double-clicked, it
asks for a folder in the system's folder dialog, which opens where the last game was found.
`gue <folder> --list` lists the games a folder holds;
when it holds more than one, `--game ID` picks one (`rtz`, `znemesis`, `zgi`, `zork1-r88`).

| Option | What it does |
|---|---|
| `--scale N` | The window's size: 3 times the game's by default, 1 for a Z-machine game. |
| `--mt32-roms FOLDER`, `--mt32-model NAME` | Return to Zork's music on an emulated MT-32, from a folder holding a control and a PCM ROM; `cm32l` or `mt32` when it holds both (the CM-32L by default, as ScummVM). |
| `--saves FOLDER` | Where saves are kept, instead of the user's GUE save folder. |
| `--commands FILE` | For a Z-machine game: types the commands in the file, one a line. |
| `-v`, `--verbose` | Debug logging. |
| `--version` | Prints the player's version. |

Each game saves the way it did: Return to Zork and the Z-Vision games through their own screens,
and the Infocom games with SAVE and RESTORE, which ask for a name in the game's own window.
Return to Zork's and the Z-Vision games' saves are in ScummVM's format. Alt+Enter or F11 switches
to the full screen and back; Ctrl+Alt+Up and Ctrl+Alt+Down change the volume, and Ctrl+Alt+M
mutes it.

## Headless

The same engines run without a window, for a number of ticks of 1/60 s, from scripted clicks and
keys, and write what they show and play:

```
gue <game> --headless 3600 --click 3000:320,352 --screenshot end.png --wav sound.wav
```

`--shots FOLDER` writes a frame every `--shot-every` ticks (60 by default), and `--key T:KEY`
presses a key at a tick (`F2`, `Escape`, `Return`, or a character). For a Z-machine game,
`--transcript FILE` runs it with no screen at all and writes its text (`-` for the console).

## In the browser

The page is published at [jeffnyman.github.io/gue](https://jeffnyman.github.io/gue/) with every release tag
(`.github/workflows/pages.yml`). To run it yourself:

```
dotnet run --project src/Gue.Web                # a development server with the page
dotnet publish src/Gue.Web -c Release -o out    # static files for any web server
```

- Pick a game's folder (Return to Zork's or Zork Nemesis's; for the ScummVM editions, the
  `scummvm` folder), or an Infocom story file with its Blorb file if it has one. Click the picture
  to give it the keyboard; the keys and the mouse are the desktop's.
- Music offers the AdLib or the Roland MT-32 for Return to Zork; the MT-32 asks for its ROM files
  once (pick them all, and the page finds the pair) and keeps them in the browser.
- With "Keep in this browser" on (the default), a picked game is stored and listed under "Your
  games" for next time. Zork Nemesis takes 1.4 GB of the browser's storage.
- Saves are kept in the browser's local storage. The "Saved games" panel downloads them, for the
  desktop player's `--saves` folder or ScummVM's, and imports them from either.
- A game's files are held in memory while it plays; the page has up to 4 GB of it, less on some
  machines. A publish is compiled ahead of time, which Zork Nemesis needs to keep up; that takes a
  few minutes and the `wasm-tools` workload (`dotnet workload install wasm-tools`), and
  `-p:WasmAot=false` publishes without it.
- The engines log to the browser console, where the host also prints its ticks per second;
  `gueAudio` in the console shows whether sound is flowing (`state`, chunks `pushed` and
  `audible`, `peak`, `underruns`).

## Using the library

Each engine is a provider. An `EngineRegistry` of them finds the games at a path (a game's folder,
a disc image, or a story file) and creates the engine for one, which a host then runs: the
`HeadlessHost` here, `Gue.Host.Sdl`'s `SdlHost` for a window, or `Gue.Host.Browser`'s
`GuePlayer` component in a Blazor WebAssembly page.

```csharp
using Gue.Core.Hosting;
using Gue.Made;
using Gue.ZMachine;
using Gue.ZVision;

var registry = new EngineRegistry()
    .Add(new MadeEngineProvider())
    .Add(new ZVisionEngineProvider())
    .Add(new ZMachineEngineProvider());

var (container, games) = registry.DetectAt(path)[0];
Console.WriteLine(games[0]);                  // Return to Zork (V1.1, 12/7/93, installed, CD) [made:rtz]

var host = new HeadlessHost();
using var engine = registry.Create(host, container, games[0]);
host.Run(engine, 600);                        // ten seconds of 1/60 s ticks
File.WriteAllBytes("screen.png", host.Graphics.EncodePng());
```

`MadeEngineProvider.Mt32Roms` plays Return to Zork's music on the MT-32 (`Mt32RomSet.FromDirectory`
reads the ROMs). Every public member is documented, and the public API is promised under
semantic versioning: a change that would break code written against it waits for a new major
version. Each library's surface is kept in `PublicAPI.Shipped.txt`, what is new since the last
release in `PublicAPI.Unshipped.txt`, and a change to it fails the build until it is written
there; packing compares each library with the last release on nuget.org and fails on a member
removed or changed. GUE's packages share their internals with one another, so each depends on
the others at its own version exactly.

## Status

The three graphical games play in the window, with their saves. The Z-machine games play in the
window too, versions 1 to 6, with Beyond Zork's and Zork Zero's pictures and the mouse. In the
browser, Return to Zork, Zork Nemesis and the Z-machine games play as they do in the window.
[ROADMAP.md](ROADMAP.md) has the stages, what is in scope and what is not.

## Known limitations

- **Grand Inquisitor's DVD movies** play in their low resolution: the DVD's high-resolution MPEG-2
  movies need an MPEG-2 and AC-3 decoder, which ScummVM itself takes from libraries and goes
  without when they are absent.
- **The other MADE games** (The Manhole, Leather Goddesses of Phobos 2, Rodney's Funscreen, the
  Richard Scarry discs) are not played: GUE is for the Zork games.
- **Return to Zork's floppy release and demo** are recognised, but have not been played: only its
  CD releases have.
- **Grand Inquisitor in the browser**: its DVD image (4.6 GB) is more than the page can hold, and
  the page refuses it; it plays in the window. Reading its files as the game asks for them is
  planned.
- **The browser** has no touch input, so the page wants a desktop's keyboard and mouse.
- **The Z-Vision games' panoramas** can differ from one system to another in a few pixels, by a
  few shades: they are warped with the system's own floating-point maths, whose last digits
  differ between Windows, Linux and macOS. Everything else GUE draws and plays is the same, to the
  byte.

## Building

Needs the .NET 10 SDK.

```
dotnet build
dotnet test
dotnet run --project src/Gue.Player -- <game folder> --list
dotnet run --project src/Gue.Player -- <story file, such as zork1.z3>
```

Tests that need game data look in `GUE_GAMES`, or in a `_gue/_games` folder above the build
output, and the Z-machine's in `GUE_ZCODE` or `_gue/_zcode`; they pass trivially when it is
absent.

A tag (`v1.1.0`) publishes the packages to nuget.org and makes the tag's GitHub release, with its
notes from `PackageReleaseNotes` and the four players attached, built by
`.github/workflows/players.yml` on Windows and Linux (the macOS ones too, signed for Apple silicon
by the .NET SDK there).
The same tag publishes the browser page to GitHub Pages (`.github/workflows/pages.yml`), compiled
ahead of time.

## Author

<p align="center">
  Made with 🤍 by <a href="https://github.com/jeffnyman">Jeff Nyman</a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/C%23-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt="C#">
</p>

<p align="center">
  <a href="https://testerstories.com" target="_blank" >
    <img src="https://img.shields.io/badge/Website-Jeff%20Nyman-000000?style=social&logo=wordpress" alt="Website - Jeff Nyman">
  </a>
</p>
<p align="center">
  <a href="https://www.linkedin.com/in/jeffnyman/" target="_blank" >
    <img src="https://img.shields.io/badge/LinkedIn-Jeff%20Nyman-0A66C2?style=social&logo=linkedin" alt="LinkedIn - Jeff Nyman">
  </a>
</p>

## Doxazein (δοξάζειν)

<p align="center">
  חֶסֶד וֶאֱמֶת אַל־יַעַזְבֻךָ קָשְׁרֵם עַל־גַּרְגְּרֹתֶיךָ כָּתְבֵם עַל־לוּחַ לִבֶּךָ
</p>

<p align="center">
"Let not mercy and truth forsake thee:<br>
bind them about thy neck;<br>
write them upon the table of thine heart."<br>
<em>Proverbs 3:3</em>
</p>

## License

**GUE**, The Great Underground Emulator\
Copyright (C) 2026 [Jeff Nyman][owner]

[![GNU General Public License version 3](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/gplv3-127x51.png)][GNU General Public License]

> This program is free software: you can redistribute it and/or modify
> it under the terms of the [GNU General Public License] as published by
> the Free Software Foundation, either version 3 of the License, or
> (at your option) any later version.
>
> This program is distributed in the hope that it will be useful,
> but WITHOUT ANY WARRANTY; without even the implied warranty of
> MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
> [GNU General Public License] for more details.

[owner]: https://github.com/jeffnyman
[GNU General Public License]: https://www.gnu.org/licenses/gpl-3.0.en.html

Portions derived from ScummVM, copyright the ScummVM Team. The Z-Machine interpreter began as
[Rezrov](https://github.com/jeffnyman/rezrov), by the same author, and is under the GPL with the
rest of GUE. The Liberation fonts are under the SIL Open Font License.
