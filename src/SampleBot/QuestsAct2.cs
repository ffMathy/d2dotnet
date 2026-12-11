using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Screen;

/// <summary>
/// A quest item from a container at the end of a level: the Horadric Cube's chest (Halls of the Dead 3), the Staff of
/// Kings' chest (Maggot Lair 3), the Tainted Sun altar's Amulet of the Viper (Claw Viper Temple 2). Travel there, walk
/// up to where the level places the container, fight what guards it, click it and pick up what it drops.
/// </summary>
internal sealed class FetchQuestItem(QuestId id, AreaId area, ObjectId container, ItemId item, Func<Bot, bool> done) : IQuest
{
    public QuestId Id => id;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => done(bot);

    public void Run(Bot bot)
    {
        bot.QuestItems.Add(item);
        Bot.Log($"{id}: the {item} from the {container} in {area}.");
        bot.TravelTo(area);
        var spot = bot.PresetPosition(container) ?? throw new Stuck($"{area} has no {container}.");
        bot.WalkTo(bot.GridHere(), spot, arriveWithin: 8, fight: true);
        bot.FightNearby(25);
        bot.Proof($"at the {container}");
        bool Dropped() => bot.Reader.ReadInventory().Items.Any(i => i.Class == item);
        if (!Dropped())
            bot.UseObject(container, until: Dropped);
        Clock.Sleep(TimeSpan.FromMilliseconds(500), "FetchQuestItem.Run");
        bot.FightNearby(15);
        bot.PickUpNearby();
        if (!bot.HasItem(item))
            throw new Stuck($"The {item} is not in the inventory.");
        Bot.Log($"{id}: got the {item}.");
        bot.Proof($"got the {item}");
    }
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

/// <summary>
/// The Arcane Sanctuary and the Summoner: through the palace cellars to the sanctuary's portal, to where the level
/// places Horazon's Journal (the Summoner stands by it), the Summoner killed, the journal read; its red portal leads to
/// the Canyon of the Magi, whose waypoint is then taken (activated on arrival).
/// </summary>
internal sealed class SummonerQuest : IQuest
{
    public QuestId Id => QuestId.Act2TheSummoner;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) =>
        bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act2TheSummoner) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0)
        && bot.HasWaypoint(bot.Player(), AreaId.CanyonOfTheMagi);

    public void Run(Bot bot)
    {
        Act2.ToCanyon(bot, killSummoner: true);
        bot.Proof("in the Canyon of the Magi");
    }
}

