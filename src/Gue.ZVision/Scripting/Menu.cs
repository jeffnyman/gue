using Gue.ZVision.Common;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Scripting;

/// <summary>
/// MenuParams (<c>scripting/menu.h</c>): where the main menu's four buttons (save, restore,
/// preferences, quit) are and how wide, which button frames to show, and how the menu slides.
/// </summary>
internal sealed record MenuParams(
    (short Width, short X)[] Buttons,
    short MainWidth,
    sbyte IdleFrame,
    sbyte ActiveFrame,
    sbyte ClickedFrame,
    (int X, int Y) ActivePos,
    (int X, int Y) IdlePos,
    short Period,
    short TriggerHeight,
    short ButtonPeriod)
{
    public static MenuParams Nemesis { get; } = new([(120, -1), (144, 120), (128, 264), (120, 392)], 512, -1, 4, 5, (0, 0), (0, -32), 500, 2, 500);

    public static MenuParams GrandInquisitor { get; } = new([(135, 50), (135, 185), (135, 320), (135, 455)], 580, 0, 1, 1, (30, 0), (30, -20), 250, 32, 0);
}

/// <summary>
/// Port of ScummVM's <c>MenuManager</c> (<c>scripting/menu.cpp</c>): the menu bar at the top of the
/// screen, which slides down when the mouse comes to it, with the save, restore, preferences and
/// quit buttons the scripts can disable. The scripts see whether the mouse is in it.
/// </summary>
internal abstract class MenuManager
{
    // the menus, in setEnable's order
    public const int MainMenuSave = 0;
    public const int MainMenuLoad = 1;
    public const int MainMenuPrefs = 2;
    public const int MainMenuExit = 3;
    public const int ItemsMenu = 4;
    public const int MagicMenu = 5;

    protected const sbyte FocusNone = -1;
    protected const sbyte FocusItems = 0;
    protected const sbyte FocusMagic = 1;
    protected const sbyte FocusMain = 2;

    private const int MainMenuHeight = 32;

    private readonly bool[] _enableFlags = new bool[6];
    private readonly LinearScroller[] _buttonAnim = new LinearScroller[4];
    private readonly sbyte[] _mainFrames = new sbyte[4];
    private readonly ZRect[] _menuHotspots = new ZRect[4];
    private ZRect _mainArea;

    protected MenuManager(ZVisionEngine engine, ZRect menuArea, MenuParams parameters)
    {
        Engine = engine;
        Params = parameters;
        MenuArea = menuArea;
        MenuOrigin = (menuArea.Left, menuArea.Top);
        MenuTriggerArea = ZRect.At(menuArea.Left, menuArea.Top, menuArea.Width, parameters.TriggerHeight);
        MainScroller = new Scroller(parameters.ActivePos, parameters.IdlePos, parameters.Period);
        for (int i = 0; i < 4; i++)
        {
            var (width, x) = parameters.Buttons[i];
            _menuHotspots[i] = new ZRect(x, menuArea.Top, x + width, menuArea.Bottom);
            _mainFrames[i] = parameters.IdleFrame;
            _buttonAnim[i] = new LinearScroller(parameters.ActiveFrame, parameters.IdleFrame, parameters.ButtonPeriod);
        }

        SetFocus(FocusNone);
        _mainArea = ZRect.At(MenuOrigin.X + MainScroller.Pos.X, MenuOrigin.Y + MainScroller.Pos.Y, parameters.MainWidth, MainMenuHeight);
        SetEnable(0xFFFF);
    }

    protected ZVisionEngine Engine { get; }

    protected MenuParams Params { get; }

    protected ZRect MenuArea { get; }

    protected (int X, int Y) MenuOrigin { get; }

    protected ZRect MenuTriggerArea { get; }

    protected Scroller MainScroller { get; }

    protected FocusList<sbyte> MenuFocus { get; } = [];

    protected bool Redraw { get; set; } = true;

    protected int MouseOnItem { get; set; } = -1;

    protected Surface555 MainBack { get; set; } = new(0, 0);

