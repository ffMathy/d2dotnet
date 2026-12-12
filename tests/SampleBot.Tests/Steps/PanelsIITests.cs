using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Steps;

// Inside the namespace, so the library's panels come before the SampleBot's forwarders of the same name (global::).
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;

/// <summary>
/// Stage 22 of docs/architecture.md: the shop, the waypoint panel, the NPC menu, the orifice's panel and the cube's
/// panel in <c>D2Dotnet.Automation.Steps.Panels</c>. The layout holds the numbers Shop.cs, Bot.Waypoints.cs,
/// QuestsAct2.cs and QuestsAct3.cs held; the clicks land where they landed and wait as long, under their callers' names;
/// the waypoint panel's tab and row come from <see cref="Areas.Waypoints"/> as they came from levels.txt.
/// </summary>
public sealed partial class PanelsTests
{
    // At the reference size (3840 by 2160) a left panel's click lands on the layout's own pixels plus the panel's corner.
    private static readonly int LeftTop = (int)Math.Round(2160 * 0.397) - 651;

    private static (int X, int Y) Left((int X, int Y) point) => (236 + point.X, LeftTop + point.Y);

    private static (int X, int Y) Right((int X, int Y) point) => (3840 - 1394 + point.X, LeftTop + point.Y);

    [Fact]
    public void The_layout_holds_the_shop_s_the_waypoints_the_orifice_s_and_the_cube_s_numbers()
    {
        var layout = HdLayout.Default;
        // Shop.cs:146-148: four tabs from (82, 162), 249 by 75; the grid from (91, 233), 98-pixel cells.
        Assert.Equal((82 + 249 * 2 + 249 / 2, 162 + 75 / 2), layout.VendorTabs.CentreOf(2));
        Assert.Equal((91 + 98 * 3 + 98 * 2 / 2, 233 + 98 * 1 + 98 * 3 / 2), layout.VendorGrid.CentreOfCells((3, 1), 2, 3));
        // Bot.Waypoints.cs:12-15: tabs from (148, 201), 173 by 70; rows from (152, 264), 123 apart, clicked 300 in.
        Assert.Equal((148 + 173 * 4 + 173 / 2, 201 + 70 / 2), layout.WaypointTabs.CentreOf(4));
        Assert.Equal(((152, 264), 123, 300), (layout.WaypointRow, layout.WaypointRowStep, layout.WaypointRowInset));
        // QuestsAct2.cs:199-202: the drop region at (411, 570), 335 by 444; the button at (520, 1084), clicked (60, 40) in.
        Assert.Equal((411 + 335 / 2, 570 + 444 / 2), layout.ImbueDrop);
        Assert.Equal((580, 1124), layout.ImbueAccept);
        // QuestsAct3.cs:622-628: the 3 by 4 grid from (431, 534), cells of 98; Transmute at (520, 969), clicked (60, 40) in.
        Assert.Equal((431, 534, 98, 3, 4), (layout.CubeGrid.X, layout.CubeGrid.Y, layout.CubeGrid.Cell, layout.CubeGrid.Columns, layout.CubeGrid.Rows));
        Assert.Equal((580, 1009), layout.CubeTransmute);
    }

    [Theory]
    // levels.txt's Waypoint column counted from the act's first, and the act as the tab: the table's places, from 0.
    [InlineData(AreaId.RogueEncampment, 0, 0)]
    [InlineData(AreaId.CatacombsLevel2, 0, 8)]
    [InlineData(AreaId.LutGholein, 1, 0)]
    [InlineData(AreaId.SewersLevel2Act2, 1, 1)]
    [InlineData(AreaId.DryHills, 1, 2)]
    [InlineData(AreaId.CanyonOfTheMagi, 1, 8)]
    [InlineData(AreaId.DuranceOfHateLevel2, 2, 8)]
    [InlineData(AreaId.RiverOfFlame, 3, 2)]
    [InlineData(AreaId.WorldstoneKeepLevel2, 4, 8)]
    public void A_waypoint_s_tab_and_row_come_from_the_library_s_table(AreaId area, int tab, int row)
    {
        Assert.True(WaypointPanel.HasWaypoint(area));
        Assert.Equal((tab, row), WaypointPanel.PlaceOf(area));
    }

