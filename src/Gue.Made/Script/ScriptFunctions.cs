using Gue.Audio;
using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Made.Graphics;
using Gue.Made.Sound;

namespace Gue.Made.Script;

/// <summary>
/// The kernel functions scripts call with <c>cmd_extend</c>, port of ScummVM's
/// <c>ScriptFunctions</c> (<c>made/scriptfuncs.cpp</c>), with the table Return to Zork uses.
/// Functions that wait are async; the rest finish at once.
/// </summary>
/// <remarks>
/// XMIDI music is not ported yet (ROADMAP M4): its functions log and report what a machine
/// without a music card would, so scripts carry on.
/// </remarks>
public sealed class ScriptFunctions
{
    private delegate ValueTask<short> ExternalFunc(ScriptArgs argv);

    private readonly MadeEngine _vm;
    private readonly List<(string Name, ExternalFunc Func)> _functions = [];

    // the one channel sounds and voices share
    private readonly AudioChannel _audioStream;
    private bool _soundStarted;
    private SoundResource? _soundResource;

    // the sound's length less 100 ms, in milliseconds, for sfSoundPlaying
    private int _soundCheckLength;
    private int _gameAudioVolume = AudioChannel.MaxVolume;

    // the CD drive: the tracks as files beside the game data
    private readonly AudioChannel _cdChannel;

    // what sfGetSoundEnergy walks while a sound plays
    private List<SoundEnergyItem>? _soundEnergyArray;
    private int _soundEnergyIndex;

    public ScriptFunctions(MadeEngine vm)
    {
        _vm = vm;
        _audioStream = new AudioChannel(vm.Mixer.SampleRate);
        vm.Mixer.Add(_audioStream);
        _cdChannel = new AudioChannel(vm.Mixer.SampleRate);
        vm.Mixer.Add(_cdChannel);
        SetupExternalsTable();
    }

    /// <summary>The script asked for sounds to stop when the screen is cleared (voices do).</summary>
    public bool AutoStopSound { get; private set; }

    /// <summary>Called with every kernel call before it runs, for tracing.</summary>
    public Action<string, ScriptArgs>? Trace { get; set; }

    public int Count => _functions.Count;

    public string GetFuncName(int index) => _functions[index].Name;

    public ValueTask<short> Call(int index, ScriptArgs argv)
    {
        if (index >= _functions.Count)
        {
            throw new InvalidOperationException($"ScriptFunctions.Call: invalid function index {index}.");
        }

        var (name, func) = _functions[index];
        Trace?.Invoke(name, argv);
        return func(argv);
    }

    private Screen Screen => _vm.Screen;

