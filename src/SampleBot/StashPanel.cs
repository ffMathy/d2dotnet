using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// The stash (bankexpansionlayouthd.json, a left panel: the tabs from (82, 146), each 195 by 72, the personal one first;
/// the personal tab's 10 by 10 grid from (89, 219), cells of 98). Unique and set items are never sold or dropped: one
/// that is no use now waits in the personal tab, and each town visit looks there for one that has become of use (she or
/// the mercenary would wear it).
/// </summary>
internal static class StashPanel
{
    private const int GridX = 89, GridY = 219, Cell = 98, Columns = 10, Rows = 10;
    private const int TabX = 82, TabY = 146, TabWidth = 195, TabHeight = 72;
    private static bool _summarized;

    /// <summary>
    /// The stashed unique and set items that are now of use (she or the mercenary would wear them; the best one for
    /// each slot), taken into the inventory for <see cref="TownChores.WearUpgrades"/> and the mercenary's gear.
    /// </summary>
    public static void TakeUpgrades(Bot bot)
    {
        var inventory = bot.Reader.ReadInventory();
        var player = bot.Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = Mercenary(bot);
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var stashed = inventory.Items.Where(i => i.Location == ItemLocation.Stash && ItemRules.IsTreasure(i)).ToList();
        if (!_summarized)
        {
            _summarized = true;
            var all = inventory.Items.Where(i => i.Location == ItemLocation.Stash).ToList();
            Bot.Log($"The stash holds {all.Count} items, {stashed.Count} unique or set"
                    + (stashed.Count > 0 ? $": {string.Join(", ", stashed.Select(i => $"{i.Quality} {i.Class}"))}." : "."));
        }
        var forHer = stashed.Where(i => bot.Items.IsUpgrade(i, player, equipped))
            .GroupBy(i => bot.Items.SlotOf(i)).Select(g => g.MaxBy(i => bot.Items.Score(i, player.Class) ?? 0)!);
        var forMercenary = mercenary is null
            ? []
            : stashed.Where(i => bot.Items.IsMercenaryUpgrade(i, mercenary, mercenaryWears))
                .GroupBy(i => bot.Items.MercenarySlotOf(i, mercenary.Class)).Select(g => g.MaxBy(i => bot.Items.MercenaryScore(i) ?? 0)!);
        var wanted = forHer.Concat(forMercenary).DistinctBy(i => i.Id).ToList();
        Take(bot, wanted, "of use now");
    }

