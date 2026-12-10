using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Every reward of the act collected before going on (the quest log says <see cref="QuestStatus.RewardPending"/>):
/// the giver talked to in the act's town (Kashya, Atma, ...), and Charsi's imbue (Tools of the Trade) given to a normal
/// item she wears, which comes back rare. From a later act, the towns' waypoints lead back.
/// </summary>
internal sealed class RewardsQuest(ActId act) : IQuest
{
    public string Title => $"{act}: every reward";

    // Who gives each quest's reward.
    private static readonly Dictionary<QuestId, MonsterId> Givers = new()
    {
        [QuestId.Act1DenOfEvil] = MonsterId.Akara, [QuestId.Act1SistersBurialGrounds] = MonsterId.Kashya,
        [QuestId.Act1ToolsOfTheTrade] = MonsterId.Charsi, [QuestId.Act1TheSearchForCain] = MonsterId.Akara,
        [QuestId.Act1TheForgottenTower] = MonsterId.Akara, [QuestId.Act1SistersToTheSlaughter] = MonsterId.Warriv,
        [QuestId.Act2RadamentsLair] = MonsterId.Atma, [QuestId.Act2TheHoradricStaff] = MonsterId.DeckardCain2,
        [QuestId.Act2TaintedSun] = MonsterId.Drognan, [QuestId.Act2ArcaneSanctuary] = MonsterId.Drognan,
        [QuestId.Act2TheSummoner] = MonsterId.Drognan, [QuestId.Act2TheSevenTombs] = MonsterId.Jerhyn,
        [QuestId.Act3LamEsensTome] = MonsterId.Alkor, [QuestId.Act3KhalimsWill] = MonsterId.DeckardCain3,
        [QuestId.Act3BladeOfTheOldReligion] = MonsterId.Ormus, [QuestId.Act3TheGoldenBird] = MonsterId.Alkor,
        [QuestId.Act3TheBlackenedTemple] = MonsterId.DeckardCain3, [QuestId.Act3TheGuardian] = MonsterId.DeckardCain3,
        [QuestId.Act4TheFallenAngel] = MonsterId.Tyrael2, [QuestId.Act4HellForge] = MonsterId.DeckardCain4,
        [QuestId.Act5SiegeOnHarrogath] = MonsterId.Larzuk, [QuestId.Act5RescueOnMountArreat] = MonsterId.QualKehk,
        [QuestId.Act5PrisonOfIce] = MonsterId.Malah, [QuestId.Act5BetrayalOfHarrogath] = MonsterId.Drehya,
    };

    // The imbue panel (imbueitemspanelhd.json, a left panel): the item dropped at the middle of its region from
    // (411, 570), 335 by 444; the accept button (the cube's Transmute image) at (520, 1084).
    private static readonly (int X, int Y) DropRegion = (411 + 335 / 2, 570 + 444 / 2), AcceptButton = (520 + 60, 1084 + 40);

    // Rewards that could not be collected in this run: not tried again (the quest would never end).
    private readonly HashSet<QuestId> _failed = [];

    public QuestId Id => Enum.GetValues<QuestId>().Last(q => q.Act() == act);

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Pending(bot).Count == 0;

    private List<QuestId> Pending(Bot bot)
    {
        var states = bot.Reader.ReadQuests();
        return Givers.Keys.Where(q => q.Act() == act && !_failed.Contains(q) && !(q == QuestId.Act1ToolsOfTheTrade && NothingToImbue(bot))
                                      && (states.GetValueOrDefault(q) & QuestStatus.RewardPending) != 0).ToList();
    }

    public void Run(Bot bot)
    {
        var pending = Pending(bot);
        Bot.Log($"{act}'s rewards waiting: {string.Join(", ", pending)}.");
        var town = bot.Data.Levels.Where(l => l.Act == act).Select(l => l.Id).First(a => a is AreaId.RogueEncampment or AreaId.LutGholein
            or AreaId.KurastDocks or AreaId.PandemoniumFortress or AreaId.Harrogath);
        bot.TravelTo(town);
        foreach (var quest in pending)
        {
            // The rewards given on the anvil (an item handed over): Charsi's imbue, Larzuk's sockets, Anya's name on an
            // item; talking to Larzuk and Anya left them waiting.
            var collected = quest switch
            {
                // (Not a socketed one: the anvil refuses it. Her worn Hard Leather Armor was taken off, put on the anvil, and
                // came back as it was, the reward still waiting, at every restart.)
                QuestId.Act1ToolsOfTheTrade => Anvil(bot, quest, "Charsi's imbue", Imbuable),
                // (Any item without sockets: she carried no normal one, and wore none; a magic, rare, set or unique one
                // gets one or two.)
                // (Weapons and armour only: an amulet was handed over, and refused.)
                QuestId.Act5SiegeOnHarrogath => Anvil(bot, quest, "Larzuk's sockets",
                    i => !i.IsSocketed && bot.Items.SlotOf(i) is Slot.Head or Slot.Torso or Slot.Weapon or Slot.Shield),
                QuestId.Act5BetrayalOfHarrogath => Anvil(bot, quest, "Anya's personalizing",
                    i => i.Quality is ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique),
                _ => Talk(bot, quest),
            };
            if (!collected)
            {
                _failed.Add(quest);
                bot.Failure($"The {quest} reward could not be collected ({bot.Reader.ReadQuests().GetValueOrDefault(quest)}).");
                continue;
            }

            Bot.Log($"The {quest} reward is collected.");
            bot.ProofQuestLog($"{quest} reward");
        }
    }