    /// <summary>The main menu's buttons and their frames.</summary>
    protected Surface555[][] MainButtons { get; } = [new Surface555[6], new Surface555[6], new Surface555[6], new Surface555[6]];

    /// <summary>The flags menu_bar_enable last set.</summary>
    public ushort MenuBarFlag { get; private set; } = 0xFFFF;

    /// <summary>inMenu: whether the mouse was in the menu when it last moved.</summary>
    public bool InMenu { get; private set; }

    private sbyte MainClicked { get; set; } = -1;

    /// <summary>setEnable: the menu_bar_enable flags, save 0x8, restore 0x4, preferences 0x2, quit 0x1, items 0x100 and spells 0x200.</summary>
    public void SetEnable(ushort flags)
    {
        ReadOnlySpan<ushort> flagMasks = [0x8, 0x4, 0x2, 0x1, 0x100, 0x200];
        MenuBarFlag = flags;
        for (int i = 0; i <= 5; i++)
        {
            _enableFlags[i] = (flags & flagMasks[i]) != 0;
        }
    }

    public bool GetEnable(int menu) => _enableFlags[menu];

    /// <summary>For the widescreen layout, which GUE does not have: the mouse is in the menu.</summary>
    public virtual bool IsInMenu((int X, int Y) pos) => false;

    /// <summary>onMouseUp: a button let go over the one it was pressed on does what it says; quitting asks first.</summary>
    public virtual async ValueTask OnMouseUpAsync((int X, int Y) pos)
    {
        if (MenuFocus.Front == FocusMain)
        {
            MouseOnItem = MouseOverMain(pos);
            if (MouseOnItem == MainClicked)
            {
                switch (MouseOnItem)
                {
                    case MainMenuSave:
                        Engine.ScriptManager.ChangeLocation(new Location('g', 'j', 's', 'e'));
                        CloseMenu();
                        break;
                    case MainMenuLoad:
                        Engine.ScriptManager.ChangeLocation(new Location('g', 'j', 'r', 'e'));
                        CloseMenu();
                        break;
                    case MainMenuPrefs:
                        Engine.ScriptManager.ChangeLocation(new Location('g', 'j', 'p', 'e'));
                        CloseMenu();
                        break;
                    case MainMenuExit:
                        await Engine.QuitAsync(askFirst: true);
                        break;
                }
            }
        }

        MainClicked = -1;

        void CloseMenu()
        {
            SetFocus(FocusNone);
            MainScroller.Reset();
            Redraw = true;
        }
    }

    /// <summary>onMouseDown: an enabled button shows itself pressed.</summary>
    public void OnMouseDown((int X, int Y) pos)
    {
        if (MenuFocus.Front == FocusMain)
        {
            MouseOnItem = MouseOverMain(pos);
            if (MouseOnItem is >= 0 and < 4 && _enableFlags[MouseOnItem])
            {
                MainClicked = (sbyte)MouseOnItem;
                Redraw = true;
            }
        }
    }

    /// <summary>onMouseMove: the menu state the scripts see (2 in the main menu, 0 out of it), and the buttons' highlights.</summary>
    public virtual void OnMouseMove((int X, int Y) pos)
    {
        bool nowInMenu = IsInMenu(pos);
        if (nowInMenu != InMenu)
        {
            Redraw = true;
        }

        InMenu = nowInMenu;
        int lastItem = MouseOnItem;
        var scripts = Engine.ScriptManager;
        switch (MenuFocus.Front)
        {
            case FocusMain:
                if (scripts.GetStateValue(StateKey.MenuState) != 2)
                {
                    scripts.SetStateValue(StateKey.MenuState, 2);
                }

                MouseOnItem = MouseOverMain(pos);
                break;
            case FocusNone:
                if (scripts.GetStateValue(StateKey.MenuState) != 0)
                {
                    scripts.SetStateValue(StateKey.MenuState, 0);
                }

                MouseOnItem = -1;
                break;
        }

        MainScroller.SetActive(MenuFocus.Front == FocusMain);
        for (int i = 0; i < 4; i++)
        {
            _buttonAnim[i].SetActive(MenuFocus[0] == FocusMain && MouseOnItem == i);
        }

        if (lastItem != MouseOnItem)
        {
            Redraw = true;
        }
    }

