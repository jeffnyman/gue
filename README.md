<h1 align="center">
  <img src="https://raw.githubusercontent.com/jeffnyman/gue/main/assets/gue-title.png" width="380" alt="GUE">
</h1>

<p align="center">
  <a href="https://github.com/jeffnyman/gue/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/jeffnyman/gue/build.yml?branch=main&style=for-the-badge&label=build" alt="Build"></a>
  <a href="https://www.nuget.org/packages/Gue.Player"><img src="https://img.shields.io/nuget/vpre/Gue.Player?style=for-the-badge&label=nuget" alt="NuGet"></a>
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

Tests that need game data look in `GUE_GAMES`, or in a `_gue/_games` folder above the build
output, and the Z-machine's in `GUE_ZCODE` or `_gue/_zcode`; they pass trivially when it is
absent.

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

Portions derived from ScummVM, copyright the ScummVM Team. The Z-Machine interpreter is copied
from [Rezrov](https://github.com/jeffnyman/rezrov), under the MIT license (`src/Gue.ZMachine/LICENSE`).
The Liberation fonts are under the SIL Open Font License.
