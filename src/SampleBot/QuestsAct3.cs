using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// A part of Khalim's Will from the chest that holds it (Khalim's Eye in the Spider Cavern, his Brain in the Flayer
/// Dungeon's third level, his Heart in the Kurast Sewers' second level): whichever of the three Khalim chests the level
/// places, walked to, fought round, opened, and what it drops picked up.
/// </summary>
internal sealed class KhalimPartQuest(AreaId area, ItemId part) : IQuest
{
    private static readonly ObjectId[] Chests = [ObjectId.KhalimChest1, ObjectId.KhalimChest2, ObjectId.KhalimChest3];

    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => bot.HasItem(part) || Act3.WillMade(bot);

    public void Run(Bot bot)
    {
        bot.QuestItems.Add(part);
        Bot.Log($"Khalim's Will: {part} in {area}.");
        bot.TravelTo(area);
        var (chest, spot) = Chests.Select(c => (Chest: c, Spot: bot.PresetPosition(c))).FirstOrDefault(c => c.Spot is not null);
        if (spot is not { } at)
            throw new Stuck($"{area} has no Khalim chest.");
        bot.WalkTo(bot.GridHere(), at, arriveWithin: 8, fight: true);
        bot.FightNearby(25);
        bot.Proof($"at the {chest}");
        bool Dropped() => bot.Reader.ReadInventory().Items.Any(i => i.Class == part);
        if (!Dropped())
            bot.UseObject(chest, until: Dropped);
        Thread.Sleep(500);
        bot.FightNearby(15);
        bot.PickUpNearby();
        if (!bot.HasItem(part))
            throw new Stuck($"{part} is not in the inventory.");
        Bot.Log($"Khalim's Will: got {part}.");
        bot.Proof($"got {part}");
    }
}

/// <summary>
/// Khalim's Flail: the High Council at Travincal (three super uniques with their council members, round the temple
/// where the Compelling Orb stands) fought until one drops the flail, which is picked up.
/// </summary>
internal sealed class KhalimsFlailQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => bot.HasItem(ItemId.KhalimsFlail) || Act3.WillMade(bot);

    public void Run(Bot bot)
    {
        bot.QuestItems.Add(ItemId.KhalimsFlail);
        Bot.Log("Khalim's Will: the flail from the High Council at Travincal.");
        bot.TravelTo(AreaId.Travincal);
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new Stuck("Travincal has no Compelling Orb.");
        bot.WalkTo(bot.GridHere(), orb, arriveWithin: 10, fight: true);
        for (var round = 0; round < 6 && !bot.HasItem(ItemId.KhalimsFlail); round++)
        {
            bot.FightNearby(40);
            bot.PickUpNearby(30);
            // The council members wander off the temple: the nearest one still standing next.
            if (bot.Reader.ReadMonsters().Where(m => m.IsEnemy && m.Type is MonsterType.SuperUnique or MonsterType.Unique)
                    .MinBy(m => Bot.Distance(bot.Player().Position, m.Position)) is { } member)
                bot.WalkTo(bot.GridHere(), member.Position, arriveWithin: 10, fight: true);
        }

        bot.PickUpNearby(40);
        if (!bot.HasItem(ItemId.KhalimsFlail))
            throw new Stuck("No Khalim's Flail after the council.");
        Bot.Log("Khalim's Will: got Khalim's Flail.");
        bot.Proof("got Khalim's Flail");
    }
}

/// <summary>Khalim's Will: the eye, brain, heart and flail transmuted in the Horadric Cube.</summary>
internal sealed class TransmuteWillQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.WillMade(bot);

    public void Run(Bot bot)
    {
        Bot.Log("Khalim's Will: the four parts into the cube.");
        bot.TravelTo(bot.Town);
        HoradricCube.Transmute(bot, [ItemId.KhalimsFlail, ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart], ItemId.KhalimsWill);
        Bot.Log("Khalim's Will is made.");
        bot.Proof("Khalim's Will");
    }
}

