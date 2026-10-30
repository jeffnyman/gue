# GUE roadmap

What is done, what is open and what comes next. GUE (the Great Underground Emulator) is a limited
C# port of two ScummVM engines: MADE, for Return to Zork, and ZVISION, for Zork Nemesis and Zork:
Grand Inquisitor. Source references are to the ScummVM checkout (`_scummvm/engines/made`,
`_scummvm/engines/zvision`, and the shared `video`, `image` and `audio` directories).

## Scope

- **In:** Return to Zork (DOS CD, every release in ScummVM's table; floppy and demo detected).
  Zork Nemesis and Zork: Grand Inquisitor (DOS/Windows CD data, and the DVD's data with its
  low-resolution movies).
- **Out:** the other MADE games (The Manhole, Leather Goddesses of Phobos 2, Rodney's Funscreen,
  the Richard Scarry discs), and ZGI DVD's hi-res MPEG-2 movies. ScummVM itself hands those to
  libmpeg2 and liba52 and turns the option off without them (`zvision/zvision.cpp`, `USE_MPEG2`).
  A managed MPEG-2 and AC-3 decoder would be a project of its own.

## Shared foundations

GUE stands alone: it takes no package or project reference to Daventry or Maniacal. The host
contract and SDL host were copied from Daventry (0.2.0-alpha) and renamed. From here on they
belong to GUE, and a fix in one project does not reach the other on its own.

- `Gue.Core` (from `Daventry.Core`): `Engine`, `IHost`, `IEngineProvider`, `EngineRegistry`,
  game containers, `Surface8`/`Surface32`, `ITrueColorGraphicsDriver`, `HeadlessHost`,
  `PngWriter`, `Md5`, save stores, input. Left out: Apple II disk images, the SCI save patterns,
  Sha1, and the browser host's scheduling, none of which GUE uses.
- `Gue.Host.Sdl` (from `Daventry.Host.Sdl`): window, input and audio for the `gue` player.
- `Gue.Audio`: not yet created. M4 brings it in, copied from Daventry as needed: the mixer, the
  DOSBox OPL core (in Daventry it lives in `Daventry.Sci/Sound`) for AdLib, and the MT-32
  emulator (Munt port) and MeltySynth General MIDI if MT-32 and GM music are wanted.
- **FLAC and Ogg Vorbis:** Return to Zork's CD audio is in `TrackNN.flac` files (and `rtz_NN.ogg`
  in the DOS folder). Daventry has no decoder for either. A FLAC decoder is a few hundred lines to
  write; for Vorbis, NVorbis is the usual managed choice.

## Status

| Area | Where it stands | Main open items |
|---|---|---|
| Solution | `Gue.Core`, `Gue.Host.Sdl`, `Gue.Made`, `Gue.Player` (`gue`), `Gue.Made.Tests`; builds warning-free. | CI, packaging. |
| MADE detection | ScummVM's Return to Zork table ported; finds the game in `_gue/_games/return-to-zork/scummvm`. | Nothing. |
| MADE resources | Archive index, pictures, animations, fonts, menus, `.red` unpacking; every resource in the RTZ archive decodes. | Sounds (raw until M4). |
| MADE engine | Opens the data files and the resource archive, then quits. | M2 onward. |
| ZVISION | Not started. | Everything below. |

## Game data

- `return-to-zork/`: a DOS install; `RTZCD.DAT` (V1.1 installed CD) without `RTZCD.PRJ`, which
  stayed on the CD. Not runnable by itself. Detection requires the PRJ, so it moves on to the
  subfolder.
- `return-to-zork/scummvm/`: the CD as ScummVM wants it: `RTZCD.DAT` (V1.1), `RTZCD.PRJ`
  (43 MB of resources), `RTZCD.RED` (a V1.0 packed database, so it is detected a second time),
  89 `.PMV` movies, CD audio as `Track01-25.flac`.
- `zork-nemesis/`: the full game (3.3 GB) with `ZNEMSCR/*.ZFS` archives and, under `scummvm/`, the
  Liberation TrueType fonts ScummVM substitutes for the Windows fonts.
- `ZGI_DVD.iso` (4.6 GB): Grand Inquisitor DVD, with Nemesis on it as well.

Tests find the data through the `GUE_GAMES` environment variable or a `_gue/_games` folder above
the test binaries, and return early when it is absent.

## MADE stages (Return to Zork)

About 10,400 lines of C++ in one directory. Each stage ends with headless checks against the real
data.

### M0. Skeleton and detection: done

- `Detection/`: port of `detection_tables.h` (RTZ rows only) and ScummVM's 5,000-byte MD5 match.
- `MadeEngine.DataFiles`: the database and resource files `MadeEngine::run` opens per release.
- `gue <folder> --list` prints what it finds.

### M1. Resources: done

- Source: `resource.cpp/h` (595 + 269), `redreader.cpp/h` (447 + 107), `graphics.cpp/h` (347 + 54).
- The PRJ index and resource slots, the resource types (`FLEX` pictures, `ANIM`, `SNDS`, `MENU`,
  `FONT`, `XMID`, `MIDI`), the cache.
- `RedReader`: the LZH-style unpacker for `.red` files, for the compressed CD releases.
- Picture and animation decompression (`decompressImage`).
- Ported: `Resources/ResourceReader` (the V2 archive only; The Manhole's V1 block files are out
  of scope), the picture, animation, menu, font and generic resources, `Resources/RedReader` with
  the decoding half of the LZH decompressor, and `Graphics/ImageDecoder` (pictures, delta frames,
  and the PMV frame decoder with its RLE streams, for M5).