    /// <summary>Takes the stashed items into the inventory (runes for a runeword, gear to wear); true when all came.</summary>
    public static bool Take(Bot bot, IReadOnlyList<Item> wanted, string why)
    {
        if (wanted.Count == 0)
            return true;
        if (!Open(bot))
            return false;
        var all = true;
        foreach (var item in wanted)
        {
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            if (InventoryPanel.FreePlace(bot.Reader.ReadInventory().Items, width, height) is not { } place)
            {
                Bot.Log($"No room to take the {item.Quality} {item.Class} from the stash.");
                all = false;
                continue;
            }

            bot.Ui.ClickLeftPanel(CentreOf(item));
            if (!Wait(() => OnCursor(bot)?.Id == item.Id, 2))
            {
                bot.Failure($"Could not pick up the stashed {item.Quality} {item.Class}.");
                bot.ClearCursor();
                all = false;
                continue;
            }

            bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, width, height));
            if (Wait(() => bot.Reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location == ItemLocation.Inventory), 2))
                Bot.Log($"Took the {item.Quality} {item.Class} from the stash: {why}.");
            else
            {
                bot.Failure($"Could not put the stashed {item.Quality} {item.Class} in the inventory.");
                all = false;
            }
        }

        bot.Proof("taken from the stash");
        bot.ClosePanels();
        bot.ClearCursor();
        return all;
    }

    /// <summary>
    /// The carried unique and set items of no use now (not worn by her or the mercenary, not a charm, which works
    /// carried) put in the stash instead of being sold or dropped.
    /// </summary>
    public static void StoreTreasures(Bot bot)
    {
        var inventory = bot.Reader.ReadInventory();
        var player = bot.Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = Mercenary(bot);
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var idle = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && ItemRules.IsTreasure(i) && i.IsIdentified
                && !i.IsQuestItem && !bot.Items.IsCharm(i) && !bot.Items.IsUpgrade(i, player, equipped)
                && !(mercenary is not null && bot.Items.IsMercenaryUpgrade(i, mercenary, mercenaryWears)))
            .ToList();
        // Runes but one Tir and one Ral (Leaf's): stashed, not carried (eleven runes filled the inventory, and the
        // free block for a big find was made by dropping them).
        var runes = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && ItemRules.IsRune(i)).ToList();
        idle.AddRange(runes.Where(r => r.Class is not (ItemId.TirRune or ItemId.RalRune)));
        idle.AddRange(runes.Where(r => r.Class is ItemId.TirRune or ItemId.RalRune).GroupBy(r => r.Class).SelectMany(g => g.Skip(1)));
        if (idle.Count == 0)
            return;
        if (!Open(bot))
            return;
        foreach (var item in idle)
        {
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            var stashed = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Stash).ToList();
            if (FreePlace(stashed, width, height) is not { } place)
            {
                bot.Failure($"The stash has no room for the {item.Quality} {item.Class}: carried on.");
                continue;
            }

            var now = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item;
            bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(now));
            if (!Wait(() => OnCursor(bot)?.Id == item.Id, 2))
            {
                bot.Failure($"Could not pick up the {item.Quality} {item.Class} to stash it.");
                bot.ClearCursor();
                continue;
            }

            bot.Ui.ClickLeftPanel(CentreOfCells(place, width, height));
            if (Wait(() => bot.Reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location == ItemLocation.Stash), 2))
                Bot.Log($"Stashed the {item.Quality} {item.Class}: of no use now, never sold.");
            else
            {
                bot.Failure($"Could not stash the {item.Quality} {item.Class}; putting it back.");
                bot.ClearCursor();
            }
        }

        bot.Proof("stashed");
        bot.ClosePanels();
        bot.ClearCursor();
    }

    // The stash opened on its personal tab, the inventory beside it.
    private static bool Open(Bot bot)
    {
        bot.ClosePanels();
        if (!bot.UseObject(ObjectId.Bank, until: () => bot.Reader.ReadMenus().Stash))
        {
            bot.Failure("Could not open the stash.");
            return false;
        }

        Thread.Sleep(400);
        bot.Ui.ClickLeftPanel((TabX + TabWidth / 2, TabY + TabHeight / 2));
        Thread.Sleep(300);
        InventoryPanel.Open(bot);
        return true;
    }

    private static Monster? Mercenary(Bot bot) =>
        bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);

    private static Item? OnCursor(Bot bot) => bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private static (int X, int Y) CentreOf(Item item) =>
        CentreOfCells((item.Position.X, item.Position.Y), item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1);

    private static (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        (GridX + Cell * cell.X + Cell * width / 2, GridY + Cell * cell.Y + Cell * height / 2);

    /// <summary>The top-left cell of the first free place in the personal tab for an item of the size, or null.</summary>
    public static (int X, int Y)? FreePlace(IReadOnlyList<Item> stashed, int width, int height)
    {
        var used = new bool[Columns, Rows];
        foreach (var item in stashed)
        {
            for (var dx = 0; dx < (item.Info?.InventoryWidth ?? 1); dx++)
            {
                for (var dy = 0; dy < (item.Info?.InventoryHeight ?? 1); dy++)
                {
                    int x = item.Position.X + dx, y = item.Position.Y + dy;
                    if (x is >= 0 and < Columns && y is >= 0 and < Rows)
                        used[x, y] = true;
                }
            }
        }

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

                if (free)
                    return (x, y);
            }
        }

        return null;
    }

    private static bool Wait(Func<bool> condition, double seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(100);
        }

        return condition();
    }
}
