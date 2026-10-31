# GUE

The Great Underground Emulator: a C# implementation of the engines behind the Zork games. It is
a limited port of ScummVM's `engines/made` (Return to Zork) and `engines/zvision` (Zork Nemesis
and Zork: Grand Inquisitor), and carries a Z-machine interpreter for Infocom's text games (the
Zork trilogy, the Enchanter trilogy, Wishbringer, Beyond Zork, Zork Zero and Zork: The
Undiscovered Underground), copied from [Rezrov](https://github.com/jeffnyman/rezrov). Its host
contract and SDL host started as copies of [Daventry](https://github.com/jeffnyman/daventry)'s,
but GUE depends on neither project and each evolves separately.

GUE is not a ScummVM fork.

## Status

The three graphical games play in the window, with their saves. The Z-machine games play in the
window too, versions 1 to 6, with Beyond Zork's and Zork Zero's pictures and the mouse.
[ROADMAP.md](ROADMAP.md) has the stages, what is in scope and what is not.

## Building

Needs the .NET 10 SDK.

```
dotnet build
dotnet test
dotnet run --project src/Gue.Player -- <game folder> --list
dotnet run --project src/Gue.Player -- <story file, such as zork1.z3>
```

A Windows icon (`.ico`) in the game's folder, or the story file's, is shown as the window's
icon; for a disc image, the icon of the same name beside it, `ZGI_DVD.ico` for `ZGI_DVD.iso`.

Tests that need game data look in `GUE_GAMES`, or in a `_gue/_games` folder above the build
output, and the Z-machine's in `GUE_ZCODE` or `_gue/_zcode`; they pass trivially when it is
absent.

## License

GPL-3.0-or-later, as ScummVM. Portions derived from ScummVM, copyright the ScummVM Team. The
Z-machine interpreter is copied from Rezrov, under the MIT license (`src/Gue.ZMachine/LICENSE`).
The Liberation fonts are under the SIL Open Font License.
