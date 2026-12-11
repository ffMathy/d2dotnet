using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>
/// Every reward of the act collected before going on (see the library's
/// <see cref="D2Dotnet.Automation.Activities.RewardsActivity"/>).
/// </summary>
// Stage 54 of docs/architecture.md: moved verbatim to the library's Activities.RewardsActivity; the rewards that could not
// be collected in the run stay here (the quest's field was), and the anvil's clicks (Anvil, below, unchanged) stay the
// SampleBot's behind the ILegacyActQuests seam until the equipment's clicks move. A forwarder until stage 69 (its place,
// its id and its title are the list's).
internal sealed class RewardsQuest(ActId act) : IQuest
{
    // Who gives each quest's reward (in quest order: the order the rewards are collected in). A forwarder to TownNpcs.
    private static readonly Dictionary<QuestId, MonsterId> Givers = new(TownNpcs.RewardGivers);

    // The imbue panel (imbueitemspanelhd.json, a left panel): the item dropped at the middle of its region from
    // (411, 570), 335 by 444; the accept button (the cube's Transmute image) at (520, 1084).
    private static readonly (int X, int Y) DropRegion = (411 + 335 / 2, 570 + 444 / 2), AcceptButton = (520 + 60, 1084 + 40);

    // Rewards that could not be collected in this run: not tried again (the quest would never end).
    private readonly HashSet<QuestId> _failed = [];

    public string Title => $"{act}: every reward";

    public QuestId Id => Enum.GetValues<QuestId>().Last(q => q.Act() == act);

    public int MinimumLevel => 1;

    private D2Dotnet.Automation.Activities.RewardsActivity RunOf(Bot bot) => new(bot.QuestServices, bot, bot.Items, act, _failed);

    private static D2Dotnet.Automation.Activities.ActivityContext Context => new(BotDiagnostics.Reporter);

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(Context, cancellationToken);

    private static bool Waiting(Bot bot, QuestId quest) => (bot.Reader.ReadQuests().GetValueOrDefault(quest) & QuestStatus.RewardPending) != 0;

    // An item she can wear that the giver takes onto the anvil, accepted: Charsi's imbue (a normal or superior one comes
    // back rare), Larzuk's sockets (one without sockets gets them), Anya's personalizing (a rare, set or unique one gets
    // her name). Her worn armour or weapon of the kind is taken off for it when she carries none.
    // (Stage 54: the library's RewardsActivity asks it through the ILegacyActQuests seam, with the giver it read from the
    // same TownNpcs.RewardGivers.)
    internal static async Task<bool> AnvilAsync(Bot bot, QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default)
    {
        var player = bot.Player();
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
                await bot.MakeRoomForAsync(width, height, cancellationToken: cancellationToken);
                inventory = bot.Reader.ReadInventory();
            }

            if (InventoryPanel.FreePlace(inventory.Items, width, height) is not { } place)
            {
                Bot.Log($"No room to take off the {worn.Class} for {what}.");
                return false;
            }

            bot.ClosePanels();
            await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
            var rect = TownChores.SlotRects[slot];
            bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RewardsQuest.Anvil", cancellationToken);
            bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, width, height));
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RewardsQuest.Anvil", cancellationToken);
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
        if (!await Shop.ChooseOptionAsync(bot, giver, () => bot.Reader.ReadMenus().Anvil, settle: 2, option: 2, cancellationToken: cancellationToken))
        {
            bot.Proof($"no anvil for {what}");
            Bot.Log($"Could not open {what}.");
            return false;
        }

        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "RewardsQuest.Anvil", cancellationToken);
        var now = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item;
        bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(now));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "RewardsQuest.Anvil", cancellationToken);
        bot.Ui.ClickLeftPanel(DropRegion);
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "RewardsQuest.Anvil", cancellationToken);
        bot.Proof($"{what}: the {item.Class}");
        // The button: Charsi's at the panel's foot; Anya's Personalize sits higher (her panel is shorter: the click at
        // Charsi's fell below it, the boots stayed on the anvil). Charsi's first (on Anya's panel it is empty ground),
        // then the higher one while the reward still waits.
        foreach (var button in new[] { AcceptButton, (AcceptButton.X, 1073) })
        {
            bot.Ui.ClickLeftPanel(button);
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline && Waiting(bot, quest))
                await Clock.DelayAsync(TimeSpan.FromMilliseconds(200), "RewardsQuest.Anvil", cancellationToken);
            if (!Waiting(bot, quest) || quest == QuestId.Act1ToolsOfTheTrade)
                break;
        }
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RewardsQuest.Anvil", cancellationToken);
        bot.ClosePanels();
        await bot.ClearCursorAsync(cancellationToken: cancellationToken);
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