    /// <summary>process: the sliding and the buttons' frames move on, and the menu is drawn again when anything changed.</summary>
    public virtual void Process(uint deltaTime)
    {
        if (MainScroller.Update(deltaTime))
        {
            var pos = MainScroller.Pos;
            _mainArea = _mainArea.MoveTo(MenuOrigin.X + pos.X, MenuOrigin.Y + pos.Y);
            for (int i = 0; i < 4; i++)
            {
                _menuHotspots[i] = _menuHotspots[i].MoveTo(MenuOrigin.X + Params.Buttons[i].X, MenuOrigin.Y + pos.Y);
            }

            Redraw = true;
        }

        for (int i = 0; i < 4; i++)
        {
            if (_buttonAnim[i].Update(deltaTime))
            {
                _mainFrames[i] = (sbyte)_buttonAnim[i].Pos;
                Redraw = true;
            }
        }

        if (Redraw)
        {
            Engine.RenderManager.ClearMenuSurface();
            RedrawAll();
            Redraw = false;
        }
    }

    protected ZRect MainArea => _mainArea;

    protected bool IsEnabled(int menu) => _enableFlags[menu];

    protected abstract void RedrawAll();

    /// <summary>redrawMain: the main menu's background, and its enabled buttons when it has the focus.</summary>
    protected void RedrawMain()
    {
        var pos = MainScroller.Pos;
        var render = Engine.RenderManager;
        render.BlitSurfaceToMenu(MainBack, pos.X, pos.Y, 0);
        if (MenuFocus.Front == FocusMain)
        {
            for (int i = 0; i < 4; i++)
            {
                if (_enableFlags[i] && _mainFrames[i] >= 0)
                {
                    int frame = MainClicked == i ? Params.ClickedFrame : _mainFrames[i];
                    render.BlitSurfaceToMenu(MainButtons[i][frame], Params.Buttons[i].X, pos.Y, 0);
                }
            }
        }
    }

    protected int MouseOverMain((int X, int Y) pos)
    {
        for (int i = 0; i < 4; i++)
        {
            if (_enableFlags[i] && _menuHotspots[i].Contains(pos.X, pos.Y))
            {
                return i;
            }
        }

        return -1;
    }

    protected void SetFocus(sbyte currentFocus) => MenuFocus.Set(currentFocus);

    protected Surface555 LoadImage(string fileName) => Engine.RenderManager.LoadImage(fileName, transposed: false);
}

/// <summary>MenuNemesis: the main menu only, which drops down over the top of the screen.</summary>
internal sealed class MenuNemesis : MenuManager
{
    public MenuNemesis(ZVisionEngine engine, ZRect menuArea)
        : base(engine, menuArea, MenuParams.Nemesis)
    {
        MainBack = LoadImage("bar.tga");
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                MainButtons[i][j] = LoadImage($"butfrm{i + 1}{j}.tga");
            }
        }
    }

    public override bool IsInMenu((int X, int Y) pos) => MenuTriggerArea.Contains(pos.X, pos.Y) || MenuFocus.Front != FocusNone;

    public override void OnMouseMove((int X, int Y) pos)
    {
        SetFocus(MainArea.Contains(pos.X, pos.Y) || MenuTriggerArea.Contains(pos.X, pos.Y) ? FocusMain : FocusNone);
        base.OnMouseMove(pos);
    }

    protected override void RedrawAll() => RedrawMain();
}

/// <summary>
/// MenuZGI: the main menu in the middle, with the inventory sliding in from the left and the
/// spell book from the right. Clicking an inventory slot swaps it with the item in hand;
/// clicking a spell readies it when the hand is empty or holds a spell.
/// </summary>
internal sealed class MenuZgi : MenuManager
{
    private const int SideMenuHeight = 32;
    private const int SideMenuWidth = 600;
    private const int SideMenuTabWidth = 20;
    private const int MagicWidth = 47;
    private const short SideMenuPeriod = 300;

