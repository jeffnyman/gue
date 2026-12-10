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
  `PngWriter`, `Md5` and `Sha1`, save stores, input, and `FrameScheduler` with `NoSynchronizationContext`,
  which let the interpreter's blocking waits run as awaits inside a tick-driven engine. Left out:
  Apple II disk images and the SCI save patterns, which GUE does not use.
- `Gue.Host.Sdl` (from `Daventry.Host.Sdl`): window, input and audio for the `gue` player.
- `Gue.Audio`: `Mixer`, `ClockedSource` and `WavWriter` from Daventry; GUE's own `SampleStream`,
  `PcmStream`, `AudioChannel` (a ScummVM sound handle: rate conversion, volume, elapsed time) and
  `FlacStream`, a FLAC decoder written from the specification; `QueuingStream` for movie sound
  (with ScummVM's end-of-data check);
  channel balance and pausing (ScummVM's `setChannelBalance` and `pauseAll`).
  `Opl/`: Daventry's DOSBox OPL core (from `Daventry.Sci/Sound`), its wrapper redone after
  ScummVM's `softsynth/opl/dosbox.cpp` to add OPL3. `Midi/`: ScummVM's MIDI parser, XMIDI parser
  and Miles AdLib driver, and `XmidiAdLibPlayer`; ScummVM's General MIDI AdLib driver
  (`audio/adlib.cpp`, OPL2 only) as `AdLibMidiPlayer`, for Nemesis's MIDI notes. `Mt32/`: Daventry's port of Munt, the MT-32
  emulator (with `Gue.Core`'s `Sha1`, which identifies the ROMs). Not copied: MeltySynth, which
  only a General MIDI route would need.
- **Ogg Vorbis:** not needed. The `rtz_NN.ogg` files in the DOS folder are for DOSBox; the
  ScummVM folder has the tracks as FLAC.

## Status

| Area | Where it stands | Main open items |
|---|---|---|
| Solution | `Gue.Core`, `Gue.Audio`, `Gue.Host.Sdl`, `Gue.Made`, `Gue.ZVision`, `Gue.ZMachine`, `Gue.Player` (`gue`), the tests and dump tools; builds warning-free. CI on Windows, Linux and macOS; NuGet packages published from a tag, as Maniacal's; 1.0.0 on nuget.org, with players for each platform on the GitHub releases. | The browser host (see "Browser host stages"). |
| MADE detection | ScummVM's Return to Zork table ported; finds the game in `_gue/_games/return-to-zork/scummvm`. | Nothing. |
| MADE resources | Archive index, pictures, animations, fonts, menus, sounds, music, `.red` unpacking; every resource in the RTZ archive decodes. | Nothing. |
| MADE engine | Database, interpreter, kernel functions, screen and visual effects, digital sound and voices, CD audio, PMV movies, AdLib and MT-32 music, saves through the game's screens. Plays in the window. | Nothing known. |
| ZVISION | Z0 to Z6 done, with a walkthrough test: detection and data access (both games from a folder or the DVD image), the scripts, the screen (panoramas, tilts, turning, cursors, region effects), the controls, the sound, the RLF and AVI animations and videos, the text and subtitles in TrueType fonts, the menus, and saves in ScummVM's format through the games' own screens. | Nothing known. |
| Z-MACHINE | ZM0 to ZM3 done: Rezrov's interpreter copied in with its tests, every story in `_gue/_zcode` detected and played in the window with saves: versions 1 to 5, Beyond Zork with its title, map, colours and mouse, and Zork Zero with its pictures, windows and mouse; and a text-only transcript. | Nothing known. |
| Browser host | B0 to B5 done: the page, compiled ahead of time, plays Return to Zork, Zork Nemesis and the Infocom stories, keeps games and saves; `Gue.Host.Browser` is the eighth package, and the page goes to GitHub Pages with each release; see "Browser host stages". | Pages to be switched on in the repository's settings, then a v1.1.0 tag; Grand Inquisitor later, in B6. |

## Game data

- `return-to-zork/`: a DOS install; `RTZCD.DAT` (V1.1 installed CD) without `RTZCD.PRJ`, which
  stayed on the CD. Not runnable by itself. Detection requires the PRJ, so it moves on to the
  subfolder.
- `return-to-zork/scummvm/`: the CD as ScummVM wants it: `RTZCD.DAT` (V1.1), `RTZCD.PRJ`
  (43 MB of resources), `RTZCD.RED` (a V1.0 packed database, so it is detected a second time),
  89 `.PMV` movies, CD audio as `Track01-25.flac`.
- `zork-nemesis/`: a DOS install with `ZNEMSCR/*.ZFS` and `NEMESIS.ZIX`, its art still on the CD
  images in `cd/`, so not runnable by itself: detection moves on to `scummvm/`, the game as the
  Grand Inquisitor DVD carries it (`znemscr/medium.zix`, `zassets`, `Disc2`, `Disc3`), with the
  Liberation TrueType fonts ScummVM substitutes for the Windows fonts.
- `ZGI_DVD.iso` (4.6 GB): the Grand Inquisitor DVD (ISO 9660 with a UDF bridge), with Grand
  Inquisitor in `ZGI/zgi_e` (art in `ZGI/zassetsc`, `ZGI/zassetse`, MPEG-2 movies in
  `ZGI/eng_mpeg`) and Nemesis in `Znemesis/nemesis` (art in `Znemesis/zassets` and `Disc2`,
  `Disc3`). `gue` and the tools read it in place.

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

### M2 and M3. Database, interpreter, screen and the first scene: done

Done as one stage: the scripts read the screen's sprite channels back (`placeSprite` returns a
channel, `getChannelState` asks after one), so a stubbed screen would have made the trace mean little.

- Source: `database.cpp/h` (`GameDatabaseV3`), `script.cpp/h`, `scriptfuncs.cpp/h`,
  `screen.cpp/h`, `screenfx.cpp/h`, the timers and event handling in `made.cpp`.
- Ported: `Database/GameDatabase` (objects as views into the game state or their own bytes;
  ScummVM's `int16*` property pointers become buffer and offset), `Script/ScriptInterpreter`,
  `Script/ScriptFunctions` (the table Return to Zork uses), `Graphics/Screen` (background and
  work screens, sprite channels, clip and exclude areas, text with outline and drop shadow, the
  display and its palette, a software cursor), `Graphics/ScreenEffects` (all 21 effects and the
  flash), timers, events and the keymapper keys (F1 to F4, arrows) in `MadeEngine`.
- Blocking: ScummVM runs the main script to the end in one call and sleeps inside it. Here the
  interpreter is async: `updateScreenAndWait` awaits the engine's `FrameScheduler`, and the
  engine resumes it from `Tick`. Only kernel functions that wait (`sfPollEvent`, `sfShowPage`,
  `sfUpdateSprites`, `sfFlashScreen`) and the pause every 500 opcodes take the async path.
- Saves: the `SGAM` format, written through the host's save store as `rtz.NNN`; reads ScummVM's
  gzip-wrapped saves too.
- Stubs until M4 and M5: sound, voices, music, CD audio and movies log and report what a silent
  machine would (no sound playing, CD stopped, movie finished).
- Not ported: text to speech; the version 2 games' screen mask and sprite list.
- Checked: the opening runs headless (`gue <folder> --headless N --shots DIR --trace`): black,
  the INFOCOM logo with its flashes, the fade, "The Art of Adventure", then the credits over the
  Valley of the Vultures and play, with the vulture and the birds animating. A scripted click on
  the vulture opens the action diamond. Tests: hand-assembled scripts (arithmetic, calls,
  arguments, kernel calls), printf formatting, the logo frame equal to picture 1319 pixel for
  pixel, and a save round trip on the real database.
- Differences from ScummVM: text drawn past a surface's edge is dropped instead of written past
  it; `cmd_save`/`cmd_restore` (version 2 file name strings) return failure.
- `gue` gained headless options: `--headless`, `--screenshot`, `--shots`, `--click`, `--trace`.

### M4. Sound and music: done

- Done: `Sound/SoundDecoder` (`decompressSound`: silence, repeat, raw and 2, 4 and 16-step delta
  chunks, half and quarter length chunks, the energy table that moves the mouths) and the sound
  resource; `sfPlaySound`, `sfPlayVoice`, `sfSoundPlaying` (with ScummVM's 100 ms early end for
  looped sounds), `sfStopSound`, `sfGetSoundEnergy`, `sfSetSoundVolume`, and the auto-stop on
  screen clear. CD audio: `sfPlayCd` plays `trackNN.flac` (the names ScummVM's CD manager tries),
  `sfStopCd`, `sfGetCdStatus`, `sfGetCdTime`.
- Checked: `tools/MadeDump` writes all 1,249 sounds as WAV with plausible levels and the zero
  crossing rates of real audio rather than noise; all 25 CD tracks decode to exactly the audio
  their encoder hashed (the STREAMINFO MD5); a headless recording (`gue --wav`) of the first two
  minutes has the logo's sound and the valley's at the right times; tests cover the decoder's
  chunk types, the channel's rate conversion and timing, a CD track played by a script, and the
  logo's sound in the real game.
- Music: `Sound/MusicPlayer` (ScummVM's `DOSMusicPlayer` with an AdLib) plays the XMIDI
  resources through the Miles AdLib driver with the game's own instrument bank, SAMPLE.AD
  unpacked from `rtzcd.red` (or the file beside the game), on an emulated OPL3, as ScummVM's
  default emulator gives. `sfPlayMusic`, `sfStopMusic`, `sfIsMusicPlaying`, `sfLoadMusic`, and
  `sfGetSynthType` answering AdLib. Ported in `Gue.Audio`: `audio/midiparser.cpp`,
  `audio/midiparser_xmidi.cpp` and `audio/miles_adlib.cpp` (with the parts of the multisource
  driver it uses: source 0, user volume scaling, the timer). The parser's timer runs off the
  rendered samples, every 4 ms of audio, so the tempo does not depend on the host's buffers.
- Music volume: ScummVM scales music at the OPL registers by its music volume (192) and sound
  effects in its mixer by the same; GUE's host applies its 192 to the whole mix, so the driver
  is left unscaled and the balance is the same.
- Checked: SAMPLE.AD gives 256 instruments (128 melodic, 128 percussion); music 135 parses as
  one track at 60 ticks a beat; rendered music is neither silent nor clipped, the same with 64
  and 8,192-frame buffers; a note's pitch checked against 440 Hz; in the game, the music the
  scripts start is played once and reported as playing, where before it was asked for again and
  again. Tests cover the XMIDI delta and duration coding, FOR/NEXT loops, notes off and sustain
  off on unload, pause and resume, and the timer rate.
- Differences from ScummVM: OPL output saturates instead of wrapping; malformed XMIDI fails to
  load (and an event past the end stops the music) where ScummVM would read past the buffer.
- Not ported: OPL3 four-operator voices, which ScummVM does not have either.
- MT-32 music (added after M6): with `gue --mt32-roms FOLDER` (and `--mt32-model cm32l|mt32`
  when the folder has both) the music plays on an emulated MT-32 or CM-32L, the device ScummVM
  prefers for this game, and `sfGetSynthType` answers MT-32. The ROMs are recognised by their
  SHA-1, whatever the files are called. Ported in `Gue.Audio/Midi`: `audio/miles_midi.cpp` on
  `audio/mt32gm.cpp` on `audio/mididrv_ms.cpp`, for what Return to Zork reaches (one source,
  Miles version 2, a native MT-32: the reset, part assignment, partial reserve and reverb set-up,
  channel locking, the SysEx controllers, source and user volume), and the
  `MidiDriver_Emulated` timer, 250 Hz off the rendered samples, in `XmidiMt32Player`. The XMIDI
  parser now hands TIMB chunks to the driver, as ScummVM's does; with no SAMPLE.MT instrument
  file (MADE passes none) no custom timbre is installed. When the game ends the LCD says "Return
  To Zork Soon!", as ScummVM's `DOSMusicPlayer::close` has it.
- MT-32 SysEx delays: ScummVM waits after each SysEx on the calling thread, but its emulator
  applies a SysEx at once, so the waits are left out; the delays the SysEx queue and the parser
  count in timer ticks are kept.
- Checked (MT-32): the system area reads back the set-up the driver sent; the LCD shows the
  banner and the goodbye; all 206 XMIDI resources play neither silent nor clipped and leave no
  channel locked (a one-off sweep); music 114 renders the same with 64 and 8,192-frame buffers;
  in the game, music 114 starts after the intro at 123 s and plays on the MT-32. Tests find the
  ROMs through `GUE_MT32_ROMS` or a `_mt32-roms` folder above the test binaries.

### M5. PMV video: done

- Source: `pmvplayer.cpp/h`.
- Ported: `Video/PmvDecoder` (the MOVE/MHED/MFRM container, per-frame sound through the M4
  decoder with its state carried across frames, palette runs, images through the M1 movie block
  decoder, deltas over the previous frame) and `Video/PmvPlayer` (frames centred on the display
  at the movie's rate, sound queued frame by frame on its own channel, every other sound stopped
  first as ScummVM's stopAll, Escape to cut it short). `sfPlayMovie` hides the cursor and
  returns -1 for a movie played out, 0 for one cut short. `Gue.Audio` gained `QueuingStream` and
  `Mixer.StopAll`.
- Checked: all 84 movies decode to their last frame; the intro (FINTRO00.PMV, 1,047 frames at
  10 fps, 104.7 s) plays headless from 18.9 s with continuous sound to about 122 s, its frames
  checked by eye (the text adventure's "Behind House" and "West of House", the white house, the
  flyover); a test presses Escape during the intro and sees the script carry on within a second.
- Not ported: `sfMovieCall` (the Richard Scarry discs only) and the text to speech of the
  intro's lines.

### M6. Saves and play-through: done

- Saves: the game's F2 and F3 screens save and load through `sfSaveGame`, `sfLoadGame` and
  `sfGetGameDescription` (save version 623 for this release), as `rtz.NNN` in ScummVM's format
  ("SGAM", size, version, 64-byte description, game state). GUE writes them plain and reads
  ScummVM's gzip-wrapped ones too. ScummVM's MADE engine has no launcher save list or
  load-on-start, so carrying a save over is copying the file: GUE's are in
  `%APPDATA%\gue\saves\rtz`, ScummVM's in its "Saved games" folder, named after the target
  (`rtz` unless ScummVM chose another ID when the game was added).
- `gue` gained `--key` and `--saves` for headless runs.
- Checked: `WalkthroughTests` plays headless from the start: the intro movie at 19 s for its
  104.7 s, the credits, the first cutscene, and play in the valley at 203 s; then F2, a click on
  slot 1, a typed name and "save" write rtz.001 with that name; a new game, F3, slot 1 and "load"
  read it back and play goes on. Each run is about 4 s.
- `SweepTests` go through the game a piece at a time, as it has no rooms the engine knows of:
  every function of its program decoded by ScummVM's operand table (4,135 code objects, 144,921
  instructions, ending exactly where they should), none using an opcode the interpreter leaves
  out or one of the kernel functions only the other MADE games call (75 of the 100 are used);
  every sound decoded (1,249, the other 188 slots empty); every piece of music played on the
  AdLib (206, 36 slots empty). With the earlier tests, every picture, animation, font, menu and
  movie decodes too. It found nothing.
- Not pursued: a longer walkthrough (the sweeps cover the game's content; a walk would add only
  the order it is played in), and carrying a save to ScummVM and back (the format follows
  ScummVM's code, and ScummVM itself is not used as a check).

## ZVISION stages (Zork Nemesis, then Zork: Grand Inquisitor)

About 20,000 lines of C++ split into subsystems, plus TrueMotion 1 from the shared image codecs.
The project becomes `Gue.ZVision`, registered in the same `gue` player. Nemesis comes first, since
its data is already on disk.

### Z0. Data access: done

- Source: `file/zfs_archive.cpp`, `file/lzss_read_stream.cpp`, `file/file_manager.cpp`,
  `ZVision::initializePath`, `detection_tables.h`, `detection.cpp`.
- Ported: `Detection/` (every row but the unsupported Nemesis Mac one; the MD5 of the first 5,000
  bytes and the size, files also looked for in `znemscr` and `taunts` as the directory globs do,
  the rows checking the most files preferred), `Files/ZfsArchive` (the chained header blocks, the
  four-byte XOR), `Files/LzssReadStream`, and `Files/GameFiles`: ScummVM's flat `SearchMan` as
  `initializePath` and `FileManager::loadZix` fill it (the game folder, `addon`, `znemscr`,
  `FONTS`, the folders and archives the ZIX index lists, the files it lists checked, the `.src`
  alternatives of Grand Inquisitor's sounds, the workaround for the Nemesis DVD's index).
- `Gue.Core` gained `IsoGameContainer` (the ISO 9660 tree of a disc image, read in place through
  `WindowStream`), `EngineRegistry.DetectAt` (a folder, or every game on an `.iso`) and
  `DetectAllInContainer`, and access to the whole tree behind a detected folder
  (`SubfolderGameContainer.Tree`, a deeper `DirectoryGameContainer`).
- The index names folders as they were on the discs. ScummVM drops "znemesis\" or "zgi\" and
  looks under the game folder; when that finds nothing, GUE also looks from the top of the tree,
  which is where they are on the DVD image. Detection requires every folder the index lists, so a
  Nemesis install whose art is on its CDs is passed over for a copy that has it.
- `gue` takes an `.iso` as well as a folder and `--game ID` to choose between the games on it;
  for now the Z-Vision engine opens the game's files and shows an empty 640x480 screen.
- `tools/ZVisionDump` lists and extracts the files a game sees, with where each is found, and
  writes the LZSS-packed TGZ images as PNG.
- Checked: Nemesis from `scummvm/` and both games from the DVD image find every folder and file
  their index lists; all 1,469 files in Nemesis's archives read; the dump writes 1,975 Nemesis and
  2,304 Grand Inquisitor images, checked by eye (panoramas come out on their side, as stored).
  Tests cover LZSS (literals, the space-filled window, overlapping copies, lengths), ZFS (blocks,
  XOR, empty entries), the ISO reader on a hand-built image, and the search order, the disc-root
  fallback, the excluded files and the `.src` alternatives on a hand-built disc.

### Z1. Scripts: done

- Source: `scripting/scr_file_handling.cpp`, `script_manager.cpp`, `actions.cpp`, `puzzle.h`,
  `inventory.cpp`, `control.cpp` (the pana, tilt and flat blocks), `effects/timer_effect.cpp`, and
  `ZVision::run`, `loadSettings` and the settings table from `zvision.cpp`.
- Ported: `Scripting/ScriptManager` (the state table and flags, the reference table that queues
  the puzzles reading a key, the four scopes with Grand Inquisitor's and Nemesis's ways of running
  them, the extra cycles a location change gets, the move to a new location and the scripts it
  reads, the inventory), the parser with ScummVM's script workarounds, every result action with
  its argument parsing and its own workarounds, `ValueSlot`, the timer effect, and the view's
  projection settings (`Graphics/RenderTable`). `Scripting/CFormat` is the `sscanf` and `atoi` the
  actions parse their arguments with, so a malformed line comes out as it does in ScummVM.
- Stand-ins until their stages: the effects that show or play something keep only their effect on
  the state table, as ScummVM's do when the file gives nothing to play (a sound ends at once, an
  animation is a video with no frames, a video is passed over and listed); controls keep their key,
  kind and block; `RenderManager` records the background, the images put on it and the view
  position. Each is replaced by the real thing in Z2 to Z5.
- Differences from ScummVM: the game's own save and restore screens are kept, as ScummVM's
  "original save/load" option does; a result line of no known kind is read past, where ScummVM
  would loop on it (the games have none); `restore_game` came with the saves (Z6).
- Checked: every script in both games parses with no unknown action and no malformed line: Nemesis
  1,126 files (8,371 puzzles, 3,745 controls), Grand Inquisitor 443 (12,687 puzzles, 1,598
  controls), the same for Nemesis from the DVD. Headless, Nemesis plays its title video to the
  title screen, and New Game (its control's key set as a click would) goes through gjg0 and the
  opening video to ta30, the first panorama of the temple; Grand Inquisitor plays its logo video
  to the title screen, and New Game draws the pressed button, waits its second, plays the video
  and arrives in Port Foozle (ps10). Tests also cover puzzles, criteria and DO_ME_NOW, location
  changes and the scripts they read, timers, the inventory, `kill` by kind, the stand-ins, and
  `sscanf` on the formats the actions use.
- `gue --trace` logs every puzzle that fires with its results; `-v` logs each location reached.

### Z2. Rendering: done

- Source: `graphics/render_manager.cpp`, `render_table.cpp`, `graphics/effects/`, `cursors/`,
  `scripting/effects/region_effect.cpp`, `core/events.cpp`, `core/clock.cpp`, and the main loop
  of `ZVision::run`.
- Ported: `Graphics/RenderManager` (the two games' screen layouts, the background image and the
  part of it in view with the panorama's wrap at its seam, the effects, the menu and text areas,
  coloured-key blits, the light and fog masks, turning and its full-turn count, the tilt's
  limits, `rotate_to`), `Graphics/RenderTable` (the cylinder warp for panoramas and tilts, high
  quality bilinear and low quality nearest, from the same quarter-table mirrored),
  `Graphics/ImageReader` (TGZ and the games' TGA files, panoramas turned round),
  `Graphics/CursorManager` (the eighteen cursors up and pushed, the item cursors), the wave,
  light and fog effects behind the `region` action (a sub-agent's port), and from `events.cpp`
  the mouse and keyboard handling that turns the view, the key codes the scripts read, and the
  cheats that move the player (the GO cheat goes to any location; the ones that show a message
  wait for the subtitles).
- The engine: the game loop is ScummVM's `run()` as an async task on the `FrameScheduler`, as
  MADE's interpreter is, so `rotate_to` (and the videos of Z5) wait on frames where ScummVM
  blocks; the script manager's cycle is async for the same reason. The game clock stops while
  the view turns. Frames are 60 a second with the turning speed halved, which is ScummVM's
  frame limiter deferring to vsync, its usual case; the scene is composed every cycle and a
  render delay only holds back showing it, as in ScummVM. Everything is RGB 555 until the frame
  goes to the host in true colour, with the cursor drawn over it.
- Left out: the DVD's high-resolution mode and the wide-screen option (with the MPEG-2 movies).
- Differences from ScummVM: the one 24-bit TGA (Grand Inquisitor's `g0lpv071.tga`) is converted,
  where ScummVM reads its pixels as 16-bit; a missing cursor file gives an empty cursor rather
  than an error; the effects do nothing where ScummVM would crash (a light's point off the
  background, a missing fog image).
- Checked: headless screenshots of both title screens, Nemesis's ta30 (the first temple
  panorama) and mc2e (a tilt), Grand Inquisitor's ps10 in Port Foozle. Tests: the title screen
  is its image pixel for pixel; the panorama turns with the mouse at the window's edge (with the
  right-arrow cursor) and stops in the middle, and the arrow keys turn it by the keyboard speed;
  the tilt starts at its gap; the warp is symmetrical and a tilt keeps its view inside the
  image; the cursors of both games load; TGA orientation, transposed panoramas, coloured-key
  blits and `Common::Rect` clipping; the effects on synthetic surfaces, and all 37 region
  actions in Nemesis's scripts built and drawn in their locations.
- `gue --key` with the GO cheat (for example `100:g;105:o;110:t;115:a;120:3;125:0`) reaches any
  location headless until the controls arrive.

### Z3. Controls: done

- Source: `scripting/controls/` (push toggle, slot, paint, lever, safe, fist, hot movie), the
  control dispatch in `script_manager.cpp`, `scripting/effects/animation_effect.cpp` and
  `distort_effect.cpp`, `video/video.cpp` (`loadAnimation`), `video/rlf_decoder.cpp`, and from
  the shared code the parts of `video/video_decoder.cpp` the animations use.
- Ported: `Scripting/Controls/` (the seven kinds, with ScummVM's parsing quirks: a line without
  brackets keeps the last line's parameter, a lever follows the mouse one frame a move, the
  mirrored half of a lever's frames is never used), the mouse and key events going to the
  controls (one queued press or key a cycle, the mouse from the last control, keys from the
  first), `Video/VideoDecoder` (frames due by the engine's clock, seeking, an end frame,
  starting and stopping), `Video/RlfDecoder` (moved up from Z5: the games' own animations),
  the animation effect (frames scaled down to their rectangle, turned for a panorama) and the
  distort effect (Nemesis's Sanitarium).
- Stand-ins until Z5: an AVI animation's header is read (its frame count, rate and size), so its
  frames come and go on time and the scripts and controls see its progress as in ScummVM, but
  they have no pictures yet. The input, save and titler controls came with the text (Z6); they
  are only on the save and restore screens and Nemesis's death screen.
- Differences from ScummVM: where it stops with an error (an animation of an unknown kind or a
  missing file) or reads past its arrays (a hot movie clicked before its first frame, a lever
  frame out of range), GUE logs a warning, gives an animation with no frames, or ignores the
  click.
- Checked: every control in both games' scripts finds its description file and animation.
  Headless, Nemesis goes from the title screen through New Game to ta30 and on to ta50 by
  clicking. Tests: the title screens' New Game buttons clicked with the mouse (their cursor
  shown), Nemesis's door knocker in te2e dragged up a frame a move and falling back along its
  route, the safe's dial in ac4g turned by clicks until its animation reaches the number, a Grand
  Inquisitor inventory box taking an item and giving it back with its picture drawn and removed,
  an RLF animation drawn onto the background and ending, the distort effect swinging the view
  and putting it back, RLF whole and change frames and seeking, frame timing and end frames, and
  the knocker's RLF and the safe's AVI loading.

### Z4. Sound: done

- Source: `sound/zork_raw.cpp`, `sound/midi.cpp`, `sound/volume_manager.cpp`,
  `scripting/effects/music_effect.cpp` and `syncsound_effect.cpp`, and from the shared code
  `audio/adlib.cpp` and the channel volume and balance of `audio/mixer.cpp`.
- Ported: `Sound/ZorkRaw` (the games' ADPCM, with its state kept across calls for the AVI audio
  of Z5, and the two games' tables of the formats a letter in a file's name stands for),
  `Sound/VolumeManager` (Nemesis's power law and Grand Inquisitor's logarithmic curve, and the
  drop for a sound behind the player), `Sound/MidiManager`, and the music, sync sound, MIDI note
  and pan track effects, replacing Z1's stand-ins. A sound's key is 1 while it plays and 2 once
  it is removed; fades step each cycle; with QSound on (the default) a pan track sets the
  sound's balance and volume from where it is in the panorama against the view. The HELLOSAILOR
  cheat plays its sound. The engine has its own mixer, kept running by the clock when the host
  reads no audio, as MADE's is.
- MIDI: ScummVM opens its default MIDI device for the notes of Nemesis's flute and piano puzzles
  (tj4e, ve6f, vr), which with no MIDI device set up is its AdLib driver with the General MIDI
  instruments built in. A sub-agent ported it to `Gue.Audio` (OPL2 only, on the DOSBox OPL
  where ScummVM's default is MAME's). Its A4 is 433.9 Hz, as ScummVM's frequency table gives,
  and the piano releases its notes after about 2.5 s by itself, as its instrument says.
- A sound file is decoded whole when it starts; a looped one plays it again from the start,
  which is what ScummVM's rewind does.
- A sound's subtitles (the `.sub` file beside it) came with Z6.
- Differences from ScummVM: a sound file that is missing gives a warning and nothing to play,
  where ScummVM would crash (Grand Inquisitor's gjnj names `me00h62p.raw`, which is not on the
  DVD); MIDI data bytes are masked to 7 bits where ScummVM asserts; a balance for a MIDI note
  that found no free channel is not sent, where ScummVM would assert.
- Known quirk, kept: about 40 of Grand Inquisitor's 1,184 sound files are named with the wrong
  format letter (stereo files marked mono and the other way round, one PCM file marked ADPCM),
  so they decode to noise, in ScummVM as here. Decoding with the channel count flipped gives
  clean audio for those checked; a workaround would be GUE's own.
- Checked: every sound in both games' files decodes (one-off sweep: levels, clipping and zero
  crossings); every sound the scripts name has a format and opens (a test, with gjnj's missing
  one); headless, the Nemesis title screen's sound is recorded with `gue --wav`. Tests: ADPCM
  steps, adaptation, stereo and clipping; the format letters and plain PCM; the volume curves
  and the drop behind; mq10's grue sound starting from the scripts, its balance and volume
  following the view and QSound, and its key set to 2 when killed; a missing sound ending at
  once; a fade; flute notes playing on the AdLib and stopping when removed; channel balance
  and pausing; and the AdLib driver's own tests (pitch, pitch bend, volume, the piano's
  release, percussion, voice sharing, the same output whatever the buffer size).

### Z5. Video: done

- Source: `video/zork_avi_decoder.cpp`, `video/video.cpp` (`playVideo`), `ActionStreamVideo` in
  `scripting/actions.cpp`, and from the shared code `video/avi_decoder.cpp`,
  `image/codecs/truemotion1.cpp` and the sound half of `video/video_decoder.cpp`.
- Ported: `Video/AviDecoder` (the header and stream lists, the old index, the movie list read a
  chunk at a time as frames are wanted with the sound kept three frames ahead, `rec ` lists,
  seeking from the key frame before, rewinding, the picture's size taken from the first frame
  as `checkTruemotion1` does), its sound track (the games' ADPCM with its state carried from
  chunk to chunk, or plain PCM), `Video/TrueMotion1Decoder` (a sub-agent's port: decoded in RGB
  565 as ScummVM does, then to the engine's 555), and in `Video/VideoDecoder` the audio tracks:
  each on its own mixer channel from when the video starts, the video keeping time by its
  sound while it plays, an end frame cutting the sound off there, stops and seeks stopping and
  restarting it. AVI animations (Z3's stand-in) now have their pictures and sound.
- Videos: `streamvideo` plays the video in the working window, scaled when the script's
  rectangle is not the frame size (Nemesis's intro is 256x160 shown at 512x320), with the
  cursor hidden and the game's clock stopped; Space skips it, Ctrl+Q quits, and nothing else
  reaches the game meanwhile. The game loop waits on the video as an await on the engine's
  frames, as `rotate_to` does. Grand Inquisitor's Charon rides pause the other sounds, ScummVM's
  workaround. `ZVisionEngine.VideoIsPlaying` and `VideosPlayed` are for tests.
- The DVD's MPEG-2 movies are out of scope; the low-resolution AVIs are played, as ScummVM does
  without libmpeg2.
- A video's subtitles came with Z6.
- Differences from ScummVM: where it stops with an error (a TrueMotion header it cannot read,
  an AVI it cannot load) GUE gives no picture or an animation with no frames; a TrueMotion
  frame that runs out of data stops decoding there; a frame of a new size gets a new surface;
  the sound queue plays silence when it runs dry before the video is done, where ScummVM's
  gives nothing (so the video's clock runs on rather than waiting).
- Checked: every frame of every AVI in both games decodes (a test); pictures checked by eye
  (the Activision logo, the safe's dial turning, the intro's sky, its first scenes); headless,
  Nemesis's title video and the opening video play with continuous sound. Tests: TrueMotion
  headers, key and inter frames and deltas on hand-built frames; the safe's AVI frame sizes;
  a frame reached by seeking equal to the same frame played to; Nemesis's title video playing
  out, picture and sound, in a plausible time; New Game in both games with their videos
  skipped by Space.

### Z6. Text, menus and saves: done

- Source: `text/` (string manager, text styling, subtitles, `truetype_font.cpp`),
  `scripting/menu.cpp`, `common/scroller.cpp` and `focus_list.h`, `file/save_manager.cpp`,
  `ScriptManager::serialize`/`deserialize`, the input, save and titler controls, the ttytext
  effect, the cheats' messages and `quit` in `core/events.cpp`, and from the shared code
  `graphics/fonts/ttf.cpp`, `graphics/font.cpp` (string drawing) and `graphics/thumbnail.cpp`.
- Fonts: `Text/TrueTypeFont` (a sub-agent's work) reads TrueType files and draws them as
  ScummVM's FreeType-backed `TTFFont` does: the cell-size point size, FreeType's size metrics,
  whole-pixel advances, the `kern` table, and ports of FreeType's anti-aliased rasterizer and
  of its monochrome one with drop-out control for the sharp text. Against FreeType 2.13.2 (by a
  throwaway script, not part of the repo) the metrics, advances, kerning and unhinted bitmaps
  of both kinds match exactly. The fonts are
  the original's (`times.ttf` and so on) when the game's files have them, else the Liberation
  fonts, from the game's files or GUE's own copies of ScummVM's (`Text/Fonts`, under the OFL),
  so the DVD image needs nothing extra.
- Text: `StringManager` (`nemesis.str`, `inquis.str`), `TextStyleState` (the `<FONT ... POINT
  ... RED ...>` tags), `StyledTtfFont` (underline and strikethrough), `TextRenderer` (a line;
  wrapped text with its tags applied as they come and each line justified), `SubtitleManager`:
  the subtitles of sounds and videos from their `.sub` files (Grand Inquisitor has 794; Nemesis
  none), messages, and the questions and messages that stop the game (the quit question, the
  save screen's overwrite question and "Game saved.") as awaits on the engine's frames. The
  ttytext effect types Grand Inquisitor's help, score, death and credits screens; the titler
  shows Nemesis's death messages; the cheats' messages and F10's frame rate show.
- Menus: Nemesis's bar that drops from the top two rows, Grand Inquisitor's main menu with the
  inventory sliding in from the left and the spell book from the right; clicking swaps items
  and readies spells; `menu_bar_enable` and the menu state the scripts read. Quit from the menu
  asks first; Ctrl+Q does not, as ScummVM's does not without its confirm_exit setting.
- Saves: `Files/SaveManager` in ScummVM's format (`<gameid>.NNN`: the ZENG header, a 160x120
  thumbnail in its THMB block, the date, the play time, then the state in the original's
  chunks), through the games' own save and restore screens, which keep the state from the way
  into the save screen. The original games' own `nemsav*.sav` and `inqsav*.sav` restore too.
  While a slot takes typing the game's keys are off, as ScummVM's keymap is.
- Differences from ScummVM: the fonts are not hinted (glyph shapes are softer and some sit a
  pixel higher or lower; the sharp text's advances may differ by a pixel), so text is not pixel
  for pixel ScummVM's; right-to-left text is not reordered (the Hebrew releases are not
  supported); a subtitle line number one past the last is ignored where ScummVM writes past its
  array; Grand Inquisitor's spell icons are cached by the spell, where ScummVM compares with the
  inventory's and reloads them; ScummVM's own save dialogs, its widescreen layout and loading a
  save from the launcher are not there.
- Saves and ScummVM: the format is checked field by field against ScummVM's loader (a save
  made in the player, Grand Inquisitor's zgi.001, read through: the header, the thumbnail, the
  date and play time, the state's chunks, and restored in GUE). Loading one in ScummVM itself is
  not pursued: its build here would not start Grand Inquisitor from the DVD image, nor take the
  mouse in Nemesis.
- TrueType hinting is left out: the games shipped no fonts, ScummVM's text is its own rendering
  of the Liberation stand-ins, so hinting would match ScummVM, not the games.
- Checked: screenshots of the save screen with a typed name and its cursor, "Game saved.",
  Nemesis's death message, Grand Inquisitor's menu, inventory bar, a sound's subtitle and the
  help screen's typed text. Tests: wide lines, style tags, both games' strings, wrapping and
  justification, a sound's subtitles following it, Nemesis's menu dropping and hiding, quitting
  from Grand Inquisitor's menu answered no then yes, the death screen's titler, typed text to
  its end, and in both games a game saved on the save screen (typed name, Enter, "Game saved.",
  back to the location) and restored on the restore screen with its state; the font's 33
  tests, among them exact FreeType bitmaps and the help screen's 't' keeping its stem.

### Walkthrough, puzzles and sweep: done

- `WalkthroughTests` plays each game headless as a player would, from the title screen. It
  walks by the scripts' own exits: at each location it finds the push toggle whose puzzle goes
  to the next place (with the puzzle's other criteria met), holds an arrow key until the
  hotspot is in view, picks a point of it no other enabled hotspot covers, checks the cursor
  shows it can be clicked, and clicks. Levers are dragged a step at a time towards the frame
  wanted. Videos are skipped with Space.
- Nemesis: New Game; the altar's animation and sound at ta3e; round the temple and along the
  corridors to tb10; saved from the menu bar's Save button; the mural at tb2f clicked and its
  video played; on through tb2g and tb2h; restored to tb10 with the mural's puzzle undone; on to
  the sun room and its tilting view at te2f; the door's knocker at te2e lifted to its top and
  let go, which opens the door in a video onto te30; on into the monastery; the map table at
  tm4a solved (four maps turned in order, each an animation, which opens the way); the mandala
  at tm7e turned round to its place and let go, which opens in a video onto the vault (tp1a);
  the sundial at tp2e wants its blade, so back round the monastery and the forest to tq4e for
  it, and back (the map table, set back on leaving, solved again); the blade put in the dial
  and the dial turned to the fire symbol, a video, and the way on; at tr10 the next thing to
  take is taken; then the long way round (the monastery, the forest, the halls) to the dome,
  where the two stone fists at td9e each have a finger lowered (the left's first, the right's
  second), a video, and through to tv30.
- Grand Inquisitor: the whole of Port Foozle. New Game; the speaker at pe2j (which turns it
  up); the inventory bar slid out and back; saved with Ctrl+S; the knock at pe1e, whose sound
  plays out before the door is answered; along the shore and across the square; restored to
  the shore, with pe20's "been there" undone; at the fish stall (pe2h), waiting for the radio
  and taking the rings while it plays; the rings hung on the crane's hook at pe2e and the
  crane worked, which brings up the crate in a video; the lantern taken from it at pe2f;
  Antharia Jack's door knocked on with it in hand, which lets the player into his shop; a
  cigar from the back room (pp1g), which lights itself before Jack shows the player out; the
  lit cigar used on the Inquisitor's doll at pe5e, which burns and sets off the siren; down
  the well at pe5f before the guards come, so they arrest Jack; his magic lantern taken from
  the shop's table at pp1f; the noose taken off the gallows at px1h (through the square's
  gate, ps2e, which sends the player on to px10, and back by px1e's walking video); the noose
  tied at pc1e and climbed down by the lantern's light; underground, the Dungeon Master
  speaks and Y'Gael gives the spell book; the item at uw1k picked up; at the door at uw1f, the
  item put away in an empty slot of the inventory bar, the spell book slid out from the right
  of the menu bar, the fifth spell clicked (the hand takes it as item 0xE4), cast on the door,
  which opens, and through it to uc10.
- Both runs must log no warnings. That found one thing: looking for the original games' saves
  for every empty slot, and for the original fonts, warned where ScummVM looks quietly.
- What the walker learned on the way: a location that sends the player straight on (ps2e,
  px1e, uw1x), waiting for the scripts to enable a control, waiting through a scene the
  scripts play with the hotspots off (the Dungeon Master at uw10), a point of a hotspot no
  other covers (the crate's lantern overlaps its exit), and using the item in hand on a
  hotspot (the cigar on the doll, the rings on the hook, the blade in the dial, a spell on the
  door), putting the hand's item into an empty inventory slot, and dragging a
  lever along its own paths, frame by frame (the mandala goes round, not straight).
- Where they stop: Nemesis at tv30, past the dome's fists; Grand Inquisitor underground
  at uc10, through the door the spell opened.
- `PuzzleTests` solve, where they are, the Nemesis puzzles of the controls the walks do not
  reach yet: the asylum's safe (ac4g) opened to its combination, each number aimed for on the
  dial's ring and counted by its own puzzle, and the safe opened onto ac4h; the masks in
  me1e's two slots taken out, swapped and put back; the painting at ch4g, the brush taken and
  dragged across the canvas, which shows the hidden picture only where it goes; the flooding
  room at vw3j, its hot movie clicked in time to escape to vw3l, and let run out to drown.
  Every kind of control in the two games is now used in real play.
- `SweepTests` visit every location of both games (1,028 in Nemesis, 394 in Grand Inquisitor),
  two thirds of a second each with any video skipped, and fail on a crash, a warning, a file
  that cannot be opened or a script line not understood. It found nothing beyond the games'
  own slips that ScummVM warns about too (two push toggles with no hotspot, at mq10, mq20 and
  tv10); a run of four seconds a location found the same. About 60 s for both games.
- Each run is about 10 s.

## Z-MACHINE stages (Infocom's text games)

The third engine, `Gue.ZMachine`, for the story files in `_gue/_zcode`: Zork I (releases 2, 15,
52 and 88, versions 1, 2, 5 and 3), Zork II and III, Enchanter, Sorcerer, Spellbreaker,
Wishbringer (versions 3 and 5), Beyond Zork (version 5, with a Blorb), Zork Zero (version 6,
with a Blorb of pictures) and Zork: The Undiscovered Underground (version 5).

The source is Rezrov, an MIT-licensed C# interpreter for versions 1 to 8 (`F:\Apostle\rezrov`).
Its Z-Machine library is copied in and becomes GUE's, as Daventry's host was: no project or
package reference, the copied files keep their MIT notice, and a fix in one does not reach the
other. (Since 2026-11-03 the interpreter is under the GPL with the rest of GUE: its author,
Rezrov's, relicensed it, and `src/Gue.ZMachine/LICENSE`, the MIT text, is gone.) Copied: `Rezrov.ZMachine` (84 files, about 17,000 lines) and the parts of `Rezrov.Core`
it uses (Blorb, picture readers, AIFF sound, story format detection), with their tests. For the
screen, the model is Rezrov's graphical program (`Rezrov.Gui`): the interpreter library already
lays out the windows, the version 6 screen, the pictures and the colours in a grid of character
cells (`BufferedScreen`), and the graphical program paints that grid (`Board`). GUE ports that
painting onto its own surfaces and TrueType renderer; the Avalonia toolkit it is written for does
not come along. Left out: Glulx, the Å-machine, Rezrov's terminal programs (`rezrov-tui`,
`rezrov-gtui`), the graphical program's Glulx, Å-machine and debugger parts, the debugger and the
acceptance runner.

Two decisions, made before ZM0:

- **How it runs.** Rezrov's interpreter blocks when it reads a line or a key; GUE's engines are
  stepped by the host and never block. The interpreter runs on its own thread as a coroutine,
  handing control back and forth, so that only one side ever runs at a time: `Tick` passes the
  player's input in and waits until the interpreter asks for more, or ends. That keeps the copied
  interpreter as it is and the engine deterministic headless.
- **How the text looks.** Modern: smooth TrueType text in Liberation Mono, through GUE's
  TrueType renderer, rather than the DOS text mode's 8 by 16 cells. It is set in the library's
  grid of cells, as Rezrov's graphical program sets a Z-machine game. (This first said
  proportional text, wrongly: Rezrov's proportional wrapping, `BufferText`, is for Glulx games
  only. Corrected at ZM1, keeping the grid; proportional prose for versions 1 to 5 could be a stage
  of its own later.)

### ZM0. The interpreter, headless: done

- Copy the interpreter and what it uses; detection of story files and Blorbs (by the header's
  version, release and serial, and Rezrov's catalog of Infocom's games); an engine that runs the
  game and takes typed commands headless, with its text as a transcript.
- Checked: Rezrov's Z-Machine tests pass in GUE; every story file in `_zcode` is detected and
  runs to its first prompt; Zork I's opening, played by commands, gives the transcript Rezrov
  itself gives (`rezrov --run`), which can be run here as the oracle.
- Done:
  - The copy: `Rezrov.ZMachine` and the parts of `Rezrov.Core` named above, in the namespaces
    `Gue.ZMachine.*`. The audio engine no longer opens Windows, Linux or macOS devices itself; the
    host will give it one.
  - 669 of Rezrov's tests come along and pass. Their corpus (`Corpus`) is `_gue/_zcode`, or the
    folder named by `GUE_ZCODE`; the tests return early without it. Tests of things GUE leaves
    out, or of files only Rezrov's corpus has, were dropped:
    - the acceptance scripts;
    - Glulx, Arcturus and the Inform fixtures;
    - the DOS graphics files and the standard's own text;
    - the platform sound devices;
    - the graphical program's screen-reader narration.
  - Thresholds measured on Rezrov's larger corpus were set to GUE's 14 stories. For example,
    The Undiscovered Underground stands in for Adventure as the Inform game whose status line is
    checked.
  - Detection (`Detection/ZMachineDetector`): every `.z1` to `.z8` file whose header is a
    Z-machine's, named from the IFID the header works out to through the catalog of Infocom's
    games, plus The Undiscovered Underground, which is Activision's. IDs carry the release
    (`zork1-r88`, `zork1-r2`), since one folder holds four Zork Is. A Blorb of the same name goes
    with its story.
  - The engine (`ZMachineEngine`, `InterpreterThread`): the interpreter on its own thread as a
    coroutine, as decided above. `Type` queues commands and the keyboard edits one. A game reading
    keys gets them one at a time. Disposing an engine waiting for input unwinds its thread.
    Headless, the text goes to `Transcript` through Rezrov's `TextWriterScreen`, with each command
    echoed after its prompt as `rezrov --run` echoes piped input.
  - `gue` takes a story file as well as a folder. `--commands FILE` types commands and
    `--transcript FILE` (or `-`) writes the text out, headless.
  - Checked (`EngineTests`): all 14 stories are detected, and each runs to its first prompt with
    no error, Zork Zero (version 6) taking its text path. Zork I's 16-command opening, through the
    cellar to the chasm and the score, is byte for byte the transcript of
    `rezrov --run --seed 1`, recorded in `tests/Gue.ZMachine.Tests/Oracle`.

### ZM1. The screen, versions 1 to 5: done

- The window drawn by GUE after Rezrov's graphical program: the status line, the upper and lower
  windows, styles and colours, the grid painted as `Board` paints it, scrolling, the
  cursor and line input with editing, "[MORE]" where the text overflows; saves and
  restores as Quetzal files in GUE's save store, with a way to name or pick them inside the game's
  own prompts.
- Checked: each version 1 to 5 game played a few turns in the window and headless; a save made
  and restored; screenshots.
- Done:
  - The screen is the library's `BufferedScreen`: the PC's 80 by 25 cells, the status line, the
    upper and lower windows, wrapping and [MORE].
  - `ScreenPainter` paints it as `Board` does: backgrounds, reverse video, bold and italic, the
    standard colours and the cursor underline. Each character is set in Liberation Mono through
    GUE's TrueType renderer, copied in from the Z-Vision engine and drawing onto `Surface32`. The
    fonts are embedded in the assembly (`Fonts/`).
  - The window is 892 by 562 (11 by 22 pixel cells and a 6 pixel margin), opened at scale 1. It is
    presented only when the screen changes.
  - Input: the copied `BufferedInput` edits and echoes the line. It now takes its keys from an
    `IKeyQueue`: Rezrov's blocking queue by default, and in GUE the interpreter's thread, which
    hands control back while the queue is empty. Timed input is offered: a timed wait gives up
    after its interval of the host's time, in step with the ticks headless.
  - Scripted commands (`Type`, `--commands`) are typed a key at a time, with any [MORE] in their
    way dismissed first (`BufferedScreen.IsShowingMore`).
  - Saves (`SaveFiles`, after Rezrov's `GridFiles`): the name is asked in the game's own window,
    offering the last one used, and becomes `<game id>-<name>.sav` in the save store, a Quetzal
    file. A restore lists the saves there are. Transcripts, command records and auxiliary files go
    in the store the same way.
  - `TextOnly` keeps ZM0's screenless run; `gue --transcript` uses it.
  - Checked (`EngineTests`): all 14 stories reach their first prompt with and without the screen.
    Zork I's oracle commands play on the screen past each screenful to the same score. Editing
    with backspace and entering with return works. A save made at the game's prompt is a Quetzal
    file (`FORM`/`IFZS`), and restoring it brings back the leaflet dropped since. The frame is
    painted (size, reverse-video status line, light text) and not presented again while nothing
    changes.
  - Screenshots after `look` and `inventory` for the 13 version 1 to 5 stories show the status
    lines (score and moves, Wishbringer's clock), bold text, and Zork I release 2's text starting
    at the foot of the screen. Beyond Zork stops at its own BEGIN, RESTORE or QUIT prompt; it is
    ZM2's.
  - Not yet: font 3's character graphics (shown as the nearest Unicode characters, which Liberation
    Mono has not been checked for), the Blorb's pictures, the mouse, scrollback, and resizing the
    window. The first three are ZM2's.

### ZM2. Beyond Zork: done

- Font 3's character graphics, colours, the mouse, the map and status windows, and the Blorb's
  pictures where the game uses them.
- Done:
  - The screen now tells the game it draws font 3 and pictures, as Rezrov's graphical program's
    does. Beyond Zork then lays out its framed description box, its map and its status line in
    character graphics.
  - Font 3 is painted from the standard's own 8 by 8 shapes (`CharacterGraphics.Bitmap`),
    stretched to the 11 by 22 cell so that the frame's edges and the map's room boxes and exits
    meet. This replaces the nearest Unicode characters, which a font may not have.
  - The title screen, the Blorb's picture 1, is shown by the interpreter before the game's first
    instruction (`Interpreter.ShowTitle`, `TitleScreen`). It is painted over black as large as
    the window lets it go, with its own shape kept and smoothed as it is scaled, as `Board`
    paints it, until a key is pressed.
  - The mouse: a press on a cell is the single click character, or the double click when it
    comes within half a second on the same cell, with the cell's position counted from one and
    the buttons (left 1, right 2, middle 4). A click on Beyond Zork's map walks there.
  - Colours: the game's own (Beyond Zork's COLOR command cycles six palettes) are painted. Typing
    is echoed in the colours the lower window last printed in, as Infocom's interpreters echoed
    it, where Rezrov's screen echoed in the defaults.
  - Scripted commands: at a line read a command is entered whole. At a key read an empty command
    is the return, one of one character that key, and a longer one its characters and the
    return. [MORE] and the title screen are dismissed before a command, which waits. Beyond Zork
    begun by script is "begin" and four returns: the end of the prologue, the title text,
    character setup and "press any key".
  - Checked (`EngineTests`):
    - The title is up first, filling the width with black above and below, with the text screen
      empty behind it, and a script's "begin" takes it down and starts the prologue.
    - The frame and map are font 3: Hilltop's room box is solid in the middle of its cell, and
      the frame's top edge runs across the width of its cells.
    - A click on the room north-west of Hilltop gives ">NORTHWEST" and the Edge of Storms.
    - The second palette paints the typed command's cells royal blue behind white.
  - As the game leaves it: after COLOR, the lower window keeps its old background except behind
    new text, since Beyond Zork erases only the upper window. The library does what the game
    asks.

### ZM3. Zork Zero: done

- Version 6: the eight windows, pictures from the Blorb, the mouse, the screen model's other
  calls. The largest stage, and the last.
- Done: smaller than planned, because the copied library already holds version 6's eight-window
  model (`WindowedScreenModel`), its picture placement and its scaling by the Blorb's standard
  window.
  - The screen: as Rezrov's graphical program sets up a Blorb release, a unit is a pixel. The
    80 by 25 grid of 11 by 22 cells is 880 by 550 units, and the font is the cell's size in them.
  - The pictures: `ScreenPainter` paints each picture at the unit rectangle it was placed in,
    decoded from the Blorb once per palette and smoothed as it is scaled. They go over the cell
    backgrounds and under the text, the order `Board` uses. A transparent background leaves the
    picture beneath it showing.
  - The cursor takes the ink of the cell it is on, since Zork Zero's page is light.
  - [MORE] in a version 6 window was printed at the text buffer's own cursor, column 0, over
    the pillars. The model now scrolls first and then pauses, putting [MORE] on the line the
    scroll cleared, at the window's left margin (`IScreen.MorePrompt(row, column)`, placed by the
    model's own `RowOf` and `ColumnOf`).
  - Clicks are reported in pixels, as version 6 measures.
  - The save and restore questions are printed through the game's screen model, so they go in
    the window in use at its margins. Before, they went into the buffer behind the model's back,
    which in version 6 scrolled the text out from under the pictures. The answer is handed to the
    model as the read opcode hands it a command.
  - Typing is echoed in the current window's colours.
  - Checked (`EngineTests`):
    - The banner, compass rose, pillars, capital and room picture are placed from the Blorb, with
      the banner's text over them and [MORE] at the text's margin.
    - A click on the rose's E walks east to the Kitchen, the rose redrawn for its exits.
    - A save made at the prompt restores, the banner where it was.
    - HINT opens the InvisiClues menu in its own windows, over its backdrop of question marks.

## The libraries' public API (0.2.0)

0.1.0-alpha published the libraries with nearly every type public (about 370: Gue.Core 49,
Gue.ZMachine 131, Gue.ZVision 133, Gue.Made 34). 0.2.0 chooses an API, in the shape Daventry's
1.0 took, as GUE's host contract came from Daventry:

- Measured first, in a throwaway worktree: every library type internal, then public again only as
  the player, the dump tools and the libraries' use of one another needed. What the player uses
  directly was small (the registry, the hosts, each engine's entry point); most of the 231 types
  that stayed public were dragged in by the engines' public members.
- The engines show only their providers: `MadeEngineProvider`, `ZVisionEngineProvider` and
  `ZMachineEngineProvider` (as Daventry's engines show only `AgiEngineProvider` and
  `SciEngineProvider`). `MadeEngineProvider.Mt32Roms` is new, as `SciEngineProvider.Mt32Roms`, so
  a host can play Return to Zork's music on the MT-32; the player had set it on the engine.
- Public: Gue.Core's host contract, the same types Daventry.Core keeps public, with
  `IsoGameContainer` (a game read in place from a disc image) and `WindowIcon` (a window's icon,
  `SdlHostOptions.Icon`); `SdlHost` and `SdlHostOptions`; the MT-32 ROM types in Gue.Audio.
  Internal: everything else, `FrameScheduler`, `Md5`, `Sha1`, `Palette`, `SaveCompression`,
  `WindowStream` among them.
- GUE's own libraries, the player, the dump tools and the tests see the internals through
  `InternalsVisibleTo`, as Daventry's do. A package is therefore used only with the GUE packages
  of its own release: each dependency on another GUE project is to that version exactly,
  `[0.2.0-alpha]` (`Directory.Build.targets`, `ExactProjectReferenceVersions`).
- Every public member is documented (CS1591 is an error in the libraries): the host contract's
  comments came from Daventry's and Distaff's copies of the same files where the code is the same;
  the providers' and `IsoGameContainer`'s are new. `PublicAPI.*.txt`
  (`Microsoft.CodeAnalysis.PublicApiAnalyzers`) keeps the surface: 636 symbols, Gue.Core 527. RS0026
  is suppressed for `PngWriter`, whose overloads differ by the picture they take (8-bit with its
  palette, or 32-bit) and take the same optional scales.
- Tests whose theories took an internal enum (`ZMachineVersion`, `TextAlign`, `MadeFeatures`,
  `InterpreterNumber`) take its name, as xUnit's public test methods cannot take internal types: 34
  of them.
- Package validation had no baseline for 0.2.0, whose narrowing is on purpose. 0.2.0-alpha was
  published on 2026-11-03, the packages with their nuget.org README and icon; since, each library
  is compared with it when packed (`PackageValidationBaselineVersion` in `Directory.Build.targets`,
  as Daventry's), and its API is in `PublicAPI.Shipped.txt`.

## Toward 1.0

- The README (2026-11-03): the title, badges, author and GPL notice of the other projects; a
  screenshot of each game, taken headless, three to a row as Daventry's; installing, running, the
  game data each game needs, headless runs, the library, and the known limitations. Its library
  example was built and run against the 0.2.0-alpha packages from nuget.org, outside the
  repository, on Return to Zork's folder and on Zork I's.
- `EngineRegistry.DetectAt` takes a story file too: given a file that is no `.iso`, it detects
  the file's folder and keeps the games whose new `DetectedGame.GameFile` is that file (a Z-code
  story's, null for a game made of a folder). The player had done this with the Z-machine's
  internal detection type; it calls `DetectAt` now (`DetectAtFindsAStoryByItsFile`).
- `gue --version` prints the player's version, as Distaff's and Maniacal's do.
- The Z-Machine interpreter is under the GPL with the rest of GUE, relicensed by Rezrov's author:
  the MIT `LICENSE` beside it, which the `Gue.ZMachine` package carried, is removed, and the
  README says so. The packages' licence was `GPL-3.0-or-later` already.
- The test assemblies fail when they run at once, and pass one at a time: 17 tests on
  2026-11-03, each `UnauthorizedAccessException: Access to the path '...\_zcode\...' is denied`
  on a plain read of a story file. The game files are read only, with `FileShare.Read`
  (`DirectoryGameContainer`, `IsoGameContainer`) or `File.ReadAllBytes`; nothing writes under the
  game folders; a sharing conflict would be an `IOException`. The machine's real-time antivirus
  is Norton 360 (Windows Defender is off), which refuses a read while it scans the same file for
  another process: Daventry's suite meets the same on its game library. The fix is an exclusion
  for the game folders in the antivirus, not a retry in the code; until then the test projects
  are run one at a time.
- Played on Linux (2026-11-03): Ubuntu 24.04 under WSL 2, .NET 10.0.403, the repository cloned
  into the Linux filesystem at 91e9f60, the game data read from the Windows drive.
  - It builds without a warning; the test projects pass one at a time (Audio 54, ZMachine 694,
    ZVision 147, Made 40). Made's first run failed two tests within milliseconds, a save round
    trip and the logo's sound, which passed alone and on two runs of the whole project after: the
    antivirus's refusals above, met through the Windows drive as Daventry's were, though this
    run kept no message to show it.
  - The same headless runs as on Windows (Return to Zork, Nemesis and Grand Inquisitor started
    from their menus, Zork I, Beyond Zork and Zork Zero from typed commands; each run twice on
    Windows to see it repeat) write the same screenshots and sound, byte for byte, but for the
    Z-Vision games' screens: about 60 of their 307,200 pixels differ, by up to 9 of 255. Their
    sound is the same, so the games ran alike. The render table that warps the panoramas and tilts
    takes `MathF.Atan`, `Cos` and `Tan` (`RenderTable`), whose last bits are the system's maths
    library's: over the arguments a 640-wide panorama gives `Atan`, Linux's rounds 10 of 640
    otherwise than the exact result, and Windows's none. The few points that fall the other side
    of a pixel make the difference. Not a fault, and left so.
  - Return to Zork with every file name in lower case, and Zork Zero with its story and Blorb in
    upper case, in the Linux filesystem, play the same, byte for byte, as GUE's containers match
    names without regard to case.
  - `dotnet tool install -g Gue.Player --prerelease` installs 0.2.0-alpha from nuget.org, with the
    desktop platforms' SDL libraries, and writes Return to Zork's screenshot as on Windows.
  - The window, through WSLg (after `wsl --shutdown`, as Distaff's needed), played by a person:
    Return to Zork, Grand Inquisitor from the DVD image, and Zork Zero, with their sound, the
    mouse and keys, saves restored, and the full screen and back.
- Played on macOS (2026-11-03): on a Mac, from the package on nuget.org (`dotnet tool install -g
  Gue.Player --prerelease`, 0.2.0-alpha), with a bundle made for it on Windows
  (`gue-mac-check.zip`: Return to Zork, Zork Nemesis, Zork I, Zork Zero and Beyond Zork, a script,
  and what Windows wrote).
  - The script runs the player headless as on Windows and Linux: Return to Zork's screenshot and
    sound, Nemesis's sound, and the three stories' screenshots after their typed commands. All six
    match Windows byte for byte. The expected hashes came from the same package on Windows, each
    command run twice to be sure a run repeats; the bundle was tried first under WSL, unpacked
    fresh, as it would be on the Mac.
  - Nemesis's screen differs from Windows's, as on Linux and for the same reason, and looks the
    same beside it.
  - The script's first run on the Mac stopped before the stories: macOS's bash, 3.2, takes an
    empty array as unset under `set -u`, and the stories save no sound. Expanding the array as
    `${extra[@]+"${extra[@]}"}` fixed it; the rehearsal under WSL, with bash 5, could not have
    shown it.
  - The window, played by a person: Return to Zork, Zork Nemesis, Zork I, Zork Zero and Beyond
    Zork, as on Windows.

## 1.0.0 prepared

- Version 1.0.0, no prerelease suffix. The release notes say what 1.0 promises (semantic
  versioning, each release checked against the last published) and what it plays. The libraries'
  API is 0.2.0-alpha's with one addition, `DetectedGame.GameFile`, so there are no breaks to
  list; it waits in `Gue.Core`'s `PublicAPI.Unshipped.txt` until published. The README's install
  commands no longer need `--prerelease`, its NuGet badge shows the stable version, and its
  library section says what is promised.
- What stood between 0.1.0-alpha and a 1.0, and how each was settled: the packaging made the same
  as the other projects' (the README for nuget.org, the icon, the title, the authors); the
  libraries' public API chosen, documented and guarded (0.2.0-alpha; see "The libraries' public
  API (0.2.0)"); the README written, with screenshots and the known limitations; `--version`;
  `DetectAt` taking a story file; the Z-Machine interpreter under the GPL; and the player played
  on Linux and macOS, window and all (see "Toward 1.0").
- Not settled and not blocking, and named in the README: Grand Inquisitor's DVD movies in their
  low resolution, the other MADE games, Return to Zork's floppy release and demo, and the few
  pixels the Z-Vision panoramas differ by from one system to another. Not in the README, as it is
  this machine's and not GUE's: the antivirus's refusals when the test projects run at once.
- After publishing: the libraries' baseline moves to 1.0.0, and `PublicAPI.Unshipped.txt` moves
  into `PublicAPI.Shipped.txt`.
- Published (2026-11-03): all seven packages are listed on nuget.org at 1.0.0. The libraries'
  baseline is 1.0.0 since, and `DetectedGame.GameFile` is in `Gue.Core`'s
  `PublicAPI.Shipped.txt`.

## Releases on GitHub

- Every tag has a GitHub release: 0.1.0-alpha, 0.2.0-alpha and 1.0.0 were made afterwards from
  their tags' `PackageReleaseNotes`, with how to install that version. From the next tag on,
  `publish.yml` makes the release itself, after the packages are pushed: the notes, how to play
  and install, and the players and packages attached; a version with a suffix is a prerelease.
- The players: `players.yml` publishes `gue` as one self-contained file (the runtime, SDL3 and the
  engines inside, compressed; not trimmed, as Daventry's is not) for win-x64, linux-x64, osx-arm64
  and osx-x64. All four are built on Windows and Linux: the .NET 10 SDK gives the macOS ones the
  ad-hoc signature Apple silicon requires on any system (checked: the osx-arm64 player carries its
  LC_CODE_SIGNATURE), so a release waits on no hosted Mac, which held Distaff's v1.1.0 back.
- Checked: the four players publish without a warning, the Windows one reports its version, and
  the release step reads the notes from `Directory.Build.props`. The macOS players cannot be
  started on Linux; a release's are tried by hand on a Mac.
- The folder dialog: see "The player asks for a folder".
- Every push's Build runs on Windows and Linux only; macOS is `macos.yml`, by hand from the Actions
  tab and on release tags, as Daventry's: a hosted Mac held each push's run open, waiting.

## The player asks for a folder (2026-12-10)

- Started with no game, as a double-clicked program is, `gue` opens the system's folder dialog
  through SDL (`SdlDialogs` in `Gue.Host.Sdl`, copied from Daventry's: `SDL_ShowOpenFolderDialog`,
  its callback awaited while the events are pumped, and SDL's message boxes). It is internal,
  visible to the player only, so the libraries' public API is unchanged. A folder with no game
  brings a message with "Choose another folder" and "Quit"; Cancel quits. The folder a game was
  found in is kept in `gue/last-folder.txt` in the user's application data, beside the saves, and
  the dialog opens there next time. An unknown `--game` or MT-32 ROM folder given with a picked
  game is reported in a message box as well as on the console.
- The dialog asks for folders only: a story file or the DVD image is still named on the command
  line, or found by picking the folder that holds it.
- `--list` and `--headless` without a game still print the usage, as does a machine with no
  display (SDL's video does not start, as over SSH).
- Checked on Windows 11, the dialog driven through UI Automation and window messages: a folder
  without a game, the message, "Choose another folder", Return to Zork's `scummvm` folder, which
  opened in the window and was remembered; then a new start, the dialog on that folder, and Cancel,
  which exits with 0. Not checked: Linux (the dialog goes through the desktop portal or zenity)
  and macOS.
- On Windows the player is still a console program, so a double-click also opens a console
  window, where its log goes.

## Browser host stages

The games played from a web page, as Daventry's and Distaff's are. Daventry's `Host.Browser` and
`Web` (1.0.x, about 1,800 lines with a 500-line JavaScript module) are copied and renamed, as the
SDL host was; nothing references Daventry. The page holds no game data: the player picks a folder,
and the page may keep it in the browser.

What is known before starting:

- Already in `Gue.Core`, from the copy of Daventry's: `MemoryGameContainer`,
  `SubfolderGameContainer` and the managed `Md5` (the runtime's is not in the browser).
- Threads: MADE and Z-Vision start none, so the single-threaded page ticks them as the SDL host
  does. The Z-machine does: see B1.
- Sizes: Return to Zork's `scummvm` folder is 251 MB, the Infocom stories 78 MB in all, which
  Daventry's way of reading a picked game whole into memory takes (King's Quest 7, 517 MB, plays
  that way). Zork Nemesis's folder is 1.4 GB (`zassets` 631 MB, `Disc2` 392 MB, `Disc3` 387 MB);
  Grand Inquisitor is here only on the 4.6 GB DVD image. See B3.
- The engines read through `IGameContainer.Open`, synchronously; a browser reads a picked file's
  Blob asynchronously.
- Saves are 90 to 120 KB (`rtz.001`, `zgi.001`), so local storage holds a few dozen, as for
  Daventry's SCI games.
- Speed is unknown: the OPL3 and MT-32 emulation, FLAC, the Z-Vision panorama warp at 640x480,
  TrueMotion video and the TrueType text are heavier than anything Daventry's page runs (SCI at
  0.3 to 0.6 ms a tick, interpreted). Measured since: Return to Zork keeps up interpreted (B2);
  Zork Nemesis needs the page compiled ahead of time (B3).

### B0. The host and the page: done (2026-12-10)

- `Gue.Host.Browser`, a Razor class library, copied from `Daventry.Host.Browser` and renamed: the
  canvas driver (its true-colour path was there already, for Daventry's Duck video, in the same
  XRGB8888 as `Surface32`), Web Audio, keys and mouse, local storage saves, the tick scheduler and
  the IndexedDB library of kept games; the JavaScript module as `gue.js`. Changed for GUE: the
  4:3 correction is for 320x200 and 640x400 frames only, as in the SDL window, so Z-Vision's
  640x480 and the Z-machine's screen keep square pixels; files picked without a folder are listed
  under the first one's name. `Gue.Core` shares its internals with it (`SaveCompression`), as with
  GUE's other libraries.
- `Gue.Web`, the standalone WebAssembly page: the folder picker, a story file picker (story and
  Blorb), "Your games", the saves panel, the music choice (AdLib or MT-32) and the MT-32 ROM
  picker, the ROMs kept in IndexedDB (`Mt32RomImage.Data`; `Gue.Audio` unchanged). The engines are
  made through the registry: `MadeEngineProvider.Mt32Roms` carries the ROMs.
- `tests/Gue.Host.Browser.Tests` (27 tests: keys, the tick scheduler, local storage saves, the
  library records) and `tools/BrowserSmoke`, both from Daventry's; the smoke tool's `eval` now
  awaits a promise.
- Packaging: the new package has nothing on nuget.org to be compared with, so it sets
  `FirstRelease` (1.1.0), which `Directory.Build.targets` reads to leave package validation off
  until then.
- Checked in headless Chrome (`tools/BrowserSmoke`, the page published with `-c Release`, not
  ahead of time): Return to Zork picked as its `scummvm` folder (250 MB), both releases detected,
  the opening playing at 0.4 ms a tick on the interpreted runtime with sound (peak 24576, no
  underruns); kept in the browser, listed after a reload and played again from the kept copy.
  Zork I picked as a story file is detected and kept.
- Found: the Z-machine stops on its first tick with `PlatformNotSupportedException`.
  `InterpreterThread` runs Rezrov's interpreter on a thread of its own, as a coroutine, because the
  interpreter blocks for its input; the browser gives .NET no threads. See B1.
- Found: keeping a game in a Chrome profile under the temp folder fails on this machine for most
  files ("Failed to write blobs (IOError)"), small ones too; the same files stored one by one in a
  profile on F: all go in. The antivirus, as with the test projects run at once; not the page's.
  The smoke tool's README says where to put the profile.
- Publishing relinks the WebAssembly runtime natively, so the `wasm-tools` workload is installed
  here: ahead-of-time compilation is available when a stage needs it.

### B1. The Z-machine without a thread: done (2026-12-10)

The interpreter used to wait for input by blocking, in several places: the read and read_char
opcodes; the [MORE] prompt, in the middle of printing; and timed input, where the game's interrupt
routine runs in a nested loop of steps while the read still waits. `InterpreterThread` gave it a
thread to block on, and the browser gives .NET none.

- Done: only the instructions that can wait are awaited: read, read_char, save, restore,
  output_stream and input_stream (both can ask for a file), and the transcript check that runs
  before each instruction. Every other opcode runs on the synchronous path, as before, so the
  interpreter's speed is unchanged. `TickInput` takes the thread's place. It is the key queue and
  input that the interpreter awaits, and an await with nothing given yields to `FrameScheduler`
  until the engine's next tick. Timed input runs out against the scheduler's clock.
  `Step`, `Run` and `Continue` keep their synchronous forms for the tests and tools, and throw if
  the machine would wait.
- [MORE] no longer waits. `BufferedScreen` asks the engine to keep the page as it stands, and the
  game prints on. The kept pages, and Beyond Zork's title screen, are shown in turn, each until a
  key, before any key reaches the game, so the player sees what they saw before.
  `ZMachineEngine.IsShowingMore` and `ScreenText` give what is on show.
- Not chosen: multithreaded WebAssembly, which keeps the thread but is experimental in .NET, not
  supported for Blazor, and needs cross-origin isolation headers that GitHub Pages cannot send;
  and restarting the read opcodes instead, which leaves [MORE] in the middle of printing.
- Checked: all 694 Z-machine tests pass, along with every other test project. The headless
  player plays Zork I, Beyond Zork and Zork Zero, including Zork Zero's paged image band. In the
  page, Zork I is picked, detected, kept and typed through its opening ("open mailbox", "read
  leaflet", "north"), with the status line following.

### B2. The Z-machine and Return to Zork in the page: done (2026-12-10)

Checked in headless Chrome, with the page published in Release and nothing changed to get there:

- Zork I typed through its opening. Beyond Zork, picked with its Blorb: the title picture, the
  character setup, and the Hilltop with its boxed description and map. Zork Zero, picked with its
  Blorb: the border and the room pictures, the banner, the paged [MORE]s, and a click on the
  compass rose's E, which entered "east" and walked to the Kitchen.
- Return to Zork, played from the copy kept in the browser: the intro movie, the credits and play
  in the Valley of the Vultures, with the AdLib music and the CD tracks from the ScummVM folder's
  FLAC files (no track missing). F2, slot 1, "Valley" and "save" wrote `rtz.001` to local storage.
  In a new browser session the save was still listed, the game's F3 screen showed it, and loading
  it went back to the valley. With the MT-32 picked and its 1.07 control and PCM ROMs chosen, the
  page named the ROMs and the game played, its ticks taking about twice as long.
- Measured: 0.3 to 0.6 ms a tick for the Z-machine stories; 0.4 to 2.5 ms for Return to Zork with
  AdLib, and 1.0 to 1.8 ms with the MT-32, against the 16.7 ms a tick at 60 a second. Sound never
  ran short. Ahead-of-time compilation is not needed for these on the development machine; a
  slower machine might still want it. During movies the host ticks 20 to 30 times a second because
  MADE asks to be woken when its next frame is due.
- Found along the way: the DOS folder's CD music is `rtz_NN.ogg`, for DOSBox, which GUE does not
  read; the ScummVM folder's FLAC tracks are the ones to pick, as before.

### B3. Large games: a decision: done (2026-12-10)

Measured in headless Chrome, with the page as it is (every picked file read whole into a
`MemoryGameContainer`):

- The ceiling: the published runtime's WebAssembly memory is capped at 2 GB (Emscripten's heap
  maximum, in `dotnet.native.js`).
- Zork Nemesis's `scummvm` folder (1.4 GB, 3,676 files, the largest 24 MB) is read whole in under
  30 seconds and detected. The heap settles at 1,848 MB and stays there through the title, New
  Game, the opening video and play.
- Too slow interpreted: 22 to 24 ms a tick through the title and the videos, against 16.7 ms, so
  about 42 ticks a second. Sound never ran short.
- Compiled ahead of time (`-p:WasmAot=true`, about two minutes to publish): 1.5 to 1.9 ms a tick
  and 60 ticks a second, from the title through the opening video into the first panorama at the
  Temple of Agrippa, turning with the mouse; the heap is 1,558 MB with the game loaded. The
  download grows from about 5.5 MB to 8.5 MB compressed (the runtime's `.wasm` from 0.9 MB to
  4.4 MB).
- Not faults, though they first looked like ones: Nemesis's title buttons answer only once its
  video has played out, and a video is skipped with Space, not Escape, as in ScummVM.
- Grand Inquisitor is here only as its 4.6 GB DVD image, more than twice the ceiling, so it cannot
  be read whole however the page is built.

Chosen:

- Whole in memory, as now, for Zork Nemesis, with the published page compiled ahead of time. No
  new reading code.
- Grand Inquisitor waits for files read on demand, its own stage (B6), after the page is
  published.
- Not settled, and left to B4: keeping the 1.4 GB folder in the browser; machines with less
  memory, where 1.56 GB of the 2 GB may not be had; and whether a 4 GB ceiling
  (`EmccMaximumHeapSize`) works with the .NET runtime.

### B4. Zork Nemesis in the page: done (2026-12-10)

- Compiled ahead of time by default: `Gue.Web` sets `RunAOTCompilation` when published, and
  `-p:WasmAot=false` publishes interpreted. A build, CI's included, does not ask for the
  `wasm-tools` workload. The WebAssembly SDK publishes again inside the publish with
  `_IsPublishing` cleared and passed on as `_WasmIsPublishing`, so the condition takes either.
- The memory ceiling raised to 4 GB (`EmccMaximumHeapSize`, set only when publishing, as the
  ahead-of-time switch is: the workload manifest counts the property, set at all, as needing
  `wasm-tools`, and set on every build it failed CI's builds, which have no workload). Measured first: from run to run the heap's high-water mark with Nemesis loaded went
  from 1,558 MB to 1,956 MB, as the runtime grows its heap and never gives it back, and the 2 GB
  ceiling would sooner or later have been met. At 4 GB the whole `zork-nemesis` folder (3.3 GB)
  was read, the heap at 3,510 MB, and Nemesis played from it.
- The page lets go of the game playing and the files read for it before it reads another
  (picked twice, Nemesis's heap stayed at 1,851 MB). A file larger than one array holds (2 GB),
  such as Grand Inquisitor's DVD image, is refused before anything is read, with a message
  saying so; running out of memory while reading or playing says so too, rather than leaving
  Blazor's "An unhandled error has occurred" bar. The out-of-memory messages could not be seen:
  no folder at hand is larger than 4 GB without a file over 2 GB.
- Checked in headless Chrome: Nemesis picked as its `scummvm` folder and kept in the browser
  (3,676 files, 1.4 GB, in about 30 seconds; the page counts 1.6 GB kept of 11.6 GB); played from
  the kept copy, read back in about 10 seconds: the title, New Game once its video has played,
  the opening video skipped with Space, the Temple of Agrippa and its panorama turned, the menu
  bar from the top edge, and Ctrl+S saving "Temple" to slot 1 (`znemesis.001`, in ScummVM's
  format, about 160 KB, kept in local storage as 216 KB of base64). In a new browser session the title's Restore listed "Temple"
  and restored the gate it was saved at. Return to Zork, Zork I and Zork Zero again on the
  compiled page.
- Measured, compiled ahead of time: Nemesis 1.5 to 1.7 ms a tick through its videos, 2.0 to
  2.4 ms turning a panorama; Return to Zork 0.2 to 0.3 ms; Zork I 0.1 ms. Sound never ran short.
- The smoke tool gained `ctrl:<letter>` and `move:<x>,<y>`.

### B5. Packages and the published page: done (2026-12-10)

- `Gue.Host.Browser` is the eighth package, first released as 1.1.0 (`FirstRelease`, so it is
  validated against nothing until then). Its public API, 146 entries, is in
  `PublicAPI.Unshipped.txt`, guarded by the analyzer as the other libraries are. `GuePlayer` is
  sealed: a page places it rather than deriving from it, and the render tree the Razor compiler
  generates stays out of the API (the analyzer called its unannotated `BuildRenderTree` RS0041
  otherwise).
- `.github/workflows/pages.yml` publishes `Gue.Web` to GitHub Pages on each `v*` tag and by hand,
  as Daventry's does: the WebAssembly workload its runner's SDK names, the publish (compiled
  ahead of time), a check that the runtime has the 4 GB ceiling, and the `<base>` element
  rewritten for `/gue/`. Checked by hand: the page served from `/gue/` with its base rewritten
  loads, keeps Zork I and plays it.
- The README and the NuGet page: playing in the browser, `Gue.Host.Browser` beside the SDL host,
  an "In the browser" section (what to pick, the music, what is kept and where, memory, the
  ahead-of-time publish), and the browser's limits: Grand Inquisitor's DVD image, no touch input.
  `PackageReleaseNotes` are written for 1.1.0.
- Checked: all seven libraries pack as 1.1.0, the six released ones validated against 1.0.0; the
  browser package carries `gue.js` as a static web asset and depends on `Gue.Core` [1.1.0].
- Left to do by hand, once: Settings > Pages > Source: GitHub Actions, and Settings >
  Environments > github-pages allowing tags matching `v*` to deploy. Then the `v1.1.0` tag
  publishes the packages, the release and the page.

### B6. Grand Inquisitor, files read on demand

- Its DVD image (4.6 GB) cannot be held in the 2 GB the runtime has, so its files are read when
  the game asks for them. Either the runtime in a Web Worker, with the picked files copied once
  into the origin private file system, whose synchronous access handles fit `IGameContainer` as
  it is (the canvas through an `OffscreenCanvas`, sound and input posted between the worker and
  the page); or the files a location needs read ahead, before it is entered, and awaited through
  `FrameScheduler` as the engines' other waits are.
- Then Grand Inquisitor's opening as its walkthrough plays it, as B4 does for Nemesis.

Not planned: touch input (a phone has no keyboard for the Z-machine, and Daventry's page has none
either), and Blazor Server (the engines have to run in the page).

## Later

- Nothing yet.