/// <summary>
/// The Seven Tombs: the true tomb is the one whose level places the Horadric Orifice; the staff goes into the orifice,
/// the way down to Duriel opens beside it; Duriel killed, Tyrael talked to in his lair, then Jerhyn in town.
/// </summary>
internal sealed class SevenTombsQuest : IQuest
{
    public QuestId Id => QuestId.Act2TheSevenTombs;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) =>
        bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act2TheSevenTombs) is var status
        // (Duriel dead, Tyrael and Jerhyn talked to: the primary goal is met, 0x2334, and the quest log says to talk to
        // Meshif, which the journey east does.)
        && (status.IsGoalMet()
            // (Tyrael talked to, the quest log saying to talk to Meshif: InProgress4 and 5, 0x0F34 in Nightmare, with no
            // primary goal bit; not taken as done, she left for a new game and fought Duriel again.)
            || (status & (QuestStatus.InProgress4 | QuestStatus.InProgress5)) == (QuestStatus.InProgress4 | QuestStatus.InProgress5));

    public void Run(Bot bot)
    {
        // (From another act, Lut Gholein first: the tombs are found in the map of the act she is in. After a restart she
        // woke in Act 1 for a reward, the tombs were looked for there, and the bot stopped five times in a row.)
        if (bot.Act.Act != ActId.Act2)
            bot.TravelTo(AreaId.LutGholein);
        var tomb = Act2.TrueTomb(bot) ?? throw new BotStopped("No tomb of the act places the Horadric Orifice.");
        Bot.Log($"The Seven Tombs: the true tomb is {tomb}.");
        // Back from town after a flight: through her portal, Duriel as hurt as she left him.
        if (bot.Player().Area != AreaId.DurielsLair)
            bot.ReturnThroughPortal(AreaId.DurielsLair);
        if (bot.Player().Area != AreaId.DurielsLair)
        {
            if (!bot.HasWaypoint(bot.Player(), AreaId.CanyonOfTheMagi))
                Act2.ToCanyon(bot, killSummoner: false);
            bot.TravelTo(tomb);
            if (!Act2.StaffPlaced(bot))
                PlaceStaff(bot);
            EnterLair(bot);
        }

        // A way out first, opened where she lands (Duriel is a few steps off): a flight is a walk into it then, not a
        // cast under his blows, and the way back keeps the life he lost.
        if (bot.Reader.ReadMonsters().Any(m => m.Class == MonsterId.Duriel && m.IsEnemy))
            bot.OpenPortalHere();
        if (bot.Reader.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Duriel && m.IsEnemy) is { } duriel)
        {
            Bot.Log($"Duriel found (life {duriel.LifePercent}%).");
            bot.Proof("Duriel found");
            bot.Fight(duriel.Id, seconds: 180);
        }

        // Tyrael waits behind the lair's door.
        if (bot.Reader.ReadMonsters().All(m => m.Class != MonsterId.Duriel || !m.IsEnemy))
        {
            bot.Proof("Duriel dead");
            // (Their speeches let run in full: cut short, the quest was not done, and Duriel was fought again.)
            bot.TalkTo(MonsterId.Tyrael, speech: 25);
            Bot.Log($"After Tyrael: {bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act2TheSevenTombs)}.");
            bot.TravelTo(bot.Town);
            bot.TalkTo(MonsterId.Jerhyn, speech: 20);
            Bot.Log($"After Jerhyn: {bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act2TheSevenTombs)}.");
            bot.ProofQuestLog("after Duriel");
        }
    }

    // The staff into the orifice: the orifice clicked opens the ImbueItemsPanel (imbueitemspanelhd.json, a left panel:
    // the ItemDropRegion at (411, 570), 335 by 444; the AcceptModeButton, the cube's transmute button, at (520, 1084))
    // with the inventory; the staff picked up there and dropped into the region, then the button.
    private const int DropX = 411 + 335 / 2, DropY = 570 + 444 / 2, AcceptX = 520 + 60, AcceptY = 1084 + 40;

    private static void PlaceStaff(Bot bot)
    {
        var orifice = bot.PresetPosition(ObjectId.HoradricOrifice) ?? throw new Stuck("This tomb has no orifice.");
        bot.WalkTo(bot.GridHere(), orifice, arriveWithin: 5, fight: true);
        bot.FightNearby(20);
        if (!bot.UseObject(ObjectId.HoradricOrifice, until: () => bot.Reader.IsWidgetShown("ImbueItemsPanel")))
            throw new Stuck("The orifice's panel did not open.");
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "SevenTombsQuest.PlaceStaff");
        var ui = bot.Ui;
        InventoryPanel.Open(bot);
        var staff = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.HoradricStaff)
            ?? throw new Stuck("No Horadric Staff in the inventory.");
        ui.ClickRightPanel(InventoryPanel.CentreOf(staff));
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "SevenTombsQuest.PlaceStaff");
        ui.ClickLeftPanel((DropX, DropY));
        Clock.Sleep(TimeSpan.FromMilliseconds(800), "SevenTombsQuest.PlaceStaff");
        bot.Proof("the staff dropped on the orifice");
        // The button (the staff in the slot is the orifice's item then: owned by no one, no longer the player's).
        ui.ClickLeftPanel((AcceptX, AcceptY));
        Clock.Sleep(TimeSpan.FromMilliseconds(1200), "SevenTombsQuest.PlaceStaff");
        bot.Proof("the orifice's button");
        bot.ClosePanels();
        bot.ClearCursor();
        if (!Act2.StaffPlaced(bot))
            throw new Stuck("The staff did not go into the orifice.");
        Bot.Log("The Horadric Staff is in the orifice.");
        bot.Proof("the staff in the orifice");
    }

    // Down the way to Duriel that opens by the orifice.
    private static void EnterLair(Bot bot)
    {
        // (By the orifice: the way down opens beside it; in a later game she arrives at the tomb's entrance.)
        if (bot.PresetPosition(ObjectId.HoradricOrifice) is { } orifice && bot.Player().Position.DistanceTo(orifice) > 12)
        {
            bot.WalkTo(bot.GridHere(), orifice, arriveWithin: 6, fight: true);
            bot.FightNearby(20);
        }

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !bot.Reader.ReadObjects().Any(o => o.Class == ObjectId.DurielsLairPortal))
            Clock.Sleep(TimeSpan.FromMilliseconds(500), "SevenTombsQuest.EnterLair");
        if (!bot.UseObject(ObjectId.DurielsLairPortal, until: () => bot.Reader.ReadMainPlayer()?.Area == AreaId.DurielsLair))
            throw new Stuck("Could not go down to Duriel.");
        bot.WaitForArea(AreaId.DurielsLair, seconds: 10);
    }
}