    [Fact]
    public void Each_act_s_waypoints_fill_its_tab_from_the_first_row_with_no_gap()
    {
        foreach (var act in Areas.Waypoints.GroupBy(w => w.Value.Tab))
        {
            Assert.InRange(act.Key, 1, 5);
            Assert.Equal(Enumerable.Range(1, act.Count()), act.Select(w => w.Value.Row).Order());
            Assert.Contains(act, w => w.Key.IsTown() && w.Value.Row == 1);
        }

        Assert.False(WaypointPanel.HasWaypoint(AreaId.BloodMoor));
        Assert.Null(WaypointPanel.PlaceOf(AreaId.BloodMoor));
    }

    [Fact]
    public async Task The_waypoint_panel_clicks_the_act_s_tab_then_the_row_as_UseWaypoint_did()
    {
        var (ui, input, clock) = Ui(new Area(0, 0, 3840, 2160), new NoCalibration());
        var reader = new D2Dotnet.Memory.GameReader(new D2Dotnet.Memory.GameProcess(new NoMemory()), new D2Dotnet.Data.GameDatabase(new NoFiles()), default);
        var panel = new WaypointPanel(ui, input, reader, clock, HdLayout.Default);
        Assert.True(await panel.ChooseAsync(AreaId.FarOasis));
        Assert.False(await panel.ChooseAsync(AreaId.BloodMoor));
        Assert.Equal(
            new[]
            {
                ("LeftClick", Left((148 + 173 + 173 / 2, 201 + 35))),
                ("LeftClick", Left((152 + 300, 264 + 123 * 4 + 123 / 2))),
            },
            input.Clicks);
        Assert.Equal(new[] { ("UseWaypoint", 400), ("UseWaypoint", 300) }, clock.Waits);
    }

    [Fact]
    public async Task The_orifice_s_panel_picks_up_drops_and_accepts_as_PlaceStaff_did()
    {
        var (ui, input, clock) = Ui(new Area(0, 0, 3840, 2160), new NoCalibration());
        var reader = new D2Dotnet.Memory.GameReader(new D2Dotnet.Memory.GameProcess(new NoMemory()), new D2Dotnet.Data.GameDatabase(new NoFiles()), default);
        var imbue = new ImbuePanel(ui, reader, clock, HdLayout.Default);
        var staff = new Item { Class = ItemId.HoradricStaff, Position = new Point(5, 0), Location = ItemLocation.Inventory };
        await imbue.PickUpAsync(staff, "SevenTombsQuest.PlaceStaff");
        await imbue.DropAsync("SevenTombsQuest.PlaceStaff");
        await imbue.AcceptAsync("SevenTombsQuest.PlaceStaff");
        Assert.Equal(
            new[]
            {
                ("LeftClick", Right((93 + 98 * 5 + 49, 897 + 49))),
                ("LeftClick", Left((411 + 167, 570 + 222))),
                ("LeftClick", Left((580, 1124))),
            },
            input.Clicks);
        Assert.Equal(
            new[] { ("SevenTombsQuest.PlaceStaff", 400), ("SevenTombsQuest.PlaceStaff", 800), ("SevenTombsQuest.PlaceStaff", 1200) },
            clock.Waits);
        Assert.Equal("ImbueItemsPanel", ImbuePanel.WidgetName);
    }