/// <summary>
/// The Compelling Orb at Travincal smashed with Khalim's Will in hand: the will worn in the weapon slot (what was there
/// goes to the inventory), the orb clicked; the stairs down to the Durance of Hate open.
/// </summary>
internal sealed class CompellingOrbQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.OrbSmashed(bot);

    public void Run(Bot bot)
    {
        Bot.Log("Khalim's Will: to the Compelling Orb.");
        bot.TravelTo(AreaId.Travincal);
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new Stuck("Travincal has no Compelling Orb.");
        bot.WalkTo(bot.GridHere(), orb, arriveWithin: 6, fight: true);
        bot.FightNearby(25);
        Act3.WearWill(bot);
        bot.UseObject(ObjectId.CompellingOrb, until: () => Act3.OrbSmashed(bot));
        Thread.Sleep(1500);
        bot.ProofQuestLog($"after the orb ({bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act3KhalimsWill)})");
        if (!Act3.OrbSmashed(bot))
            throw new Stuck("The Compelling Orb is not smashed.");
        Bot.Log("The Compelling Orb is smashed.");
    }
}

/// <summary>To Act 4 through the Hell Gate that opens by Mephisto's bridge once he is dead.</summary>
internal sealed class HellGateQuest : IQuest
{
    public QuestId Id => QuestId.Act3TheGuardian;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => bot.Reader.ReadMainPlayer() is { } player && (int)player.Area >= (int)AreaId.PandemoniumFortress;

    public void Run(Bot bot)
    {
        Bot.Log("To the Pandemonium Fortress through the Hell Gate.");
        bot.TravelTo(AreaId.DuranceOfHateLevel3);
        if (bot.PresetPosition(ObjectId.HellGate) is { } gate)
            bot.WalkTo(bot.GridHere(), gate, arriveWithin: 6, fight: true);
        if (!bot.UseObject(ObjectId.HellGate, until: () => bot.Reader.ReadMainPlayer()?.Area == AreaId.PandemoniumFortress))
            throw new Stuck("Could not take the Hell Gate.");
        bot.WaitForArea(AreaId.PandemoniumFortress, seconds: 20);
        bot.Proof("in the Pandemonium Fortress");
    }
}

/// <summary>What the Act 3 quests share.</summary>
internal static class Act3
{
    /// <summary>True once Khalim's Will is carried or worn, or the orb is smashed with it.</summary>
    public static bool WillMade(Bot bot) => bot.HasItem(ItemId.KhalimsWill) || OrbSmashed(bot);

    /// <summary>
    /// True once the Compelling Orb is smashed: the Khalim's Will quest done (its reward granted, or the goal met in the
    /// game it was done in).
    /// </summary>
    public static bool OrbSmashed(Bot bot) =>
        bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act3KhalimsWill) is var status
        && (status & (QuestStatus.RewardGranted | QuestStatus.PrimaryGoalCompleted)) != 0;

    /// <summary>Khalim's Will into the weapon slot (from the inventory); what was there goes where the will was.</summary>
    public static void WearWill(Bot bot)
    {
        var inventory = bot.Reader.ReadInventory();
        if (inventory.Items.Any(i => i.Class == ItemId.KhalimsWill && i.Location == ItemLocation.Equipped))
            return;
        var will = inventory.Items.FirstOrDefault(i => i.Class == ItemId.KhalimsWill && i.Location == ItemLocation.Inventory)
            ?? throw new Stuck("Khalim's Will is not in the inventory.");
        bot.ClosePanels();
        InventoryPanel.Open(bot);
        bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(will));
        Thread.Sleep(400);
        var rect = TownChores.SlotRects[Slot.Weapon];
        bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        Thread.Sleep(500);
        // What came off (the old weapon) back where the will was.
        if (bot.Reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor))
        {
            bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(will));
            Thread.Sleep(400);
        }

        bot.ClosePanels();
        bot.ClearCursor();
        if (!bot.Reader.ReadInventory().Items.Any(i => i.Class == ItemId.KhalimsWill && i.Location == ItemLocation.Equipped))
            throw new Stuck("Could not wear Khalim's Will.");
        Bot.Log("Wearing Khalim's Will.");
    }
}

