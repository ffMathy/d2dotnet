using D2Dotnet;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>
/// The clicks of the quests' equipment that stay the SampleBot's: an item onto a reward giver's anvil (Charsi's imbue,
/// Larzuk's sockets, Anya's personalizing) and a quest weapon worn for a moment (Khalim's Will, the Hellforge Hammer).
/// </summary>
// Stage 69 of docs/architecture.md: what was left of the quest forwarders when they went (RewardsQuest.Anvil, Act3's
// WearInHand and WearOldWeapon), moved verbatim, their wait names with them; the library's RewardsActivity and
// EquipmentService ask them through the ILegacyActQuests and ILegacyEquipment seams. The weapon Khalim's Will replaced is
// the bot's (Bot.OldWeapon), no longer a static.
internal static class QuestEquipment
{
    // The imbue panel (imbueitemspanelhd.json, a left panel): the item dropped at the middle of its region from
    // (411, 570), 335 by 444; the accept button (the cube's Transmute image) at (520, 1084).
    private static readonly (int X, int Y) DropRegion = (411 + 335 / 2, 570 + 444 / 2), AcceptButton = (520 + 60, 1084 + 40);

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
            if (D2Dotnet.Automation.Steps.Panels.InventoryPanel.FreePlace(inventory.Items, width, height) is null)
            {
                await bot.MakeRoomForAsync(width, height, cancellationToken: cancellationToken);
                inventory = bot.Reader.ReadInventory();
            }

            if (D2Dotnet.Automation.Steps.Panels.InventoryPanel.FreePlace(inventory.Items, width, height) is not { } place)
            {
                Bot.Log($"No room to take off the {worn.Class} for {what}.");
                return false;
            }

            bot.ClosePanels();
            await bot.InventoryUi.OpenAsync(cancellationToken: cancellationToken);
            var rect = TownChores.SlotRects[slot];
            bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RewardsQuest.Anvil", cancellationToken);
            bot.Ui.ClickRightPanel(bot.InventoryUi.CentreOfCells(place, width, height));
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
        bot.Ui.ClickRightPanel(bot.InventoryUi.CentreOf(now));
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

    /// <summary>
    /// The weapon worn before Khalim's Will back in its slot (the will is no use once the orb is smashed: she went to
    /// Mephisto with it in hand); the will into the inventory, or dropped and left when it has no room.
    /// </summary>
    // (Stage 53 of docs/architecture.md: the library's EquipmentService passes the weapon it kept on disk as old; the
    // one remembered otherwise is the bot's (stage 69: was the static Act3.OldWeapon), as before.)
    public static async Task WearOldWeaponAsync(Bot bot, ItemId instead = ItemId.KhalimsWill, UnitId? old = null, CancellationToken cancellationToken = default)
    {
        var inventory = bot.Reader.ReadInventory();
        if (!inventory.Items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped))
            return;
        // (Not remembered after a restart: the best weapon she carries.)
        var player = bot.Player();
        var weapon = inventory.Items.FirstOrDefault(i => i.Id == (old ?? bot.OldWeapon) && i.Location == ItemLocation.Inventory)
            ?? inventory.Items.Where(i => i.Location == ItemLocation.Inventory && !i.IsQuestItem && bot.Items.SlotOf(i) == Slot.Weapon
                                          && bot.Items.CanWear(player, i))
                .MaxBy(i => bot.Items.Score(i, player.Class) ?? 0);
        if (weapon is null)
        {
            Bot.Log($"No weapon of hers to wear again instead of {instead}.");
            return;
        }

        bot.ClosePanels();
        await bot.InventoryUi.OpenAsync(cancellationToken: cancellationToken);
        bot.Ui.ClickRightPanel(bot.InventoryUi.CentreOf(weapon));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon", cancellationToken);
        var rect = TownChores.SlotRects[Slot.Weapon];
        bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "Act3.WearOldWeapon", cancellationToken);
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } will)
        {
            int width = will.Info?.InventoryWidth ?? 2, height = will.Info?.InventoryHeight ?? 3;
            var carried = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            if (D2Dotnet.Automation.Steps.Panels.InventoryPanel.FreePlace(carried, width, height) is { } place)
            {
                bot.Ui.ClickRightPanel(bot.InventoryUi.CentreOfCells(place, width, height));
                await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon", cancellationToken);
            }
        }

        bot.ClosePanels();
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor && i.Class == instead) is { } held)
        {
            bot.QuestItems.Remove(instead);
            await bot.ClearCursorAsync(cancellationToken: cancellationToken);
            bot.Loot.Ignore(held.Id);
        }

        var worn = bot.Reader.ReadInventory().Items.Any(i => i.Id == weapon.Id && i.Location == ItemLocation.Equipped);
        Bot.Log(worn ? $"Wearing her {weapon.Class} again instead of {instead}." : $"Could not wear her {weapon.Class} again.");
    }

    /// <summary>A quest weapon (Khalim's Will, the Hellforge Hammer) from the inventory into the weapon slot; what was there goes where it was, remembered.</summary>
    // (Stage 53: returns the weapon taken off, null when none was, for the library's EquipmentService.)
    public static async Task<UnitId?> WearInHandAsync(Bot bot, ItemId item, CancellationToken cancellationToken = default)
    {
        var inventory = bot.Reader.ReadInventory();
        if (inventory.Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            return null;
        var will = inventory.Items.FirstOrDefault(i => i.Class == item && i.Location == ItemLocation.Inventory)
            ?? throw new Stuck($"{item} is not in the inventory.");
        bot.ClosePanels();
        await bot.InventoryUi.OpenAsync(cancellationToken: cancellationToken);
        bot.Ui.ClickRightPanel(bot.InventoryUi.CentreOf(will));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearInHand", cancellationToken);
        var rect = TownChores.SlotRects[Slot.Weapon];
        bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "Act3.WearInHand", cancellationToken);
        // What came off (the old weapon) back where the will was; remembered, to be worn again after the orb.
        UnitId? tookOff = null;
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } old)
        {
            bot.OldWeapon = tookOff = old.Id;
            bot.Ui.ClickRightPanel(bot.InventoryUi.CentreOf(will));
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearInHand", cancellationToken);
        }

        bot.ClosePanels();
        await bot.ClearCursorAsync(cancellationToken: cancellationToken);
        if (!bot.Reader.ReadInventory().Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            throw new Stuck($"Could not wear {item}.");
        Bot.Log($"Wearing {item}.");
        return tookOff;
    }
}