    private readonly Surface555[] _menuBack = new Surface555[3];
    private readonly Surface555?[][] _items = new Surface555?[50][];
    private readonly uint[] _itemId = new uint[50];
    private readonly Surface555?[][] _magic = new Surface555?[12][];
    private readonly uint[] _magicId = new uint[12];
    private readonly Scroller _itemsScroller = new((0, 0), (SideMenuTabWidth - SideMenuWidth, 0), SideMenuPeriod);
    private readonly Scroller _magicScroller = new((-SideMenuWidth, 0), (-SideMenuTabWidth, 0), SideMenuPeriod);
    private readonly (int X, int Y) _magicOrigin;
    private readonly (int X, int Y) _itemsOrigin;
    private ZRect _magicArea;
    private ZRect _itemsArea;

    public MenuZgi(ZVisionEngine engine, ZRect menuArea)
        : base(engine, menuArea, MenuParams.GrandInquisitor)
    {
        _itemsOrigin = (menuArea.Left, menuArea.Top);
        _magicOrigin = (menuArea.Right, menuArea.Top);
        _magicArea = ZRect.At(_magicOrigin.X + _magicScroller.Pos.X, _magicOrigin.Y + _magicScroller.Pos.Y, SideMenuWidth, SideMenuHeight);
        _itemsArea = ZRect.At(_itemsOrigin.X + _itemsScroller.Pos.X, _itemsOrigin.Y + _itemsScroller.Pos.Y, SideMenuWidth, SideMenuHeight);

        MainBack = LoadImage("gmzau031.tga");
        for (int i = 0; i < 4; i++)
        {
            MainButtons[i][0] = LoadImage($"gmzmu{i:x2}1.tga");
            MainButtons[i][1] = LoadImage($"gmznu{i:x2}1.tga");
        }

        for (int i = 1; i < 4; i++)
        {
            _menuBack[i - 1] = LoadImage($"gmzau{i:x2}1.tga");
        }

        for (int i = 0; i < 50; i++)
        {
            _items[i] = new Surface555?[2];
        }

        for (int i = 0; i < 12; i++)
        {
            _magic[i] = new Surface555?[2];
        }

        SetFocus(FocusMain);
        SetFocus(FocusMagic);
        SetFocus(FocusItems);
        SetFocus(FocusNone);
    }

    public override bool IsInMenu((int X, int Y) pos) => MenuTriggerArea.Contains(pos.X, pos.Y) || MenuFocus.Front != FocusNone;

    public override async ValueTask OnMouseUpAsync((int X, int Y) pos)
    {
        if (!IsInMenu(pos))
        {
            return;
        }

        var scripts = Engine.ScriptManager;
        switch (MenuFocus.Front)
        {
            case FocusItems:
                if (IsEnabled(ItemsMenu))
                {
                    int itemCount = scripts.GetStateValue(StateKey.InvTotalSlots);
                    if (itemCount == 0)
                    {
                        itemCount = 20;
                    }

                    int i = MouseOverItem(pos, itemCount);
                    if (i != -1)
                    {
                        int mouseItem = scripts.GetStateValue(StateKey.InventoryItem);
                        if (mouseItem is >= 0 and < 0xE0)
                        {
                            scripts.InventoryDrop((short)mouseItem);
                            scripts.InventoryAdd((short)scripts.GetStateValue(StateKey.InvStartSlot + (uint)i));
                            scripts.SetStateValue(StateKey.InvStartSlot + (uint)i, mouseItem);
                            Redraw = true;
                        }
                    }
                }

                break;
            case FocusMagic:
                if (IsEnabled(MagicMenu))
                {
                    int i = MouseOverMagic(pos);
                    if (i != -1)
                    {
                        uint itemNum = (uint)scripts.GetStateValue(StateKey.Spell1 + (uint)i);
                        if (itemNum != 0)
                        {
                            itemNum = (uint)(scripts.GetStateValue(StateKey.ReversedSpellbook) == 1 ? 0xEE + i : 0xE0 + i);
                        }

                        if (itemNum != 0 && (scripts.GetStateValue(StateKey.InventoryItem) == 0 || scripts.GetStateValue(StateKey.InventoryItem) >= 0xE0))
                        {
                            scripts.SetStateValue(StateKey.ActiveSpell, (int)itemNum);
                        }
                    }
                }

                break;
            case FocusMain:
                await base.OnMouseUpAsync(pos);
                break;
        }
    }