/// <summary>
/// The Horadric Cube (horadriccubelayouthd.json, a left panel: the 3 by 4 grid from (431, 534), cells of 98; the
/// Transmute button at (520, 969)): items from the inventory put into it, transmuted, and what comes out taken back
/// into the inventory.
/// </summary>
internal static class HoradricCube
{
    private const int GridX = 431, GridY = 534, Cell = 98, ButtonX = 520, ButtonY = 969, Columns = 3, Rows = 4;

    /// <summary>Transmutes the items (taken from the inventory) into <paramref name="output"/>, which ends in the inventory.</summary>
    public static void Transmute(Bot bot, IReadOnlyList<ItemId> inputs, ItemId output)
    {
        var ui = bot.Ui;
        bot.ClosePanels();
        var outputInfo = bot.Data.Items.Find(output);
        int outWidth = outputInfo?.InventoryWidth ?? 2, outHeight = outputInfo?.InventoryHeight ?? 3;
        bot.MakeRoomFor(outWidth, outHeight);
        InventoryPanel.Open(bot);
        var cube = Carried(bot).FirstOrDefault(i => i.Class == ItemId.HoradricCube) ?? throw new Stuck("No Horadric Cube in the inventory.");
        ui.ClickRightPanel(InventoryPanel.CentreOf(cube), right: true);
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && !bot.Reader.ReadMenus().Cube)
            Thread.Sleep(100);
        if (!bot.Reader.ReadMenus().Cube)
            throw new Stuck("The Horadric Cube did not open.");

        // Packed column by column, the biggest first.
        var used = new bool[Columns, Rows];
        foreach (var input in inputs.OrderByDescending(i => Size(bot, i)))
        {
            var item = Carried(bot).FirstOrDefault(i => i.Class == input) ?? throw new Stuck($"No {input} in the inventory.");
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            var cell = FreeCell(used, width, height) ?? throw new Stuck($"No room in the cube for {input}.");
            ui.ClickRightPanel(InventoryPanel.CentreOf(item));
            Thread.Sleep(400);
            ui.ClickLeftPanel((GridX + Cell * cell.X + Cell * width / 2, GridY + Cell * cell.Y + Cell * height / 2));
            Thread.Sleep(400);
        }

        ui.ClickLeftPanel((ButtonX + 60, ButtonY + 40));
        Thread.Sleep(1200);

        // What came out (at the top left), into the first free place of the inventory.
        ui.ClickLeftPanel((GridX + Cell * outWidth / 2, GridY + Cell * outHeight / 2));
        Thread.Sleep(400);
        if (InventoryPanel.FreePlace(Carried(bot), outWidth, outHeight) is { } place)
        {
            ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, outWidth, outHeight));
            Thread.Sleep(400);
        }

        bot.ClosePanels();
        bot.ClearCursor();
        bot.PickUpNearby(10);
        if (!bot.HasItem(output))
            throw new Stuck($"No {output} after the transmute.");
    }

    private static int Size(Bot bot, ItemId item) => bot.Data.Items.Find(item) is { } info ? info.InventoryWidth * info.InventoryHeight : 1;

    private static (int X, int Y)? FreeCell(bool[,] used, int width, int height)
    {
        for (var x = 0; x + width <= Columns; x++)
        {
            for (var y = 0; y + height <= Rows; y++)
            {
                var free = true;
                for (var dx = 0; dx < width && free; dx++)
                {
                    for (var dy = 0; dy < height && free; dy++)
                        free = !used[x + dx, y + dy];
                }

                if (!free)
                    continue;
                for (var dx = 0; dx < width; dx++)
                {
                    for (var dy = 0; dy < height; dy++)
                        used[x + dx, y + dy] = true;
                }

                return (x, y);
            }
        }

        return null;
    }

    private static List<Item> Carried(Bot bot) =>
        bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
}