    private void SetupExternalsTable()
    {
        void Sync(string name, Func<ScriptArgs, short> func) => _functions.Add((name, argv => new ValueTask<short>(func(argv))));
        void Async(string name, ExternalFunc func) => _functions.Add((name, func));

        // the first 47 are the same in every MADE game
        Sync("sfSystemCall", _ => 0);
        Sync("sfInitGraf", _ => 0);
        Sync("sfRestoreGraf", _ => 0);
        Sync("sfDrawPicture", a => (short)Screen.DrawPic((ushort)a[4], a[3], a[2], a[1], a[0]));
        Sync("sfClearScreen", SfClearScreen);
        Async("sfShowPage", SfShowPage);
        Async("sfPollEvent", SfPollEvent);
        Sync("sfGetMouseX", _ => (short)_vm.EventMouseX);
        Sync("sfGetMouseY", _ => (short)_vm.EventMouseY);
        Sync("sfGetKey", _ => (short)_vm.EventKey);
        Sync("sfSetVisualEffect", a => Done(() => Screen.SetVisualEffectNum(a[0])));
        Sync("sfPlaySound", SfPlaySound);
        Sync("sfPlayMusic", SfPlayMusic);
        Sync("sfStopMusic", _ => 0);
        Sync("sfIsMusicPlaying", _ => 0);
        Sync("sfSetTextPos", _ => 0); // a VGA cursor call in the original, for debugging
        Async("sfFlashScreen", async a => { await Screen.FlashAsync(a[0]); return 0; });
        Sync("sfPlayNote", _ => 0); // The Manhole's piano
        Sync("sfStopNote", _ => 0);
        Sync("sfPlayTele", _ => 0); // The Manhole's telephone
        Sync("sfStopTele", _ => 0);
        Sync("sfHideMouseCursor", _ => Done(() => Screen.ShowMouse(false)));
        Sync("sfShowMouseCursor", _ => Done(() => Screen.ShowMouse(true)));
        Sync("sfGetMusicBeat", _ => (short)((_vm.Millis - _vm.MusicBeatStart) / 360)); // a timer in some games
        Sync("sfSetScreenLock", a => Done(() => Screen.IsScreenLocked = a[0] != 0));
        Sync("sfAddSprite", _ => 0); // the version 2 games' sprite list
        Sync("sfFreeAnim", _ => Done(Screen.ClearChannels));
        Sync("sfDrawSprite", a => (short)Screen.DrawSprite((ushort)a[2], a[1], a[0]));
        Sync("sfEraseSprites", _ => Done(Screen.ClearChannels));
        Async("sfUpdateSprites", async _ => { await Screen.UpdateSpritesAsync(); return 0; });
        Sync("sfGetTimer", a => _vm.GetTimer(a[0]));
        Sync("sfSetTimer", a => Done(() => _vm.SetTimer(a[1], a[0])));
        Sync("sfResetTimer", a => Done(() => _vm.ResetTimer(a[0])));
        Sync("sfAllocTimer", _ => _vm.AllocTimer());
        Sync("sfFreeTimer", a => Done(() => _vm.FreeTimer(a[0])));
        Sync("sfSetPaletteLock", a => Done(() => Screen.IsPaletteLocked = a[0] != 0));
        Sync("sfSetFont", a => Done(() => Screen.SetFont(a[0])));
        Sync("sfDrawText", SfDrawText);
        Sync("sfHomeText", _ => Done(Screen.HomeText));
        Sync("sfSetTextRect", SfSetTextRect);
        Sync("sfSetTextXY", a => Done(() => Screen.SetTextXY(Math.Clamp(a[1], (short)1, (short)318), Math.Clamp(a[0], (short)1, (short)198))));
        Sync("sfSetFontDropShadow", a => Done(() => Screen.SetDropShadowColor(a[0])));
        Sync("sfSetFontColor", a => Done(() => Screen.SetTextColor(a[0])));
        Sync("sfSetFontOutline", a => Done(() => Screen.SetOutlineColor(a[0])));
        Sync("sfLoadMouseCursor", SfLoadMouseCursor);
        Sync("sfSetSpriteGround", a => Done(() => Screen.SetGround(a[0])));
        Sync("sfLoadResText", _ => Unused("sfLoadResText"));

        // Return to Zork and the Richard Scarry discs clip where the version 2 games mask
        Sync("sfSetClipArea", a => Done(() => Screen.SetClipArea((ushort)a[3], (ushort)a[2], (ushort)a[1], (ushort)a[0])));
        Sync("sfSetSpriteClip", a => Done(() => Screen.SetClip(a[0])));

        Sync("sfSoundPlaying", SfSoundPlaying);
        Sync("sfStopSound", _ => Done(StopSound));
        Sync("sfPlayVoice", SfPlayVoice);

        Sync("sfPlayCd", SfPlayCd);
        Sync("sfStopCd", SfStopCd);
        Sync("sfGetCdStatus", _ => _cdChannel.IsPlaying ? (short)1 : (short)0);
        Sync("sfGetCdTime", SfGetCdTime);
        Sync("sfPlayCdSegment", _ => Unused("sfPlayCdSegment"));

        Sync("sfPrintf", a => Done(() => _vm.Host.Log.Debug("made.printf", _vm.Database.GetObjectString(a[a.Count - 1]) ?? string.Empty)));
        Sync("sfClearMono", _ => Unused("sfClearMono"));
        Sync("sfGetSoundEnergy", _ => SfGetSoundEnergy());
        Sync("sfClearText", _ => (short)(Unused("sfClearText") + 1));
        Sync("sfAnimText", _ => Unused("sfAnimText"));
        Sync("sfGetTextWidth", a => a[1] > 0 ? Screen.GetTextWidth(a[0], _vm.Database.GetObjectString(a[1]) ?? string.Empty) : (short)0);
        Async("sfPlayMovie", SfPlayMovie);
        Sync("sfLoadSound", a => _vm.Resources.GetSound(a[0]) is null ? (short)0 : (short)1);
        Sync("sfLoadMusic", _ => 0); // no music player yet
        Sync("sfLoadPicture", a => _vm.Resources.GetPicture(a[0]) is null ? (short)0 : (short)1);
        Sync("sfSetMusicVolume", _ => Unused("sfSetMusicVolume"));
        Sync("sfRestartEvents", _ => 0); // resets the original's event recording, which neither port has
        Sync("sfPlaceSprite", a => (short)Screen.PlaceSprite((ushort)a[3], (ushort)a[2], a[1], a[0]));
        Sync("sfPlaceText", a => (short)Screen.PlaceText((ushort)a[6], (ushort)a[5], a[4], a[3], (ushort)a[2], a[1], a[0]));
        Sync("sfDeleteChannel", a => Done(() => Screen.DeleteChannel((ushort)a[0])));
        Sync("sfGetChannelType", a => Screen.GetChannelType((ushort)a[0]));
        Sync("sfSetChannelState", a => Done(() => Screen.SetChannelState((ushort)a[1], a[0])));
        Sync("sfSetChannelLocation", _ => Unused("sfSetChannelLocation"));
        Sync("sfSetChannelContent", _ => Unused("sfSetChannelContent"));
        Sync("sfSetExcludeArea", a => Done(() => Screen.SetExcludeArea((ushort)a[3], (ushort)a[2], (ushort)a[1], (ushort)a[0])));
        Sync("sfSetSpriteExclude", a => Done(() => Screen.SetExclude(a[0])));
        Sync("sfGetChannelState", a => Screen.GetChannelState((ushort)a[0]));
        Sync("sfPlaceAnim", a => (short)Screen.PlaceAnim((ushort)a[4], (ushort)a[3], a[2], a[1], a[0]));
        Sync("sfSetAnimFrame", a => Done(() => Screen.SetAnimFrame((ushort)a[1], a[0])));
        Sync("sfGetAnimFrame", a => Screen.GetAnimFrame((ushort)a[0]));
        Sync("sfGetAnimFrameCount", a => (short)(_vm.Resources.GetAnimation(a[0])?.Count ?? 0));
        Sync("sfGetPictureWidth", a => (short)(_vm.Resources.GetPicture(a[0])?.Picture.Width ?? 0));
        Sync("sfGetPictureHeight", a => (short)(_vm.Resources.GetPicture(a[0])?.Picture.Height ?? 0));
        Sync("sfSetSoundRate", a => { _vm.SoundRate = a[0]; return 1; });
        Sync("sfDrawAnimPic", a => (short)Screen.DrawAnimPic((ushort)a[5], a[4], a[3], a[2], a[1], a[0]));
        Sync("sfLoadAnim", a => _vm.Resources.GetAnimation(a[0]) is null ? (short)0 : (short)1);
        Sync("sfReadText", _ => Unused("sfReadText"));
        Sync("sfReadMenu", SfReadMenu);
        Sync("sfDrawMenu", SfDrawMenu);
        Sync("sfGetMenuCount", a => (short)(_vm.Resources.GetMenu(a[0])?.Count ?? 0));
        Sync("sfSaveGame", SfSaveGame);
        Sync("sfLoadGame", SfLoadGame);
        Sync("sfGetGameDescription", SfGetGameDescription);
        Sync("sfShakeScreen", _ => 0); // not implemented in ScummVM either
        Sync("sfPlaceMenu", _ => Unused("sfPlaceMenu"));
        Sync("sfSetSoundVolume", SfSetSoundVolume);
        Sync("sfGetSynthType", _ => 0); // ScummVM's kSynthTypeDefault, with no music player
        Sync("sfIsSlowSystem", _ => (short)(_vm.IntroMusicDigital ? 0 : 1)); // picks the intro with or without sound
    }

