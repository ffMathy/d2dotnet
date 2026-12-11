using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Panels;

// Stage 21 of docs/architecture.md: the positions the SampleBot's panels held as constants (GameUi.cs:30-41, the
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
/// <item>the inventory's gold button (459, 1377) and the stash's gold withdraw button (454, 1386).</item>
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

    /// <summary>The inventory's gold button (opens the dialog that puts gold in the stash), in the right panel.</summary>
    public (int X, int Y) GoldButton { get; } = (429 + 30, 1347 + 30);

    /// <summary>The stash's gold withdraw button (opens the dialog that takes gold out), in the left panel.</summary>
    public (int X, int Y) WithdrawButton { get; } = (424 + 30, 1356 + 30);
}

/// <summary>A grid of item cells in a panel, in the layout's reference pixels from the panel's corner.</summary>
/// <param name="X">The first cell's left edge.</param>
/// <param name="Y">The first cell's top edge.</param>
/// <param name="Cell">A cell's side.</param>
/// <param name="Columns">The cells across.</param>
/// <param name="Rows">The cells down.</param>
public readonly record struct PanelGrid(int X, int Y, int Cell, int Columns, int Rows)
{
    /// <summary>Where an item of the size spanning <paramref name="cell"/> (its top-left cell) is centred.</summary>
    public (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        (X + Cell * cell.X + Cell * width / 2, Y + Cell * cell.Y + Cell * height / 2);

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
