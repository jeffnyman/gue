using System.Buffers.Binary;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;

namespace Gue.ZVision.Graphics;

/// <summary>
/// A cursor image: ScummVM's <c>ZorkCursor</c> (<c>zvision/graphics/cursors/cursor.cpp</c>), a
/// "ZCR1" file with a hotspot, a size and RGB 555 pixels; colour 0 is see-through.
/// </summary>
internal sealed class ZorkCursor
{
    public static ZorkCursor Empty { get; } = new(0, 0, new Surface555(0, 0));

    private ZorkCursor(int hotspotX, int hotspotY, Surface555 surface)
    {
        HotspotX = hotspotX;
        HotspotY = hotspotY;
        Surface = surface;
    }

    public int HotspotX { get; }

    public int HotspotY { get; }

    public Surface555 Surface { get; }

    /// <summary>The cursor in a file; empty when the file is missing or not a cursor.</summary>
    public static ZorkCursor Load(GameFiles files, string fileName)
    {
        if (!files.Exists(fileName))
        {
            return Empty;
        }

        var data = files.ReadAllBytes(fileName);
        if (data.Length < 12 || BinaryPrimitives.ReadUInt32BigEndian(data) != 0x5A435231)
        {
            return Empty;
        }

        int width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
        int height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(10));
        var surface = new Surface555(width, height);
        for (int i = 0; i < width * height && 12 + i * 2 + 1 < data.Length; i++)
        {
            surface.Data[i] = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12 + i * 2));
        }

        return new ZorkCursor(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4)), BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6)), surface);
    }
}

/// <summary>ScummVM's CursorIndex: the cursors the engine itself picks.</summary>
internal static class CursorIndex
{
    public const int Active = 0;
    public const int DownArr = 3;
    public const int HandPu = 6;
    public const int Idle = 11;
    public const int Left = 12;
    public const int Right = 13;
    public const int UpArr = 17;
    public const int ItemIdle = 18;
    public const int ItemAct = 19;
}

/// <summary>
/// The cursors, port of ScummVM's <c>CursorManager</c> (<c>zvision/graphics/cursors/cursor_manager.cpp</c>):
/// eighteen named cursors, each up and pushed, and two for the item in hand. The cursor is drawn
/// by the engine over the screen it presents, where ScummVM hands it to its backend.
/// </summary>
internal sealed class CursorManager
{
    private const int NumCursors = 18;

    private static readonly string[] CursorNames =
    [
        "active", "arrow", "backward", "downarrow", "forward", "handpt", "handpu", "hdown", "hleft",
        "hright", "hup", "idle", "leftarrow", "rightarrow", "suggest_surround", "suggest_tilt", "turnaround", "zuparrow",
    ];

    private static readonly string[] ZgiCursorFileNames =
    [
        "g0gbc011.zcr", "g0gac011.zcr", "g0gac021.zcr", "g0gac031.zcr", "g0gac041.zcr", "g0gac051.zcr", "g0gac061.zcr", "g0gac071.zcr", "g0gac081.zcr",
        "g0gac091.zcr", "g0gac101.zcr", "g0gac011.zcr", "g0gac111.zcr", "g0gac121.zcr", "g0gac131.zcr", "g0gac141.zcr", "g0gac151.zcr", "g0gac161.zcr",
    ];

    private static readonly string[] NemesisCursorFileNames =
    [
        "00act", "arrow", "back", "down", "forw", "handpt", "handpu", "hdown", "hleft",
        "hright", "hup", "00idle", "left", "right", "ssurr", "stilt", "turn", "up",
    ];

    private readonly GameFiles _files;
    private readonly ZVisionGameId _gameId;
    private readonly ZorkCursor[,] _cursors = new ZorkCursor[NumCursors + 2, 2];
    private bool _cursorIsPushed;
    private int _item;
    private int _lastItem;
    private int _currentCursor = CursorIndex.Idle;