- Sounds stay raw bytes (`GenericResource`) until M4 ports `decompressSound`.
- Checked: `tools/MadeDump` writes every picture, animation frame, font and string table: 1,783
  pictures, 246 animations, 29 fonts and 49 menus, with no decode errors; backgrounds and fonts
  checked by eye. Unpacking `rtzcd.dat` from the CD's `RTZCD.RED` gives the MD5 ScummVM's table
  has for V1.0. Synthetic tests cover the block commands, delta frames and RLE.
- Differences from ScummVM: reads past the end of a pixel or mask stream give zero rather than
  whatever memory followed; the cache forgets everything when it passes its budget, as the
  garbage collector keeps anything still in use.

### M2. Database and script interpreter

- Source: `database.cpp/h` (944 + 215, RTZ uses `GameDatabaseV3`), `script.cpp/h` (825 + 191),
  `scriptfuncs.cpp/h` (1,239 + 187).
- Objects, variables and the bytecode VM, then the kernel functions. Ported with logging stubs
  first, so the game runs as far as it can before the screen exists.
- Check: a headless trace of the opening's script calls, compared against ScummVM's debug output.

### M3. Screen, input and the first scene

- Source: `screen.cpp/h` (993 + 238), `screenfx.cpp/h` (543 + 88), the event handling in
  `made.cpp`.
- Channels, sprites, text and fonts, the clip area, palette transitions, the mouse.
- 320x200 with a 256-colour palette: `Surface8` and Daventry's palette path.
- Check: headless screenshots of the title and the first location; scripted clicks through the
  opening.

### M4. Sound and music

- Source: `sound.cpp/h` (282 + 74), `music.cpp/h` (231 + 112), the CD functions in
  `scriptfuncs.cpp`.
- Digital samples (with `decompressSound`), XMIDI through the MADE AdLib driver (needs OPL, see
  Shared foundations), MT-32 and General MIDI through `Daventry.Audio`.
- CD audio from the FLAC tracks, and the intro's digital music option
  (`GAMEOPTION_INTRO_MUSIC_DIGITAL`).
- Check: WAV captures of the intro against ScummVM's.

### M5. PMV video

- Source: `pmvplayer.cpp/h` (458 + 86).
- Frames reuse the picture decompressor from M1; audio chunks go to the mixer.
- Check: frame hashes from a few movies; the full intro played headless.

### M6. Saves and play-through

- Source: the save code in `database.cpp`, the RTZ save screens in `made.cpp`.
- A save format ScummVM can read, if that is practical (Daventry managed it for AGI, SCI and ADL).
- Check: scripted headless runs along a walkthrough, kept as regression tests; then play in the
  window.

## ZVISION stages (Zork Nemesis, then Zork: Grand Inquisitor)

About 20,000 lines of C++ split into subsystems, plus TrueMotion 1 from the shared image codecs.
The project becomes `Gue.ZVision`, registered in the same `gue` player. Nemesis comes first, since
its data is already on disk.

### Z0. Data access

- Source: `file/zfs_archive.cpp`, `file/lzss_read_stream.cpp`, `file/file_manager.cpp`,
  `detection_tables.h`.
- ZFS archives and LZSS, the search paths the games' INI files list.
- An ISO 9660 reader (or a one-off extraction tool) for `ZGI_DVD.iso`, so the 4.6 GB image is not
  read on every run.

### Z1. Scripts

- Source: `scripting/scr_file_handling.cpp`, `script_manager.cpp`, `actions.cpp`, `puzzle.h`.
- The text script language: puzzles, criteria, results, the state table, location changes.
- Check: parse every script in both games without an unknown token.

### Z2. Rendering

- Source: `graphics/render_manager.cpp`, `render_table.cpp`, `graphics/effects/`, `cursors/`.
- 640x480 true colour (`ITrueColorGraphicsDriver`), the panorama and tilt warp tables, the
  background scroll, cursors.
- The per-frame warp is the hot path. Profile it early, especially if a browser host follows.
- Check: headless screenshots of the first locations of each game.

### Z3. Controls

- Source: `scripting/controls/` (fist, hotmov, input, lever, paint, push toggle, safe, save,
  slot, titler) and `scripting/effects/`.
- Each is small, but only play shows they are right. They are ported one at a time, as the
  walkthroughs reach them.

### Z4. Sound

- Source: `sound/zork_raw.cpp` (the games' ADPCM), `sound/midi.cpp`, `sound/volume_manager.cpp`.

### Z5. Video

- Source: `video/rlf_decoder.cpp` (the games' own animation format), `video/zork_avi_decoder.cpp`,
  and from the shared code `video/avi_decoder.cpp` and `image/codecs/truemotion1.cpp`.
- AVI with Duck TrueMotion 1 video and zork-raw audio. The DVD's MPEG-2 movies are out of scope.
  The engine keeps the low-res option, as ScummVM does without libmpeg2.

### Z6. Text, menus and saves

- Source: `text/` (string manager, subtitles, the text styling), `scripting/menu.cpp`,
  `scripting/inventory.cpp`, `file/save_manager.cpp`.
- **Risk:** ScummVM draws text with FreeType from TrueType fonts (`text/truetype_font.cpp`). GUE
  needs a managed TrueType rasterizer, either a small one of its own for the glyph outlines the
  Liberation fonts use, or a package. This is the second-largest unknown after video.

## Later

- A browser host, modelled on Daventry's `Host.Browser`, once the SDL player is solid. It would
  bring back the scheduling pieces left out of `Gue.Core`.
- CI and NuGet packages on Daventry's workflows.
