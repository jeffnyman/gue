![GUE](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/gue-title-small.png)

[![Build](https://img.shields.io/github/actions/workflow/status/jeffnyman/gue/build.yml?branch=main&style=for-the-badge&label=build)](https://github.com/jeffnyman/gue/actions/workflows/build.yml)
[![NuGet](https://img.shields.io/nuget/vpre/Gue.Player?style=for-the-badge&label=nuget)](https://www.nuget.org/packages/Gue.Player)

✨ *Long live the classics.*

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

**Return to Zork (MADE, 1993)**

| West of House, as the opening recalls it | The opening, in live action | The Valley of the Vultures |
|---|---|---|
| ![West of House, as the opening recalls it](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/rtz-west-of-house.png) | ![The opening, in live action](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/rtz-arch.png) | ![The Valley of the Vultures](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/rtz-path.png) |

**Zork Nemesis (Z-Vision, 1996)**

| The title | The opening | The Temple |
|---|---|---|
| ![The title](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/znemesis-title.png) | ![The opening](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/znemesis-stone.png) | ![The Temple](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/znemesis-temple.png) |

**Zork: Grand Inquisitor (Z-Vision, 1997)**

| The opening's newsreel | The condemned White House | Port Foozle at curfew |
|---|---|---|
| ![The opening's newsreel](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zgi-newspaper.png) | ![The condemned White House](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zgi-white-house.png) | ![Port Foozle at curfew](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zgi-dusk.png) |

**Infocom's Z-machine games**

| Zork I (1980) | Beyond Zork (1987) | Zork Zero (1988) |
|---|---|---|
| ![Zork I (1980)](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zork1-west-of-house.png) | ![Beyond Zork (1987)](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/beyondzork-hilltop.png) | ![Zork Zero (1988)](https://raw.githubusercontent.com/jeffnyman/gue/main/assets/screenshots/zork0-banquet-hall.png) |

## Status

The three graphical games play in the window, with their saves. The Z-machine games play in the
window too, versions 1 to 6, with Beyond Zork's and Zork Zero's pictures and the mouse.
[ROADMAP.md](https://github.com/jeffnyman/gue/blob/main/ROADMAP.md) has the stages, what is in scope and what is not.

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

Made with 🤍 by [Jeff Nyman](https://github.com/jeffnyman): [website](https://testerstories.com), [LinkedIn](https://www.linkedin.com/in/jeffnyman/).

## Doxazein (δοξάζειν)

> חֶסֶד וֶאֱמֶת אַל־יַעַזְבֻךָ קָשְׁרֵם עַל־גַּרְגְּרֹתֶיךָ כָּתְבֵם עַל־לוּחַ לִבֶּךָ
>
> "Let not mercy and truth forsake thee:\
> bind them about thy neck;\
> write them upon the table of thine heart."
>
> *Proverbs 3:3*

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