    private static short Done(Action action)
    {
        action();
        return 0;
    }

    private short Unused(string name)
    {
        _vm.Host.Log.Warning("made.script", $"Unimplemented opcode {name}: no MADE game ScummVM supports uses it.");
        return 0;
    }

    private short Stub(string name, string what)
    {
        _vm.Host.Log.Debug("made.stub", $"{name}: {what}");
        return 0;
    }

    private short SfClearScreen(ScriptArgs argv)
    {
        if (Screen.IsScreenLocked)
        {
            return 0;
        }

        if (AutoStopSound)
        {
            StopSound();
        }

        Screen.ClearScreen();
        return 0;
    }

    private void PlaySound(SoundResource soundRes)
    {
        _audioStream.Play(PcmStream.FromUnsigned8(soundRes.Samples, _vm.SoundRate), _gameAudioVolume);
        _soundEnergyArray = soundRes.Energy;
        _soundEnergyIndex = 0;
        _soundStarted = true;
        _soundResource = soundRes;

        // 100 ms short of the real length: Return to Zork loops sounds by asking whether one has
        // finished and playing it again, which leaves a gap unless the check comes a little early
        int soundLength = soundRes.Samples.Length * 1000 / _vm.SoundRate;
        _soundCheckLength = soundLength > 100 ? soundLength - 100 : 0;
    }

