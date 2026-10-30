# GUE

The Great Underground Emulator: a C# implementation of the engines behind Activision's graphical
Zork games. It is a limited port of ScummVM's `engines/made` (Return to Zork) and
`engines/zvision` (Zork Nemesis and Zork: Grand Inquisitor). Its host contract and SDL host
started as copies of [Daventry](https://github.com/jeffnyman/daventry)'s, but GUE does not
depend on Daventry and the two evolve separately.

GUE is not a ScummVM fork and runs only those three games.

## Status

Early. Return to Zork is detected (ScummVM's full table for it); the MADE interpreter itself is
not ported yet. [ROADMAP.md](ROADMAP.md) has the stages, what is in scope and what is not.

## Building

Needs the .NET 10 SDK.

```
dotnet build
dotnet test
dotnet run --project src/Gue.Player -- <game folder> --list
```

Tests that need game data look in `GUE_GAMES`, or in a `_gue/_games` folder above the build
output, and pass trivially when it is absent.

## License

GPL-3.0-or-later, as ScummVM. Portions derived from ScummVM, copyright the ScummVM Team.
