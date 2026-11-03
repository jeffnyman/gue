namespace Gue.ZVision.Scripting;

/// <summary>The state keys the engine itself reads or writes: ScummVM's <c>StateKey</c> enum.</summary>
internal static class StateKey
{
    public const uint World = 3;
    public const uint Room = 4;
    public const uint Node = 5;
    public const uint View = 6;
    public const uint ViewPos = 7;
    public const uint KeyPress = 8;
    public const uint InventoryItem = 9;
    public const uint LMouse = 10;

    /// <summary>The key that does not set: a result written to it goes nowhere.</summary>
    public const uint NotSet = 11;
    public const uint Rounds = 12;
    public const uint Venus = 13;
    public const uint RMouse = 18;
    public const uint MenuState = 19;
    public const uint RestoreFlag = 20;
    public const uint Quitting = 39;
    public const uint LastWorld = 40;
    public const uint LastRoom = 41;
    public const uint LastNode = 42;
    public const uint LastView = 43;
    public const uint LastViewPos = 44;
    public const uint MenuLastWorld = 45;
    public const uint MenuLastRoom = 46;
    public const uint MenuLastNode = 47;
    public const uint MenuLastView = 48;
    public const uint MenuLastViewPos = 49;
    public const uint KbdRotateSpeed = 50;
    public const uint Subtitles = 51;
    public const uint StreamSkipKey = 52;
    public const uint RotateSpeed = 53;
    public const uint Volume = 56;
    public const uint Qsound = 57;
    public const uint VenusEnable = 58;
    public const uint HighQuality = 59;
    public const uint VideoLineSkip = 65;

    /// <summary>0 = Windows, otherwise DOS.</summary>
    public const uint Platform = 66;
    public const uint InstallLevel = 67;
    public const uint CountryCode = 68;

    /// <summary>1 = Pentium, otherwise 486.</summary>
    public const uint Cpu = 69;
    public const uint MovieCursor = 70;
    public const uint NoTurnAnim = 71;

    /// <summary>0 = plenty of memory, otherwise under 8 MB.</summary>
    public const uint Win958 = 72;
    public const uint ShowErrorDlg = 73;
    public const uint DebugCheats = 74;
    public const uint JapanFonts = 75;

    /// <summary>How scopes run their puzzles: 0 = Grand Inquisitor, 1 = Nemesis.</summary>
    public const uint ExecScopeStyle = 76;
    public const uint Brightness = 77;
    public const uint MpegMovies = 78;
    public const uint Ef9R = 91;
    public const uint Ef9G = 92;
    public const uint Ef9B = 93;
    public const uint Ef9Speed = 94;
    public const uint InvCntSlot = 100;
    public const uint Inv1Slot = 101;
    public const uint Inv49Slot = 149;

    // Grand Inquisitor only
    public const uint InvTotalSlots = 150;
    public const uint InvStartSlot = 151;
    public const uint Spell1 = 191;
    public const uint ActiveSpell = 205;
    public const uint ReversedSpellbook = 206;
}
