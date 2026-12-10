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
    internal const int TabX = 82, TabY = 146, TabWidth = 195, TabHeight = 72;
    private static bool _summarized;

    /// <summary>The stash's tabs, left to right (bankexpansionlayouthd.json's BankTabs).</summary>
    public const int PersonalTab = 0, SharedTab = 1, GemsTab = 2, MaterialsTab = 3, RunesTab = 4;

    /// <summary>
    /// The slots of the gems, materials and runes tabs (Reign of the Warlock): each item code's slot, a rectangle in
    /// the left panel's reference pixels (bankexpansionlayouthd.json's AdvancedStashSlotWidget). A gem or rune put
    /// anywhere on its tab goes to its slot, where the kind stacks; one is taken back by a click on the slot.
    /// </summary>
    public static IReadOnlyDictionary<string, (int X, int Y, int Width, int Height)> Slots { get; private set; } =
        new Dictionary<string, (int, int, int, int)>();

    /// <summary>Reads the slots from the stash's layout file (the HD one, not the controller one).</summary>
    public static void LoadSlots(byte[]? layout)
    {
        if (layout is null)
            return;
        var slots = new Dictionary<string, (int, int, int, int)>();
        using var document = System.Text.Json.JsonDocument.Parse(layout, new System.Text.Json.JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        });
        void Walk(System.Text.Json.JsonElement element)
        {
            if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (element.TryGetProperty("type", out var type) && type.GetString() == "AdvancedStashSlotWidget"
                    && element.TryGetProperty("fields", out var fields) && fields.TryGetProperty("itemCode", out var code)
                    && fields.TryGetProperty("rect", out var rect))
                    slots.TryAdd(code.GetString()!, (rect.GetProperty("x").GetInt32(), rect.GetProperty("y").GetInt32(),
                        rect.GetProperty("width").GetInt32(), rect.GetProperty("height").GetInt32()));
                foreach (var property in element.EnumerateObject())
                    Walk(property.Value);
            }
            else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var child in element.EnumerateArray())
                    Walk(child);
            }
        }

        Walk(document.RootElement);
        Slots = slots;
    }

    /// <summary>The centre of the item's slot in the gems, materials or runes tab, if it has one.</summary>
    public static (int X, int Y)? SlotCentre(Item item) =>
        item.Info?.Code is { } code && Slots.TryGetValue(code.Trim(), out var r) ? (r.X + r.Width / 2, r.Y + r.Height / 2) : null;

    /// <summary>The tab the item stacks in (gems and runes), if any.</summary>
    public static int? StackTab(Item item) => ItemRules.IsRune(item) ? RunesTab : RuneUpgrades.IsGem(item.Class) ? GemsTab : null;

    /// <summary>Clicks a stash tab (the stash open).</summary>
    public static void ShowTab(Bot bot, int tab)
    {
        bot.Ui.ClickLeftPanel((TabX + TabWidth / 2 + tab * TabWidth, TabY + TabHeight / 2));
        Thread.Sleep(400);
    }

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
        int? shown = PersonalTab;
        foreach (var item in wanted)
        {
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            if (InventoryPanel.FreePlace(bot.Reader.ReadInventory().Items, width, height) is not { } place)
            {
                Bot.Log($"No room to take the {item.Quality} {item.Class} from the stash.");
                all = false;
                continue;
            }

            // A gem or rune of a stack: its tab shown, a click on its slot gives one (a new unit) onto the cursor.
            var stacked = item.Location == ItemLocation.StackedStash;
            var tab = stacked ? StackTab(item) ?? MaterialsTab : PersonalTab;
            if (shown != tab)
            {
                ShowTab(bot, tab);
                shown = tab;
            }

            var carriedBefore = bot.Reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Inventory && i.Class == item.Class);
            if (stacked)
            {
                if (SlotCentre(item) is not { } slot)
                {
                    bot.Failure($"No slot known for the stacked {item.Class}.");
                    all = false;
                    continue;
                }

                bot.Ui.ClickLeftPanel(slot);
            }
            else
                bot.Ui.ClickLeftPanel(CentreOf(item));

            if (!Wait(() => OnCursor(bot) is { } held && (stacked ? held.Class == item.Class : held.Id == item.Id), 2))
            {
                bot.Failure($"Could not pick up the stashed {item.Quality} {item.Class}.");
                bot.ClearCursor();
                all = false;
                continue;
            }

            bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, width, height));
            if (Wait(() => bot.Reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Inventory && i.Class == item.Class) > carriedBefore, 2))
                Bot.Log($"Took the {item.Quality} {item.Class} from the stash{(stacked ? "'s stacks" : "")}: {why}.");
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
        var stack = runes.Where(r => r.Class is not (ItemId.TirRune or ItemId.RalRune)).ToList();
        stack.AddRange(runes.Where(r => r.Class is ItemId.TirRune or ItemId.RalRune).GroupBy(r => r.Class).SelectMany(g => g.Skip(1)));
        // Gems but two chipped or standard ones (the cube's rejuvenations take one): stashed too.
        var gems = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && RuneUpgrades.IsGem(i.Class)).ToList();
        var forRejuvenations = gems.Where(g => g.IsChippedGem || g.IsStandardGem).Take(2).ToList();
        stack.AddRange(gems.Where(g => !forRejuvenations.Contains(g)));
        // Runes and gems left in the personal tab (stashed before the gems and runes tabs were used): moved to them.
        var loose = Slots.Count > 0
            ? inventory.Items.Where(i => i.Location == ItemLocation.Stash && StackTab(i) is not null && SlotCentre(i) is not null).ToList()
            : [];
        if (Slots.Count == 0)
            idle.AddRange(stack);
        if (idle.Count == 0 && (Slots.Count == 0 || stack.Count + loose.Count == 0))
            return;
        if (!Open(bot))
            return;
        if (Slots.Count > 0)
            StoreStacked(bot, stack, loose);
        if (idle.Count > 0)
            ShowTab(bot, PersonalTab);
        foreach (var item in idle)
        {
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            var stashed = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Stash).ToList();
            if (FreePlace(stashed, width, height) is not { } place)
            {
                // The stash full: a worse stashed treasure (worth less to her and to the mercenary) taken out to be sold,
                // so the better one goes in its place.
                if (!SwapOutWorse(bot, item, stashed, width, height, player))
                {
                    bot.Failure($"The stash has no room for the {item.Quality} {item.Class}, and nothing stashed is worth less: carried on.");
                    continue;
                }

                ShowTab(bot, PersonalTab);
                stashed = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Stash).ToList();
                if (FreePlace(stashed, width, height) is not { } freed)
                {
                    bot.Failure($"Swapped out, but still no room for the {item.Quality} {item.Class}: carried on.");
                    continue;
                }

                place = freed;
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

    /// <summary>
    /// Puts carried runes and gems, and those lying loose in the personal tab, on the gems and runes tabs, where each
    /// kind stacks in its slot (the stash open).
    /// </summary>
    private static void StoreStacked(Bot bot, IReadOnlyList<Item> carried, IReadOnlyList<Item> loose)
    {
        var moved = 0;
        foreach (var item in loose.Concat(carried))
        {
            var fromStash = item.Location == ItemLocation.Stash;
            var before = bot.Reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.StackedStash && i.Class == item.Class);
            if (fromStash)
            {
                ShowTab(bot, PersonalTab);
                bot.Ui.ClickLeftPanel(CentreOf(item));
            }
            else
                bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item));

            if (!Wait(() => OnCursor(bot)?.Id == item.Id, 2))
            {
                bot.Failure($"Could not pick up the {item.Class} to put it on its stash tab.");
                bot.ClearCursor();
                continue;
            }

            ShowTab(bot, StackTab(item)!.Value);
            bot.Ui.ClickLeftPanel(SlotCentre(item)!.Value);
            if (Wait(() => bot.Reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.StackedStash && i.Class == item.Class) > before, 2))
                moved++;
            else
            {
                bot.Failure($"The {item.Class} did not go on its stash tab; putting it back.");
                if (fromStash)
                    ShowTab(bot, PersonalTab);
                bot.ClearCursor();
            }
        }

        if (moved > 0)
        {
            Bot.Log($"Put {moved} runes and gems on the stash's gems and runes tabs ({loose.Count} of them from the personal tab).");
            bot.Proof("runes and gems stacked");
        }
    }

    // The stash opened on its personal tab, the inventory beside it.
    internal static bool Open(Bot bot)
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

    /// <summary>The stashed treasures taken out to be sold (a better one took their place): sold at the next sale.</summary>
    public static readonly HashSet<UnitId> ToSell = [];

    // What a treasure is worth: the more of what it is worth to her and to a mercenary.
    private static double Worth(Bot bot, Item item, MainPlayer player) =>
        Math.Max(bot.Items.Score(item, player.Class) ?? 0, bot.Items.MercenaryScore(item) ?? 0);

    /// <summary>
    /// With the stash full: the stashed treasure worth least (less than the new one), whose place makes room for the
    /// new one, taken into the inventory and marked to be sold. True when one was.
    /// </summary>
    private static bool SwapOutWorse(Bot bot, Item better, IReadOnlyList<Item> stashed, int width, int height, MainPlayer player)
    {
        var worth = Worth(bot, better, player);
        var worse = stashed
            .Where(i => ItemRules.IsTreasure(i) && !i.IsQuestItem && !i.IsRuneword && Worth(bot, i, player) < worth
                        && FreePlace(stashed.Where(s => s.Id != i.Id).ToList(), width, height) is not null)
            .MinBy(i => Worth(bot, i, player));
        if (worse is null)
            return false;
        Bot.Log($"The stash is full: the {worse.Quality} {worse.Class} (worth {Worth(bot, worse, player):F0}) makes way for the {better.Quality} {better.Class} (worth {worth:F0}), and is sold.");
        if (!Take(bot, [worse], "to be sold, a better one stashed in its place"))
            return false;
        ToSell.Add(worse.Id);
        Open(bot);
        return true;
    }
}