    public CursorManager(GameFiles files, ZVisionGameId gameId)
    {
        _files = files;
        _gameId = gameId;
        for (int i = 0; i < NumCursors; i++)
        {
            if (gameId == ZVisionGameId.Nemesis)
            {
                // arrowa.zcr and arrowb.zcr are missing
                (_cursors[i, 0], _cursors[i, 1]) = i == 1
                    ? (ZorkCursor.Empty, ZorkCursor.Empty)
                    : (Load($"{NemesisCursorFileNames[i]}a.zcr"), Load($"{NemesisCursorFileNames[i]}b.zcr"));
            }
            else
            {
                // the pushed cursor's name has its fourth letter two on: g0gac011 and g0gcc011
                string up = ZgiCursorFileNames[i];
                _cursors[i, 0] = Load(up);
                _cursors[i, 1] = Load(up[..3] + (char)(up[3] + 2) + up[4..]);
            }
        }

        _cursors[NumCursors, 0] = _cursors[NumCursors, 1] = ZorkCursor.Empty;
        _cursors[NumCursors + 1, 0] = _cursors[NumCursors + 1, 1] = ZorkCursor.Empty;
        Current = _cursors[CursorIndex.Idle, 0];
    }

    /// <summary>The cursor to draw.</summary>
    public ZorkCursor Current { get; private set; }

    /// <summary>Whether the cursor is shown (the cursor action).</summary>
    public bool Visible { get; private set; } = true;

    /// <summary>The cursor the engine last chose, a <see cref="CursorIndex"/> value.</summary>
    public int CurrentCursorId => _currentCursor;

    /// <summary>setItemID: the item in hand, whose idle and active cursors replace the hand's.</summary>
    public void SetItemId(int id)
    {
        if (id == _item)
        {
            return;
        }

        if (id != 0)
        {
            if (_gameId == ZVisionGameId.Nemesis)
            {
                _cursors[NumCursors, 0] = Load($"{id:D2}idlea.zcr");
                _cursors[NumCursors, 1] = Load($"{id:D2}idleb.zcr");
                _cursors[NumCursors + 1, 0] = Load($"{id:D2}acta.zcr");

                // ScummVM loads the pushed active cursor over the unpushed one, leaving the pushed one as it was
                _cursors[NumCursors + 1, 0] = Load($"{id:D2}actb.zcr");
            }
            else
            {
                _cursors[NumCursors, 0] = Load($"g0bac{id:x2}1.zcr");
                _cursors[NumCursors, 1] = Load($"g0bcc{id:x2}1.zcr");
                _cursors[NumCursors + 1, 0] = Load($"g0bbc{id:x2}1.zcr");
                _cursors[NumCursors + 1, 1] = Load($"g0bdc{id:x2}1.zcr");
            }
        }

        _item = id;
        ChangeCursor(CursorIndex.Idle);
    }

    public void CursorDown(bool pushed)
    {
        if (_cursorIsPushed == pushed)
        {
            return;
        }

        _cursorIsPushed = pushed;
        Current = _cursors[_currentCursor, _cursorIsPushed ? 1 : 0];
    }

    /// <summary>changeCursor: one of the named cursors; with an item in hand, the hand cursors become the item's.</summary>
    public void ChangeCursor(int id)
    {
        if (_item != 0 && id is CursorIndex.Active or CursorIndex.Idle or CursorIndex.HandPu)
        {
            id = id == CursorIndex.Idle ? CursorIndex.ItemIdle : CursorIndex.ItemAct;
        }

        if (_currentCursor != id || (id is CursorIndex.ItemAct or CursorIndex.ItemIdle && _lastItem != _item))
        {
            _currentCursor = id;
            _lastItem = _item;
            Current = _cursors[_currentCursor, _cursorIsPushed ? 1 : 0];
        }
    }

    /// <summary>getCursorId: a cursor by the name the controls give it; the idle one when the name is unknown.</summary>
    public static int GetCursorId(string name)
    {
        int index = Array.IndexOf(CursorNames, name);
        return index >= 0 ? index : CursorIndex.Idle;
    }

    public void ShowMouse(bool visible) => Visible = visible;

    private ZorkCursor Load(string fileName) => ZorkCursor.Load(_files, fileName);
}
