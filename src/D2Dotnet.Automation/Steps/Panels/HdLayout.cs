using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Panels;

// Stage 21 of the architecture's migration: the positions the SampleBot's panels held as constants (GameUi.cs:30-41, the
// inventory grid of InventoryPanel in TownChores.cs, the stash grid and tabs of StashPanel.cs:12-13, the gold buttons of
// TownChores.cs:23 and 475), in one immutable layout the panels are given. The numbers are unchanged; they come from the
// game's HD layout files (data/global/ui/layouts/*hd.json), in reference pixels of a 3840 by 2160 screen.

/// <summary>
/// The game's HD interface layout (data/global/ui/layouts/*hd.json), in reference pixels of a 2160-pixel-high screen.
/// </summary>
/// <remarks>
/// <para>A panel is placed by an anchor (a fraction of the window) plus an offset; its widgets by offsets within it:</para>
/// <list type="bullet">
/// <item>left panels (the character stats, the stash, a shop): anchor (0, 0.397), offset (236, -651), 1162 by 1507
/// (_profilehd.json);</item>
/// <item>right panels (the inventory, the skill tree): anchor (1, 0.397), offset (-1394, -651);</item>
/// <item>the stat buttons (characterstatspanelhd.json): x 436, y 381 / 638 / 895 / 1056 for strength, dexterity,
/// vitality and energy;</item>
/// <item>the skill tree (skillstreepanelhd.json): tabs at x 130, 428, 724 (y 160, 294 by 99) for skilldesc.txt pages
/// 3, 2 and 1; skill buttons at the skillColumn x (253, 515, 775) and skillRow y (296, 478, 654, 834, 1014, 1190) of
/// skilldesc.txt's column and row;</item>
/// <item>the inventory's grid (a right panel) from (93, 897), the stash's personal tab (bankexpansionlayouthd.json, a
/// left panel) 10 by 10 from (89, 219), cells of 98; the stash's tabs from (82, 146), each 195 by 72;</item>
/// <item>the inventory's gold button (459, 1377) and the stash's gold withdraw button (454, 1386);</item>
/// <item>a shop (vendorpanellayouthd.json, a left panel): four tabs from (82, 162), 249 by 75; the goods' grid from
/// (91, 233), cells of 98;</item>
/// <item>the waypoint panel (waypointspaneloriginalhd.json and its expansion version, a left panel): five act tabs from
/// (148, 201), 174 by 70 with -1 between; the act's waypoints from (152, 264), 123 apart;</item>
/// <item>the orifice's ImbueItemsPanel (imbueitemspanelhd.json, a left panel): the ItemDropRegion at (411, 570), 335 by
/// 444; the AcceptModeButton at (520, 1084);</item>
/// <item>the Horadric Cube (horadriccubelayouthd.json, a left panel): the 3 by 4 grid from (431, 534), cells of 98; the
/// Transmute button at (520, 969).</item>
/// </list>
/// </remarks>
public sealed class HdLayout
{
    private HdLayout()
    {
    }

    /// <summary>The layout of the game's HD files (the only one there is).</summary>
    public static HdLayout Default { get; } = new();

    /// <summary>The reference screen's height the layout is drawn for.</summary>
    public double ReferenceHeight { get; } = 2160;

    /// <summary>The reference screen's width.</summary>
    public double ReferenceWidth { get; } = 3840;

    /// <summary>Where the left panels are anchored, as a fraction of the window.</summary>
    public (double X, double Y) LeftAnchor { get; } = (0, 0.397);

    /// <summary>Where the right panels are anchored, as a fraction of the window.</summary>
    public (double X, double Y) RightAnchor { get; } = (1, 0.397);

    /// <summary>The left panels' corner from their anchor.</summary>
    public (int X, int Y) LeftPanel { get; } = (236, -651);

    /// <summary>The right panels' corner from their anchor.</summary>
    public (int X, int Y) RightPanel { get; } = (-1394, -651);

    /// <summary>The stat buttons' x in the character panel.</summary>
    public int StatButtonX { get; } = 436;

    /// <summary>The stat buttons' y: strength, dexterity, vitality, energy.</summary>
    public IReadOnlyList<int> StatButtonY { get; } = [381, 638, 895, 1056];

