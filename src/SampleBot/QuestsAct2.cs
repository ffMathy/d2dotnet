using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Screen;

/// <summary>
/// A quest item from a container at the end of a level: see the library's <see cref="D2Dotnet.Automation.Quests.FetchQuest"/>
/// and its Act 2 classes.
/// </summary>
// Stage 55 of docs/architecture.md: moved to the library's Quests.FetchQuest, on QuestSteps' Travel and FetchFrom; the
// list's three are Quests.Act2.FetchHoradricCube, FetchStaffOfKings and TaintedSun, each done as the list's lambda said.
// A forwarder until stage 69 (its place, its id and its title are the list's).
internal sealed class FetchQuestItem(QuestId id, ItemId item) : IQuest
{
    public QuestId Id => id;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public void Run(Bot bot) => RunOf(bot).Run(MovedQuests.Context);

    // The fetch made anew round the bot asking (it keeps nothing of its own), by the item it fetches.
    private D2Dotnet.Automation.Quests.FetchQuest RunOf(Bot bot) => item switch
    {
        ItemId.HoradricCube => new D2Dotnet.Automation.Quests.Act2.FetchHoradricCube(bot.QuestServices),
        ItemId.StaffOfKings => new D2Dotnet.Automation.Quests.Act2.FetchStaffOfKings(bot.QuestServices),
        ItemId.AmuletOfTheViper => new D2Dotnet.Automation.Quests.Act2.TaintedSun(bot.QuestServices),
        _ => throw new ArgumentOutOfRangeException(nameof(item), item, "No Act 2 fetch of this item."),
    };
}

/// <summary>
/// The Horadric Staff: the Staff of Kings and the Amulet of the Viper put into the Horadric Cube and transmuted
/// (horadriccubelayouthd.json, a left panel: the 3 by 4 grid from (431, 534), cells of 98; the Transmute button at
/// (520, 969)). The staff comes out where the shaft was, and goes back to the inventory.
/// </summary>
internal sealed class TransmuteStaffQuest : IQuest
{
    private const int GridX = 431, GridY = 534, Cell = 98, ButtonX = 520, ButtonY = 969;

    public QuestId Id => QuestId.Act2TheHoradricStaff;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act2.StaffDone(bot);

    public void Run(Bot bot)
    {
        Bot.Log("The Horadric Staff: the shaft and the amulet into the cube.");
        bot.TravelTo(bot.Town);
        var ui = bot.Ui;
        bot.ClosePanels();
        // A free column of four for the staff that comes out (with a full inventory it was dropped in town).
        bot.MakeRoomFor(1, 4, dropKept: true);
        InventoryPanel.Open(bot);
        var cube = Carried(bot).FirstOrDefault(i => i.Class == ItemId.HoradricCube) ?? throw new Stuck("No Horadric Cube in the inventory.");
        ui.ClickRightPanel(InventoryPanel.CentreOf(cube), right: true);
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && !bot.Reader.ReadMenus().Cube)
            Clock.Sleep(TimeSpan.FromMilliseconds(100), "TransmuteStaffQuest.Run");
        if (!bot.Reader.ReadMenus().Cube)
            throw new Stuck("The Horadric Cube did not open.");

        // The shaft (1 by 3) in the first column, the amulet in the last.
        Put(bot, ui, ItemId.StaffOfKings, (GridX + Cell / 2, GridY + Cell * 3 / 2));
        Put(bot, ui, ItemId.AmuletOfTheViper, (GridX + Cell * 2 + Cell / 2, GridY + Cell / 2));
        ui.ClickLeftPanel((ButtonX + 60, ButtonY + 40));
        Clock.Sleep(TimeSpan.FromMilliseconds(1200), "TransmuteStaffQuest.Run");

        // The Horadric Staff (1 by 4) out of the first column, into the first free column of the inventory.
        ui.ClickLeftPanel((GridX + Cell / 2, GridY + Cell * 2));
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "TransmuteStaffQuest.Run");
        if (InventoryPanel.FreePlace(Carried(bot), 1, 4) is { } place)
        {
            ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, 1, 4));
            Clock.Sleep(TimeSpan.FromMilliseconds(400), "TransmuteStaffQuest.Run");
        }

        bot.ClosePanels();
        bot.ClearCursor();
        bot.PickUpNearby(10);
        if (!Act2.HasStaff(bot))
            throw new Stuck("No Horadric Staff after the transmute.");
        Bot.Log("The Horadric Staff is made.");
        bot.Proof("the Horadric Staff");
    }

    // An item of the inventory onto the cursor, and down into the cube at the point.
    private static void Put(Bot bot, GameUi ui, ItemId item, (int X, int Y) at)
    {
        var carried = Carried(bot).FirstOrDefault(i => i.Class == item) ?? throw new Stuck($"No {item} in the inventory.");
        ui.ClickRightPanel(InventoryPanel.CentreOf(carried));
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "TransmuteStaffQuest.Put");
        ui.ClickLeftPanel(at);
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "TransmuteStaffQuest.Put");
    }

    private static List<Item> Carried(Bot bot) =>
        bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
}

/// <summary>The Arcane Sanctuary and the Summoner: see the library's <see cref="D2Dotnet.Automation.Quests.Act2.TheSummoner"/>.</summary>
// Stage 55 of docs/architecture.md: moved verbatim to the library's Quests.Act2.TheSummoner (and Act2.ToCanyon to
// Quests.Act2.ArcaneSanctuary.ToCanyon). A forwarder until stage 69.
internal sealed class SummonerQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act2.TheSummoner RunOf(Bot bot) => new(bot.QuestServices, bot);

    public QuestId Id => QuestId.Act2TheSummoner;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public void Run(Bot bot) => RunOf(bot).Run(MovedQuests.Context);
}

/// <summary>The Seven Tombs: see the library's <see cref="D2Dotnet.Automation.Quests.Act2.SevenTombs"/>.</summary>
// Stage 55 of docs/architecture.md: moved verbatim to the library's Quests.Act2.SevenTombs (PlaceStaff and EnterLair with
// it). A forwarder until stage 69.
internal sealed class SevenTombsQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act2.SevenTombs RunOf(Bot bot) => new(bot.QuestServices, bot);

    public QuestId Id => QuestId.Act2TheSevenTombs;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public void Run(Bot bot) => RunOf(bot).Run(MovedQuests.Context);
}

/// <summary>What the Act 2 quests share.</summary>
// Stage 55 of docs/architecture.md: moved verbatim to the library's Quests.Act2.StaffProgress and SevenTombs.TrueTomb;
// forwarders until stage 69 (Act2.ToCanyon moved to Quests.Act2.ArcaneSanctuary, its callers with it).
internal static class Act2
{
    public static bool HasStaff(Bot bot) => D2Dotnet.Automation.Quests.Act2.StaffProgress.HasStaff(bot);

    /// <summary>True once the staff is in the orifice (the Horadric Staff quest is done and the staff is gone).</summary>
    public static bool StaffPlaced(Bot bot) => D2Dotnet.Automation.Quests.Act2.StaffProgress.StaffPlaced(bot);

    /// <summary>The Horadric Staff made or used: its pieces are no longer wanted.</summary>
    public static bool StaffDone(Bot bot) => D2Dotnet.Automation.Quests.Act2.StaffProgress.StaffDone(bot);

    /// <summary>The tomb whose level places the Horadric Orifice.</summary>
    public static AreaId? TrueTomb(Bot bot) => D2Dotnet.Automation.Quests.Act2.SevenTombs.TrueTomb(bot);
}