    [Fact]
    public async Task The_cube_s_panel_clicks_its_cells_and_Transmute_as_HoradricCube_did()
    {
        var (ui, input, clock) = Ui(new Area(0, 0, 3840, 2160), new NoCalibration());
        var reader = new D2Dotnet.Memory.GameReader(new D2Dotnet.Memory.GameProcess(new NoMemory()), new D2Dotnet.Data.GameDatabase(new NoFiles()), default);
        var cube = new CubePanel(ui, reader, clock, HdLayout.Default);
        var horadric = new Item { Class = ItemId.HoradricCube, Position = new Point(0, 0), Location = ItemLocation.Inventory };
        var eye = new Item { Class = ItemId.KhalimsEye, Position = new Point(9, 3), Location = ItemLocation.Inventory };
        await cube.OpenAndSettleAsync(horadric, "HoradricCube.EmptyCube");
        await cube.PickUpFromInventoryAsync(eye, "HoradricCube.Transmute");
        await cube.ClickCellsAsync((1, 2), 1, 1, "HoradricCube.Transmute");
        await cube.TransmuteAsync("HoradricCube.Transmute");
        await cube.PutInInventoryAsync((2, 1), 2, 3, "HoradricCube.Transmute");
        Assert.Equal(
            new[]
            {
                ("RightClick", Right((93 + 49, 897 + 49))),
                ("LeftClick", Right((93 + 98 * 9 + 49, 897 + 98 * 3 + 49))),
                ("LeftClick", Left((431 + 98 + 49, 534 + 98 * 2 + 49))),
                ("LeftClick", Left((580, 1009))),
                ("LeftClick", Right((93 + 98 * 2 + 98, 897 + 98 + 147))),
            },
            input.Clicks);
        Assert.Equal(
            new[]
            {
                ("HoradricCube.EmptyCube", 600), ("HoradricCube.Transmute", 400), ("HoradricCube.Transmute", 400),
                ("HoradricCube.Transmute", 1200), ("HoradricCube.Transmute", 400),
            },
            clock.Waits);
        Assert.Equal((3, 4, 12), (cube.EmptyGrid().Columns, cube.EmptyGrid().Rows, cube.EmptyGrid().FreeCells));
    }

    [Theory]
    [InlineData(MonsterId.Asheara, false, 2)]
    [InlineData(MonsterId.Asheara, true, 3)]
    [InlineData(MonsterId.Akara, true, 1)]
    public void The_shop_s_Trade_row_is_the_SampleBot_s(MonsterId npc, bool mercenaryDead, int row)
    {
        Assert.Equal(row, VendorPanel.TradeOption(npc, mercenaryDead));
        Assert.Equal(global::Shop.TradeOption(npc, mercenaryDead), VendorPanel.TradeOption(npc, mercenaryDead));
    }

    [Fact]
    public void The_SampleBot_keeps_no_shop_waypoint_or_cube_geometry_of_its_own()
    {
        foreach (var type in new[] { typeof(VendorPanel), typeof(WaypointPanel), typeof(NpcDialog), typeof(ImbuePanel), typeof(CubePanel) })
        {
            Assert.Equal("D2Dotnet.Automation.Steps.Panels", type.Namespace);
            Assert.Equal("D2Dotnet.Automation", type.Assembly.GetName().Name);
        }

        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        foreach (var (type, field) in new[]
                 {
                     (typeof(global::Shop), "TabX"), (typeof(global::Shop), "GridX"), (typeof(global::Shop), "VkHome"),
                     // (Stage 69: the SampleBot's HoradricCube forwarder went; the cube is the library's Town.HoradricCube.)
                     (typeof(global::Bot), "WaypointTabX"), (typeof(global::Bot), "WaypointRowX"),
                 })
            Assert.Null(type.GetField(field, all));
        // (Stage 69, step 6: the NPC menu opens and closes the dialog through the NpcInteractor, its INpcDialogOpener; the
        // bot no longer stands between them.)
        Assert.True(typeof(INpcDialogOpener).IsAssignableFrom(typeof(D2Dotnet.Automation.Interaction.NpcInteractor)));
        Assert.False(typeof(INpcDialogOpener).IsAssignableFrom(typeof(global::Bot)));
    }
}