    private static bool Imbuable(Item i) =>
        i.Quality is ItemQuality.Normal or ItemQuality.Superior && !i.IsSocketed && i.GetStat(StatId.NumSockets) is null or 0;

    // Charsi's imbue with no item for it (none carried or worn that she can wear): not travelled to Act 1 for (two
    // minutes at every restart, the reward given up there each time).
    private static bool NothingToImbue(Bot bot)
    {
        var player = bot.Player();
        return !bot.Reader.ReadInventory().Items.Any(i => i.Location is ItemLocation.Inventory or ItemLocation.Equipped && Imbuable(i)
                                                          && bot.Items.SlotOf(i) != Slot.None && bot.Items.CanWear(player, i) && !i.IsQuestItem);
    }

    private static bool Waiting(Bot bot, QuestId quest) => (bot.Reader.ReadQuests().GetValueOrDefault(quest) & QuestStatus.RewardPending) != 0;

    private static bool Talk(Bot bot, QuestId quest)
    {
        bot.TalkTo(Givers[quest], speech: 5);
        Thread.Sleep(1000);
        return !Waiting(bot, quest);
    }

    // An item she can wear that the giver takes onto the anvil, accepted: Charsi's imbue (a normal or superior one comes
    // back rare), Larzuk's sockets (one without sockets gets them), Anya's personalizing (a rare, set or unique one gets
    // her name). Her worn armour or weapon of the kind is taken off for it when she carries none.
    private static bool Anvil(Bot bot, QuestId quest, string what, Func<Item, bool> fits)
    {
        var player = bot.Player();
        var giver = Givers[quest];
        bool Imbuable(Item i) => fits(i) && bot.Items.SlotOf(i) != Slot.None && bot.Items.CanWear(player, i) && !i.IsQuestItem;
        var inventory = bot.Reader.ReadInventory();
        var item = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && Imbuable(i)).MaxBy(i => bot.Items.Score(i, player.Class) ?? 0);
        if (item is null && inventory.Items.Where(i => i.Location == ItemLocation.Equipped && Imbuable(i))
                .OrderBy(i => bot.Items.SlotOf(i) == Slot.Torso ? 0 : bot.Items.SlotOf(i) == Slot.Weapon ? 1 : 2).FirstOrDefault() is { } worn)
        {
            // Off into the inventory, to be imbued and worn again.
            var slot = bot.Items.SlotOf(worn);
            int width = worn.Info?.InventoryWidth ?? 2, height = worn.Info?.InventoryHeight ?? 3;
            // (Room made first, spare potions dropped if need be: the potions bought filled the space, and the imbue was
            // given up at every restart for an hour.)
            if (InventoryPanel.FreePlace(inventory.Items, width, height) is null)
            {
                bot.MakeRoomFor(width, height);
                inventory = bot.Reader.ReadInventory();
            }

            if (InventoryPanel.FreePlace(inventory.Items, width, height) is not { } place)
            {
                Bot.Log($"No room to take off the {worn.Class} for {what}.");
                return false;
            }

            bot.ClosePanels();
            InventoryPanel.Open(bot);
            var rect = TownChores.SlotRects[slot];
            bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            Thread.Sleep(500);
            bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, width, height));
            Thread.Sleep(500);
            bot.ClosePanels();
            item = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Id == worn.Id && i.Location == ItemLocation.Inventory);
            Bot.Log(item is null ? $"Could not take off the {worn.Class} for {what}." : $"Took off the {worn.Quality} {worn.Class} for {what}.");
        }

        if (item is null)
        {
            Bot.Log($"No item she can wear for {what}.");
            return false;
        }

        // (Each giver's third row: Charsi's Imbue, Larzuk's Sockets, Anya's Personalize.)
        if (!Shop.ChooseOption(bot, giver, () => bot.Reader.ReadMenus().Anvil, settle: 2, option: 2))
        {
            bot.Proof($"no anvil for {what}");
            Bot.Log($"Could not open {what}.");
            return false;
        }

        Thread.Sleep(400);
        var now = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item;
        bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(now));
        Thread.Sleep(400);
        bot.Ui.ClickLeftPanel(DropRegion);
        Thread.Sleep(400);
        bot.Proof($"{what}: the {item.Class}");
        // The button: Charsi's at the panel's foot; Anya's Personalize sits higher (her panel is shorter: the click at
        // Charsi's fell below it, the boots stayed on the anvil). Charsi's first (on Anya's panel it is empty ground),
        // then the higher one while the reward still waits.
        foreach (var button in new[] { AcceptButton, (AcceptButton.X, 1073) })
        {
            bot.Ui.ClickLeftPanel(button);
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline && Waiting(bot, quest))
                Thread.Sleep(200);
            if (!Waiting(bot, quest) || quest == QuestId.Act1ToolsOfTheTrade)
                break;
        }
        Thread.Sleep(500);
        bot.ClosePanels();
        bot.ClearCursor();
        if (quest != QuestId.Act1ToolsOfTheTrade)
        {
            Bot.Log(Waiting(bot, quest) ? $"{what}: the {item.Class} handed over, the reward still waiting." : $"{what}: the {item.Class} is done.");
            return !Waiting(bot, quest);
        }

        // The imbued item comes back as a new unit (a new id), rare; the quest log may still say the reward waits a while.
        var rare = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Class == item.Class && i.Quality == ItemQuality.Rare
            && i.Location is ItemLocation.Inventory or ItemLocation.Equipped or ItemLocation.Cursor);
        Bot.Log(rare is not null ? $"Imbued: the {item.Class} came back rare." : $"Imbued: no rare {item.Class} came back.");
        return rare is not null || !Waiting(bot, quest);
    }
}