    public override void OnMouseMove((int X, int Y) pos)
    {
        if (!IsInMenu(pos))
        {
            MainScroller.Reset();
            _magicScroller.Reset();
            _itemsScroller.Reset();
        }

        // the focus to the topmost menu the mouse is over; the list changes as it is walked, as in ScummVM
        for (int i = 0; i < MenuFocus.Count; i++)
        {
            switch (MenuFocus[i])
            {
                case FocusItems:
                    if (_itemsArea.Contains(pos.X, pos.Y))
                    {
                        SetFocus(FocusItems);
                        i = MenuFocus.Count + 1;
                    }

                    break;
                case FocusMagic:
                    if (_magicArea.Contains(pos.X, pos.Y))
                    {
                        SetFocus(FocusMagic);
                        i = MenuFocus.Count + 1;
                    }

                    break;
                case FocusMain:
                    if (MainArea.Contains(pos.X, pos.Y))
                    {
                        SetFocus(FocusMain);
                        i = MenuFocus.Count + 1;
                    }

                    break;
                default:
                    SetFocus(FocusNone);
                    break;
            }
        }

        _itemsScroller.SetActive(MenuFocus.Front == FocusItems);
        _magicScroller.SetActive(MenuFocus.Front == FocusMagic);
        var scripts = Engine.ScriptManager;
        switch (MenuFocus.Front)
        {
            case FocusItems:
                if (IsEnabled(ItemsMenu))
                {
                    int itemCount = Math.Min(scripts.GetStateValue(StateKey.InvTotalSlots), 50);
                    if (itemCount == 0)
                    {
                        itemCount = 20;
                    }

                    int lastItem = MouseOnItem;
                    MouseOnItem = MouseOverItem(pos, itemCount);
                    if (lastItem != MouseOnItem
                        && (scripts.GetStateValue(StateKey.InvStartSlot + (uint)MouseOnItem) != 0 || scripts.GetStateValue(StateKey.InvStartSlot + (uint)lastItem) != 0))
                    {
                        Redraw = true;
                    }
                }

                break;
            case FocusMagic:
                if (IsEnabled(MagicMenu))
                {
                    int lastItem = MouseOnItem;
                    MouseOnItem = MouseOverMagic(pos);
                    if (lastItem != MouseOnItem
                        && (scripts.GetStateValue(StateKey.Spell1 + (uint)MouseOnItem) != 0 || scripts.GetStateValue(StateKey.Spell1 + (uint)lastItem) != 0))
                    {
                        Redraw = true;
                    }
                }

                break;
        }

        base.OnMouseMove(pos);
    }

    public override void Process(uint deltaTime)
    {
        if (_itemsScroller.Update(deltaTime))
        {
            _itemsArea = _itemsArea.MoveTo(_itemsOrigin.X + _itemsScroller.Pos.X, _itemsOrigin.Y + _itemsScroller.Pos.Y);
            Redraw = true;
        }

        if (_magicScroller.Update(deltaTime))
        {
            _magicArea = _magicArea.MoveTo(_magicOrigin.X + _magicScroller.Pos.X, _magicOrigin.Y + _magicScroller.Pos.Y);
            Redraw = true;
        }

        base.Process(deltaTime);
    }

    protected override void RedrawAll()
    {
        if (!InMenu)
        {
            return;
        }

        for (int i = MenuFocus.Count - 1; i >= 0; i--)
        {
            switch (MenuFocus[i])
            {
                case FocusItems:
                    if (IsEnabled(ItemsMenu))
                    {
                        RedrawItems();
                    }

                    break;
                case FocusMagic:
                    if (IsEnabled(MagicMenu))
                    {
                        RedrawMagic();
                    }

                    break;
                case FocusMain:
                    RedrawMain();
                    break;
            }
        }
    }