    private void StopSound()
    {
        _audioStream.Stop();
        if (_soundStarted)
        {
            _soundResource = null;
            _soundStarted = false;
        }

        AutoStopSound = false;
    }

    private async ValueTask<short> SfShowPage(ScriptArgs argv)
    {
        await Screen.ShowAsync();
        // ScummVM found 0x38 in the original's debug output; some scripts need a non-zero value
        return 0x38;
    }

    private async ValueTask<short> SfPollEvent(ScriptArgs argv)
    {
        _vm.HandleEvents();
        await Screen.UpdateScreenAndWaitAsync(10);

        short eventNum = (short)_vm.EventNum;
        _vm.EventNum = 0;
        return eventNum;
    }

    /// <summary>sfPlaySound(sound) or sfPlaySound(autoStop, sound).</summary>
    private short SfPlaySound(ScriptArgs argv)
    {
        short soundNum = argv[0];
        StopSound();
        if (argv.Count > 1)
        {
            soundNum = argv[1];
            AutoStopSound = argv[0] == 1;
        }

        if (soundNum > 0 && _vm.Resources.GetSound(soundNum) is { } sound)
        {
            PlaySound(sound);
        }

        return 0;
    }

    /// <summary>Whether the sound is still playing, by the check length; see <see cref="PlaySound"/>.</summary>
    private short SfSoundPlaying(ScriptArgs argv)
    {
        if (!_audioStream.IsPlaying)
        {
            return 0;
        }

        return _audioStream.Elapsed.TotalMilliseconds > _soundCheckLength ? (short)0 : (short)1;
    }

    /// <summary>The energy of the chunk now playing, for the mouths; 0 when the sound is over.</summary>
    private short SfGetSoundEnergy()
    {
        int result = 0;
        if (_audioStream.IsPlaying && _soundEnergyArray is { } energy)
        {
            long played = _audioStream.FramesPlayed;
            while (_soundEnergyIndex < energy.Count)
            {
                var item = energy[_soundEnergyIndex];
                if (played < item.Position)
                {
                    result = item.Energy;
                    break;
                }

                _soundEnergyIndex++;
            }

            if (_soundEnergyIndex >= energy.Count)
            {
                result = 0;
            }
        }

        return (short)result;
    }

    private short SfSetSoundVolume(ScriptArgs argv)
    {
        _gameAudioVolume = Math.Clamp(argv[0] * 25, 0, AudioChannel.MaxVolume);
        _audioStream.Volume = _gameAudioVolume;
        return 0;
    }

    private short SfPlayMusic(ScriptArgs argv)
    {
        _vm.MusicBeatStart = _vm.Millis;
        return Stub("sfPlayMusic", $"music {argv[0]}");
    }

    /// <summary>A voice: stops with the next screen clear, and leaves the energy table as it was.</summary>
    private short SfPlayVoice(ScriptArgs argv)
    {
        short soundNum = argv[0];
        StopSound();
        if (soundNum > 0 && _vm.Resources.GetSound(soundNum) is { } sound)
        {
            _soundResource = sound;
            _audioStream.Play(PcmStream.FromUnsigned8(sound.Samples, _vm.SoundRate), _gameAudioVolume);
            AutoStopSound = true;
            _soundStarted = true;
        }

        return 0;
    }

    /// <summary>Plays a CD track from its file, the way ScummVM's CD manager finds them: track07.flac and the like.</summary>
    private short SfPlayCd(ScriptArgs argv)
    {
        int track = argv[0] - 1;
        _cdChannel.Stop();

        string[] names = [$"track{track}", $"track{track:D2}", $"track_{track}", $"track_{track:D2}"];
        if (names.Select(n => n + ".flac").FirstOrDefault(_vm.Game.Exists) is { } file)
        {
            try
            {
                _cdChannel.Play(new FlacStream(_vm.Game.Open(file)));
            }
            catch (InvalidDataException e)
            {
                _vm.Host.Log.Warning("made.cd", $"{file}: {e.Message}");
            }
        }
        else
        {
            _vm.Host.Log.Warning("made.cd", $"No file for CD track {track} (looked for {names[1]}.flac).");
        }

        _vm.CdTimeStart = _vm.Millis;
        return _cdChannel.IsPlaying ? (short)1 : (short)0;
    }