/// <summary>What the Act 2 quests share.</summary>
internal static class Act2
{
    public static bool HasStaff(Bot bot) => bot.HasItem(ItemId.HoradricStaff);

    /// <summary>True once the staff is in the orifice (the Horadric Staff quest is done and the staff is gone).</summary>
    public static bool StaffPlaced(Bot bot) =>
        !bot.HasItem(ItemId.HoradricStaff)
        && (bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act2TheHoradricStaff) is var status)
        // Completed in the log once made; the staff in the orifice shows as the reward granted (RewardGranted,
        // InProgress7, with PrimaryGoalCompleted in that game; RewardGranted and InProgress7 in the next ones).
        && (status.IsCompleted() || (status & (QuestStatus.PrimaryGoalCompleted | QuestStatus.RewardGranted)) != 0);

    /// <summary>The Horadric Staff made or used: its pieces are no longer wanted.</summary>
    public static bool StaffDone(Bot bot) => HasStaff(bot) || StaffPlaced(bot);

    /// <summary>The tomb whose level places the Horadric Orifice.</summary>
    public static AreaId? TrueTomb(Bot bot) =>
        Enumerable.Range((int)AreaId.TalRashasTomb1, 7).Select(i => (AreaId)i)
            .Where(a => bot.Act.Find(a) is { } level
                        && level.Presets.Any(p => p.Kind == PresetKind.Object && p.ClassId == (int)ObjectId.HoradricOrifice))
            .Select(a => (AreaId?)a).FirstOrDefault();

    /// <summary>
    /// To the Canyon of the Magi through the Arcane Sanctuary: the palace cellars, the sanctuary's portal, Horazon's
    /// Journal (the Summoner killed on the way when asked), its red portal.
    /// </summary>
    public static void ToCanyon(Bot bot, bool killSummoner)
    {
        if (bot.Player().Area != AreaId.ArcaneSanctuary)
        {
            bot.TravelTo(AreaId.PalaceCellarLevel3);
            var portal = bot.PresetPosition(ObjectId.ArcaneSanctuaryPortal);
            if (portal is { } spot)
                bot.WalkTo(bot.GridHere(), spot, arriveWithin: 6, fight: true);
            if (!bot.UseObject(ObjectId.ArcaneSanctuaryPortal, until: () => bot.Reader.ReadMainPlayer()?.Area == AreaId.ArcaneSanctuary))
                throw new Stuck("Could not take the portal to the Arcane Sanctuary.");
            bot.WaitForArea(AreaId.ArcaneSanctuary, seconds: 10);
        }

        // Its waypoint stands by the portal's landing: taken (the journey here was by portal, not by travelling, which
        // takes waypoints on the way, so it was never activated).
        bot.ActivateWaypointHere();
        var journal = bot.PresetPosition(ObjectId.YetAnotherTome) ?? throw new Stuck("The Arcane Sanctuary has no journal.");
        Bot.Log($"To Horazon's Journal at {journal}.");
        bot.WalkTo(bot.GridHere(), journal, arriveWithin: 12, fight: true);
        if (killSummoner && bot.Reader.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Summoner && m.IsEnemy) is { } summoner)
        {
            Bot.Log("The Summoner found.");
            bot.Proof("the Summoner found");
            bot.Fight(summoner.Id, seconds: 120);
        }

        bot.FightNearby(20);
        bot.UseObject(ObjectId.YetAnotherTome, until: () => bot.Reader.ReadObjects().Any(o => o.IsRedPortal));
        Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Act2.ToCanyon");
        if (!bot.UseObject(ObjectId.PermanentTownPortal, until: () => bot.Reader.ReadMainPlayer()?.Area == AreaId.CanyonOfTheMagi))
            throw new Stuck("Could not take the journal's portal to the Canyon of the Magi.");
        bot.WaitForArea(AreaId.CanyonOfTheMagi, seconds: 10);
        bot.ActivateWaypointHere();
    }
}