    private void RedrawMagic()
    {
        int yOrigin = MenuArea.Width;
        var render = Engine.RenderManager;
        var scripts = Engine.ScriptManager;
        render.BlitSurfaceToMenu(_menuBack[FocusMagic], yOrigin + _magicScroller.Pos.X, 0, 0);
        for (int i = 0; i < 12; i++)
        {
            uint curItemId = (uint)scripts.GetStateValue(StateKey.Spell1 + (uint)i);
            if (curItemId != 0)
            {
                curItemId = (uint)(scripts.GetStateValue(StateKey.ReversedSpellbook) == 1 ? 0xEE + i : 0xE0 + i);
            }

            if (curItemId != 0)
            {
                // ScummVM compares with the inventory slot's id here, and so loads the spell's
                // images again on most redraws; they are the same images
                if (_magicId[i] != curItemId)
                {
                    _magic[i][0] = LoadImage($"gmzwu{curItemId:x2}1.tga");
                    _magic[i][1] = LoadImage($"gmzxu{curItemId:x2}1.tga");
                    _magicId[i] = curItemId;
                }

                render.BlitSurfaceToMenu(_magic[i][MouseOnItem == i ? 1 : 0]!, yOrigin + _magicScroller.Pos.X + 28 + MagicWidth * i, 0, 0);
            }
            else
            {
                _magic[i][0] = null;
                _magic[i][1] = null;
                _magicId[i] = 0;
            }
        }
    }

    private void RedrawItems()
    {
        var render = Engine.RenderManager;
        var scripts = Engine.ScriptManager;
        render.BlitSurfaceToMenu(_menuBack[FocusItems], _itemsScroller.Pos.X, 0, 0);
        int itemCount = Math.Min(scripts.GetStateValue(StateKey.InvTotalSlots), 50);
        if (itemCount == 0)
        {
            itemCount = 20;
        }

        int itemWidth = (SideMenuWidth - 28) / itemCount;
        for (int i = 0; i < itemCount; i++)
        {
            uint curItemId = (uint)scripts.GetStateValue(StateKey.InvStartSlot + (uint)i);
            if (curItemId != 0)
            {
                if (_itemId[i] != curItemId)
                {
                    _items[i][0] = LoadImage($"gmzwu{curItemId:x2}1.tga");
                    _items[i][1] = LoadImage($"gmzxu{curItemId:x2}1.tga");
                    _itemId[i] = curItemId;
                }

                render.BlitSurfaceToMenu(_items[i][MouseOnItem == i ? 1 : 0]!, _itemsScroller.Pos.X + itemWidth * i, 0, 0);
            }
            else
            {
                _items[i][0] = null;
                _items[i][1] = null;
                _itemId[i] = 0;
            }
        }
    }

    private int MouseOverItem((int X, int Y) pos, int itemCount)
    {
        int itemWidth = (SideMenuWidth - 28) / itemCount;
        var itemHotspot = ZRect.At(_itemsOrigin.X + _itemsScroller.Pos.X, _itemsOrigin.Y + _itemsScroller.Pos.Y, 28, SideMenuHeight);
        for (int i = 0; i < itemCount; i++)
        {
            if (itemHotspot.Contains(pos.X, pos.Y))
            {
                return i;
            }

            itemHotspot = itemHotspot.Translate(itemWidth, 0);
        }

        return -1;
    }

    private int MouseOverMagic((int X, int Y) pos)
    {
        var magicHotspot = ZRect.At(_magicOrigin.X + _magicScroller.Pos.X + 28, _magicOrigin.Y + _magicScroller.Pos.Y, 28, SideMenuHeight);
        for (int i = 0; i < 12; i++)
        {
            if (magicHotspot.Contains(pos.X, pos.Y))
            {
                return i;
            }

            magicHotspot = magicHotspot.Translate(MagicWidth, 0);
        }

        return -1;
    }
}