    private short SfStopCd(ScriptArgs argv)
    {
        if (!_cdChannel.IsPlaying)
        {
            return 0;
        }

        _cdChannel.Stop();
        return 1;
    }

    /// <summary>Time since the track started, in MADE's units (the original read the drive's minute:second:frame position).</summary>
    private short SfGetCdTime(ScriptArgs argv)
    {
        if (!_cdChannel.IsPlaying)
        {
            return 32000;
        }

        int deltaTime = _vm.Millis - _vm.CdTimeStart;
        return (short)(deltaTime / 1000 * 30 + deltaTime % 1000 / 75 * 30 / 75);
    }

    /// <summary>Returns -1 for a movie played to the end, 0 for one cancelled; a movie that cannot be opened counts as finished.</summary>
    private async ValueTask<short> SfPlayMovie(ScriptArgs argv)
    {
        string movieName = _vm.Database.GetObjectString(argv[1]) ?? string.Empty;
        Screen.ShowMouse(false);
        bool completed = await new Video.PmvPlayer(_vm).PlayAsync(movieName);
        Screen.ShowMouse(true);
        return completed ? (short)-1 : (short)0;
    }

    private short SfDrawText(ScriptArgs argv)
    {
        string? text = _vm.Database.GetObjectString(argv[argv.Count - 1]);
        if (text is null)
        {
            return 0;
        }

        // the arguments follow the text, the last pushed first
        Span<short> args = stackalloc short[Math.Max(0, argv.Count - 1)];
        for (int i = 0; i < args.Length; i++)
        {
            args[i] = argv[argv.Count - 2 - i];
        }

        string finalText = argv.Count is >= 1 and <= 5 ? Printf.Format(text, args) : string.Empty;
        Screen.PrintText(finalText);
        return 0;
    }

    private short SfSetTextRect(ScriptArgs argv)
    {
        // the save and load screens use it; argv[0] looks unused
        short x1 = Math.Clamp(argv[4], (short)1, (short)318);
        short y1 = Math.Clamp(argv[3], (short)1, (short)198);
        short x2 = Math.Clamp(argv[2], (short)1, (short)318);
        short y2 = Math.Clamp(argv[1], (short)1, (short)198);
        Screen.SetTextRect(Rect.FromBounds(x1, y1, x2, y2));
        return 0;
    }

    private short SfLoadMouseCursor(ScriptArgs argv)
    {
        if (_vm.Resources.GetPicture(argv[2]) is { } flex)
        {
            Screen.ReplaceCursor(flex.Picture, argv[1], argv[0]);
        }

        return 0;
    }

    private short SfReadMenu(ScriptArgs argv)
    {
        short objectIndex = argv[2];
        short menuIndex = argv[1];
        short textIndex = argv[0];

        if (_vm.Resources.GetMenu(menuIndex) is { } menu)
        {
            string? text = menu.GetString(textIndex);
            _vm.Database.SetObjectString(objectIndex, text);
            return (short)(text?.Length ?? 0);
        }

        _vm.Database.SetObjectString(objectIndex, string.Empty);
        return 0;
    }

    private short SfDrawMenu(ScriptArgs argv)
    {
        if (_vm.Resources.GetMenu(argv[1])?.GetString(argv[0]) is { } text)
        {
            Screen.PrintText(text);
        }

        return 0;
    }

    private short SfSaveGame(ScriptArgs argv)
    {
        short saveNum = argv[2];
        short descObjectIndex = argv[1];
        short version = argv[0];

        if (saveNum > 999)
        {
            return 6;
        }

        return _vm.Database.SaveGame(_vm.Host.Saves, _vm.SavegameFilename(saveNum), _vm.Database.GetObjectString(descObjectIndex), version);
    }

    private short SfLoadGame(ScriptArgs argv)
    {
        short saveNum = argv[1];
        short version = argv[0];
        return saveNum > 999 ? (short)1 : _vm.Database.LoadGame(_vm.Host.Saves, _vm.SavegameFilename(saveNum), version);
    }

    private short SfGetGameDescription(ScriptArgs argv)
    {
        short descObjectIndex = argv[2];
        short saveNum = argv[1];
        short version = argv[0];

        if (saveNum > 999)
        {
            return 1;
        }

        string? description = _vm.Database.GetSavegameDescription(_vm.Host.Saves, _vm.SavegameFilename(saveNum), version);
        _vm.Database.SetObjectString(descObjectIndex, description ?? string.Empty);
        return description is null ? (short)1 : (short)0;
    }
}