    /// <summary>The skill tree's tabs' x, left to right (skilldesc.txt pages 3, 2, 1).</summary>
    public IReadOnlyList<int> SkillTabX { get; } = [130, 428, 724];

    /// <summary>The skill tree's tabs' y.</summary>
    public int SkillTabY { get; } = 160;

    /// <summary>A skill tree tab's width.</summary>
    public int SkillTabWidth { get; } = 294;

    /// <summary>A skill tree tab's height.</summary>
    public int SkillTabHeight { get; } = 99;

    /// <summary>The skill buttons' x by skilldesc.txt's column.</summary>
    public IReadOnlyList<int> SkillColumnX { get; } = [253, 515, 775];

    /// <summary>The skill buttons' y by skilldesc.txt's row.</summary>
    public IReadOnlyList<int> SkillRowY { get; } = [296, 478, 654, 834, 1014, 1190];

    /// <summary>Where inside a button to click, in reference pixels from its position; the first that works is kept.</summary>
    public IReadOnlyList<(int X, int Y)> ButtonInsides { get; } = [(40, 40), (20, 20), (60, 60), (0, 0)];

    /// <summary>The inventory's grid, in the right panel.</summary>
    public PanelGrid InventoryGrid { get; } = new(93, 897, 98, 10, 4);

    /// <summary>The stash's personal tab's grid, in the left panel.</summary>
    public PanelGrid StashGrid { get; } = new(89, 219, 98, 10, 10);

    /// <summary>The stash's tabs, left to right, in the left panel.</summary>
    public PanelTabs StashTabs { get; } = new(82, 146, 195, 72);

    /// <summary>The shared tab's arrow to the page before (SharedStashTabContainer's StashLeftArrow), in the left panel.</summary>
    public (int X, int Y) SharedPageLeft { get; } = (369 + 29 + 32, 1211 + 13 + 32);

    /// <summary>The shared tab's arrow to the next page (StashRightArrow), in the left panel.</summary>
    public (int X, int Y) SharedPageRight { get; } = (369 + 327 + 32, 1211 + 13 + 32);

    /// <summary>The inventory's gold button (opens the dialog that puts gold in the stash), in the right panel.</summary>
    public (int X, int Y) GoldButton { get; } = (429 + 30, 1347 + 30);

    /// <summary>The stash's gold withdraw button (opens the dialog that takes gold out), in the left panel.</summary>
    public (int X, int Y) WithdrawButton { get; } = (424 + 30, 1356 + 30);

    // Stage 22: the shop's, the waypoint panel's, the orifice's and the cube's positions (Shop.cs:146-148,
    // Bot.Waypoints.cs:12-15, QuestsAct2.cs:199-202, QuestsAct3.cs:622-628), unchanged.

    /// <summary>A shop's tabs, left to right, in the left panel (a vendor item's page is its tab).</summary>
    public PanelTabs VendorTabs { get; } = new(82, 162, 249, 75);

    /// <summary>A shop's goods' grid, in the left panel.</summary>
    public PanelGrid VendorGrid { get; } = new(91, 233, 98, 10, 10);

    /// <summary>The waypoint panel's act tabs, left to right, in the left panel.</summary>
    public PanelTabs WaypointTabs { get; } = new(148, 201, 173, 70);

    /// <summary>The waypoint panel's first row (its left edge and top), in the left panel.</summary>
    public (int X, int Y) WaypointRow { get; } = (152, 264);

    /// <summary>How far apart the waypoint panel's rows are.</summary>
    public int WaypointRowStep { get; } = 123;

    /// <summary>How far into a waypoint's row it is clicked (on its name).</summary>
    public int WaypointRowInset { get; } = 300;

    /// <summary>The middle of the orifice's ItemDropRegion, where the staff is dropped, in the left panel.</summary>
    public (int X, int Y) ImbueDrop { get; } = (411 + 335 / 2, 570 + 444 / 2);

    /// <summary>The orifice's AcceptModeButton (the cube's transmute button), in the left panel.</summary>
    public (int X, int Y) ImbueAccept { get; } = (520 + 60, 1084 + 40);

    /// <summary>The Horadric Cube's grid, in the left panel.</summary>
    public PanelGrid CubeGrid { get; } = new(431, 534, 98, 3, 4);

    /// <summary>The Horadric Cube's Transmute button, in the left panel.</summary>
    public (int X, int Y) CubeTransmute { get; } = (520 + 60, 969 + 40);

    // The buttons over the world (the panels closed): the mercenary's portrait (hireablespanelhd.json: the second set, at
    // 266 - 206 from the top; 120 by 120, its name under it) and the three that come up over the bottom panel's statues
    // (hudpanelhd.json's StatUp and QuestAlert, SkillUp: 1454 left of the middle and 412 above the bottom, then 406 or
    // 2368 right and 164 up; about 128 by 112; the quest's 210 higher while both of the left ones are up).
    private const int ButtonMargin = 24;
    private static readonly (int Left, int Top, int Right, int Bottom) Portrait = (46, 60 - 19, 46 + 120, 60 + 155);
    private static readonly (int Left, int Top, int Right, int Bottom) StatOrQuestButtons = (-1048, -576 - 210, -1048 + 128, -576 + 112);
    private static readonly (int Left, int Top, int Right, int Bottom) SkillButton = (914, -576, 914 + 128, -576 + 112);

    /// <summary>
    /// True when a point of the window is on (or at the edge of) a button that the game shows over the world: the
    /// mercenary's portrait, or the new stats', new skills' and quest log's. A click there is the button's, not the
    /// world's. (A Teleport aimed on the portrait opened the mercenary's panel, which took every click after it.)
    /// </summary>
    /// <param name="x">Right of the window's middle, in reference pixels.</param>
    /// <param name="y">Below the window's middle, in reference pixels.</param>
    /// <param name="halfWidth">Half the window's width, in reference pixels.</param>
    public bool IsOnWorldButton(double x, double y, double halfWidth)
    {
        static bool On((int Left, int Top, int Right, int Bottom) button, double x, double y) =>
            x > button.Left - ButtonMargin && x < button.Right + ButtonMargin && y > button.Top - ButtonMargin && y < button.Bottom + ButtonMargin;
        var half = ReferenceHeight / 2;
        return On(Portrait, x + halfWidth, y + half) || On(StatOrQuestButtons, x, y - half) || On(SkillButton, x, y - half);
    }
}

/// <summary>A grid of item cells in a panel, in the layout's reference pixels from the panel's corner.</summary>
/// <param name="X">The first cell's left edge.</param>
/// <param name="Y">The first cell's top edge.</param>
/// <param name="Cell">A cell's side.</param>
/// <param name="Columns">The cells across.</param>
/// <param name="Rows">The cells down.</param>
public readonly record struct PanelGrid(int X, int Y, int Cell, int Columns, int Rows)
{
    /// <summary>Where an item of the size spanning <paramref name="cell"/> (its top-left cell) is centred; on an even side, a
    /// quarter of a cell towards that cell.</summary>
    /// <remarks>The game lays a held item round the cursor: an even side's centre lies on the line between two cells, and
    /// the game takes the cell after it. Away from the grid's edge that only lays the item one cell on; at the right or
    /// bottom edge it is off the page, and the click lays nothing. A Unique Halberd (2x4) at the stash's 8,6 stayed on the
    /// cursor at every visit, no cell lit under it (run3758 02:03:47, the recording "stash failure: the Halberd"). An odd
    /// side's centre is the middle of a cell, with no tie.</remarks>
    public (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        (X + Cell * cell.X + Cell * width / 2 - (width % 2 == 0 ? Cell / 4 : 0), Y + Cell * cell.Y + Cell * height / 2 - (height % 2 == 0 ? Cell / 4 : 0));

    /// <summary>Where an item in the grid is centred (its position and its size in cells).</summary>
    public (int X, int Y) CentreOf(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return CentreOfCells((item.Position.X, item.Position.Y), item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1);
    }
}

/// <summary>A row of tabs in a panel, each as wide as the others, in reference pixels from the panel's corner.</summary>
/// <param name="X">The first tab's left edge.</param>
/// <param name="Y">The tabs' top edge.</param>
/// <param name="Width">A tab's width.</param>
/// <param name="Height">A tab's height.</param>
public readonly record struct PanelTabs(int X, int Y, int Width, int Height)
{
    /// <summary>The centre of the tab, counted from 0 at the left.</summary>
    public (int X, int Y) CentreOf(int tab) => (X + Width / 2 + tab * Width, Y + Height / 2);
}
