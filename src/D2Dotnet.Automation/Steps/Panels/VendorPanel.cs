using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's Shop (Shop.cs: Purse, OpenTrade, IsHireling, TradeOption, BuyThis, Buy, IsOpen,
// AllGoods, OpenPotionShop) at stage 22 of the architecture's migration: the reader, the panels' clicks, the NPC menu and the clock
// given to it; the tabs and the grid are HdLayout's; its log lines in the same words through [LoggerMessage]; the
// deadlines read the clock's time. Two things the shop asked of the bot come in as arguments: whether their mercenary is
// dead (TownChores' knowledge of them, for a hireling's menu) and the gold Buy keeps (ShopService.RepairReserve, but none for
// the scrolls), so the rule stays with the town's services. What to buy and when is the Town's ShopService's and
// RestockService's (stage 38; the SampleBot's Shop until then).
// At stage 60 the members that wait became asynchronous (named ...Async, each wait awaited on the clock, a token
// passed to them); nothing else changed.

/// <summary>
/// A vendor's shop (vendorpanellayouthd.json, a left panel): opened through the NPC's Trade, its tabs, its goods and
/// buying them with a right click.
/// </summary>
public sealed partial class VendorPanel
{
    private readonly GameReader _reader;
    private readonly GameUi _ui;
    private readonly NpcDialog _dialog;
    private readonly IGameClock _clock;
    private readonly HdLayout _layout;
    private readonly ILogger _logger;

    /// <summary>A shop, clicked through <paramref name="ui"/> and opened through <paramref name="dialog"/>.</summary>
    /// <param name="reader">Reads the goods (a vendor's items) and the gold.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="dialog">The NPC's menu, where Trade is.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="layout">Where the tabs and the goods are.</param>
    /// <param name="logger">Where what was bought is logged.</param>
    public VendorPanel(GameReader reader, GameUi ui, NpcDialog dialog, IGameClock clock, HdLayout layout, ILogger<VendorPanel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(layout);
        (_reader, _ui, _dialog, _clock, _layout) = (reader, ui, dialog, clock, layout);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>When the last purchase was clicked, in whichever of the run's shop panels; one of its own unless given.</summary>
    public PurchasePace Pace { get; init; } = new();

    /// <summary>The text of the goods under the cursor, where the price is read; the game's unless a test gives its own.</summary>
    public Func<string?>? ReadTooltip { get; init; }

    private string? Tooltip() => ReadTooltip is { } read ? read() : _reader.ReadShopTooltip();

    /// <summary>The panels' clicks this shop goes through.</summary>
    public GameUi Ui => _ui;

    /// <summary>
    /// The gold the character can spend: carried and on their own page of the stash (the game pays a vendor, the smith's repairs
    /// included, from their page once what the character carries runs out: no trip to the stash for it). Not the shared pages', which
    /// the shops do not draw on (https://us.forums.blizzard.com/en/d2r/t/shared-stash-gold/15461).
    /// </summary>
    public int Purse() => Payable(_reader.ReadInventory());

    /// <summary>The gold the game's shops take from <paramref name="inventory"/>: what the character carries, then their own page of the stash.</summary>
    public static int Payable(Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        return inventory.Gold + inventory.StashGold.FirstOrDefault();
    }

    /// <summary>True when a vendor's goods are in memory: the shop is open.</summary>
    public bool IsOpen() => _reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Vendor);

    /// <summary>Waits until the shop just opened shows its goods: the panel up and as many read twice running; 400 ms at most.</summary>
    /// <param name="why">The wait's name in the idle log.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task ShownAsync(string why, CancellationToken cancellationToken = default)
    {
        var last = -1;
        return _clock.PollAsync(() =>
        {
            var goods = _reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Vendor);
            var steady = goods > 0 && goods == last && _reader.ReadMenus().NpcShop;
            last = goods;
            return steady;
        }, TimeSpan.FromMilliseconds(400), why, cancellationToken);
    }

    /// <summary>Opens the NPC's shop: their dialog, then Trade (found the first time for an NPC not measured yet).</summary>
    /// <param name="npc">The vendor.</param>
    /// <param name="mercenaryDead">Whether their mercenary is dead (asked only of a town's hireling, whose menu it changes).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (Their shop still open from the chore before is not opened again: one stop per person.)
    public async Task<bool> OpenTradeAsync(MonsterId npc, Func<bool> mercenaryDead, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mercenaryDead);
        if (Pace.OpenWith == npc && IsOpen() && _reader.ReadMenus().NpcShop)
            return true;
        // (Another's shop still open is closed before the character walks: a click on the way would land in its panel.)
        if (IsOpen() && _reader.ReadMenus().NpcShop && Pace.OpenWith != npc)
            await _dialog.CloseAsync(cancellationToken).ConfigureAwait(false);
        var open = await _dialog.ChooseOptionAsync(npc, IsOpen, settle: 1.5, option: TradeOption(npc, IsHireling(npc) && mercenaryDead()), cancellationToken).ConfigureAwait(false);
        Pace.OpenWith = open ? npc : null;
        return open;
    }

    /// <summary>True for a town's hireling (Kashya, Greiz, Asheara, Tyrael, Qual-Kehk).</summary>
    public static bool IsHireling(MonsterId npc) => TownNpcs.NpcTown(npc) is { } town && TownNpcs.Of(town)?.Hireling == npc;

    /// <summary>
    /// The row of Trade in the NPC's menu: the second (under Talk), but lower for a town's hireling who trades
    /// (Asheara), who hires out their mercenaries first (Talk, Hire, Trade: the second row opened their list of mercenaries,
    /// and their shop was tried for 45 s at every visit to Kurast, never opened), and offers to resurrect a dead one above
    /// that (Talk, Resurrect, Hire, Trade: run2611's base hunt in Kurast, its mercenary dead, picked Hire, then
    /// Resurrect, for 28 s). With none hired, or one alive, the menu has no Resurrect row.
    /// The Pandemonium Fortress's two (Jamella, Halbu) have no Talk row: Trade is their first. (The second opened Jamella's
    /// Gamble at every visit, seen through and closed for 4 s, and Halbu's Cancel twice over, 8 s.)
    /// </summary>
    public static int TradeOption(MonsterId npc, bool mercenaryDead) =>
        IsHireling(npc) ? (mercenaryDead ? 3 : 2) : npc is MonsterId.Jamella or MonsterId.Halbu ? 0 : 1;

    /// <summary>Shows a tab of the open shop (a tab's goods are in memory only once it is shown).</summary>
    /// <param name="tab">The tab, 0 the first (an item's <see cref="Item.Page"/>).</param>
    /// <param name="why">The wait's name in the idle log.</param>
    /// <param name="settle">How long the tab is given to show.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task ShowTabAsync(int tab, string why, TimeSpan settle, CancellationToken cancellationToken = default)
    {
        _ui.ClickLeftPanel(_layout.VendorTabs.CentreOf(tab));
        await _clock.DelayAsync(settle, why, cancellationToken).ConfigureAwait(false);
    }

    // The tab of the goods, then a right click on them (a vendor item's page is its tab: Akara's weapons on 1 and 2, the
    // rest on 3).
    private async Task RightClickGoodsAsync(Item goods, string why, CancellationToken cancellationToken, bool tabShown = false)
    {
        if (!tabShown)
            // (The tab shown is in no flag, and its goods stay in memory once shown: the frames a click takes.)
            await ShowTabAsync(goods.Page, why, GameFrames.ClickTaken, cancellationToken).ConfigureAwait(false);
        _ui.ClickLeftPanel(CentreOf(goods), right: true);
    }

    private (int X, int Y) CentreOf(Item goods) =>
        _layout.VendorGrid.CentreOfCells((goods.Position.X, goods.Position.Y), goods.Info?.InventoryWidth ?? 1, goods.Info?.InventoryHeight ?? 1);

    /// <summary>
    /// What the vendor asks for goods: worked out from the game's tables (<see cref="ShopPrices"/>) for the vendor whose shop
    /// is open; else as the game shows it with the cursor over them, null when it shows none within a second.
    /// </summary>
    /// <param name="goods">One of the open shop's.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<int?> PriceOfAsync(Item goods, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(goods);
        // (The game draws a weapon's or armour's price where no text of its interface holds it: a second hovered over each
        // for nothing, 19 December 2026. Each purchase checks the price worked out against the gold paid: LogPriceWrong.)
        if (WorkedOutPrice(goods) is { } worked)
            return worked;
        await ShowTabAsync(goods.Page, "Shop.PriceOf", GameFrames.ClickTaken, cancellationToken).ConfigureAwait(false);
        // (The text stays when the cursor leaves: a new one is waited for, up to 0.4 s; the same one again is the price of
        // goods that read the same, if it names these.)
        var before = Tooltip();
        _ui.HoverLeftPanel(CentreOf(goods));
        var (renewed, deadline) = (Now().AddSeconds(0.4), Now().AddSeconds(1));
        while (Now() < deadline)
        {
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(30), "Shop.PriceOf", cancellationToken).ConfigureAwait(false);
            _lastTooltip = Tooltip();
            if (_lastTooltip is { } text && GameReader.PriceIn(text) is { } price
                && (text != before || Now() >= renewed && goods.Info?.Name is { } name && text.Contains(name, StringComparison.OrdinalIgnoreCase)))
                return price;
        }

        // (Which text the game showed instead, for the price not read: 1.3 s spent at Fara's for none, 14:15:23.)
        LogNoPrice(_logger, goods.Info?.Name ?? goods.Class.ToString(), goods.Page, goods.Position.X, goods.Position.Y,
            _lastTooltip?.ReplaceLineEndings(" ") ?? "none", _lastTooltip == before, NoPriceSeen(goods));
        return null;
    }

    /// <summary>
    /// How long to wait before the next purchase's click, so long after the last one's: the game sells nothing for a click
    /// within half a second of the last purchase's, whichever goods it is on.
    /// </summary>
    // (Measured in run2664: clicks 133 and 434 ms after the last were refused, those 620 ms and more after it sold. With
    // the game at its full frame rate a payment shows after 60 to 300 ms: the second potion was then refused, 1.5 s were
    // waited for it, and the character left with 1 of the 14 mana potions wanted.)
    // The price from the game's tables for the vendor whose shop is open; null when no vendor is known or the tables give none.
    private int? WorkedOutPrice(Item goods) =>
        Pace.OpenWith is { } vendor
            ? _reader.Database.ShopPrices.Price(goods, vendor, _reader.ReadQuests(), _reader.ReadMainPlayer()?.GetStat(StatId.ReducePrices) ?? 0)
            : null;

    // The last tooltip read for a price, for the line of goods that showed none (gambles at Jamella, run2781).
    private string? _lastTooltip;

    public static TimeSpan PauseBeforeNextPurchase(TimeSpan sinceLast) =>
        sinceLast >= BetweenPurchases ? TimeSpan.Zero : BetweenPurchases - sinceLast;

    // (Kept: the game's own refusal of a purchase within about half a second of the last, measured in run2664 above; no
    // flag tells when it will take the next one.)
    private static readonly TimeSpan BetweenPurchases = TimeSpan.FromMilliseconds(600);

    // Waits out the game's half second after the last purchase's click, whatever was bought and through which panel.
    private async Task WaitToBuyAsync(string why, CancellationToken cancellationToken)
    {
        if (Pace.LastClick is { } last && PauseBeforeNextPurchase(Now() - last) is var pause && pause > TimeSpan.Zero)
            await _clock.DelayAsync(pause, why, cancellationToken).ConfigureAwait(false);
    }

    // Waits for the gold to go down from what it was; 1.5 s caps a click the game refused (it says so by nothing else).
    private async Task WaitForPaymentAsync(int gold, string why, CancellationToken cancellationToken) =>
        await _clock.UntilAsync(() => Purse() != gold, TimeSpan.FromSeconds(1.5), why, cancellationToken).ConfigureAwait(false);

    /// <summary>Buys that one item the vendor shows (a right click on it); true when the gold went down.</summary>
    /// <param name="goods">One of the open shop's.</param>
    /// <param name="atMost">What it may cost, by the price the game shows (null: whatever it costs). Dearer, or no price to read: not bought.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (Bought first and the gold looked at after, 5 of 14 purchases cost more than the whole budget: run 2637, a breastplate
    // for 25,975 with 4,522 to spend, and the mercenary's resurrection was out of reach.)
    public async Task<bool> BuyThisAsync(Item goods, int? atMost = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(goods);
        int? price = null;
        if (atMost is { } budget)
        {
            // (Never more than the character has, and not looked at when its table cost, where a shop's price starts, is beyond that:
            // a Warlock with 9 gold hovered twelve of Charsi's goods "with 5,000 to spend", a second each, run3608 19
            // December 2026.)
            var most = Math.Min(budget, Purse());
            if (goods.Info is { Cost: > 0 } info && info.Cost > most)
            {
                LogNotBought(_logger, goods.Quality, info.Name, $"costs {info.Cost:N0} or more", most);
                return false;
            }

            price = await PriceOfAsync(goods, cancellationToken).ConfigureAwait(false);
            if (price is null || price > most)
            {
                LogNotBought(_logger, goods.Quality, goods.Info?.Name ?? goods.Class.ToString(), price is { } asked ? $"costs {asked:N0}" : $"shows no price ({NoPriceSeen(goods)})", most);
                return false;
            }
        }

        await WaitToBuyAsync("Shop.BuyThis", cancellationToken).ConfigureAwait(false);
        var gold = Purse();
        // (The purchase before paid for only now: see BuyAsync.)
        if (price is { } costs && costs > gold)
        {
            LogNotBought(_logger, goods.Quality, goods.Info?.Name ?? goods.Class.ToString(), $"costs {costs:N0}", gold);
            return false;
        }

        await RightClickGoodsAsync(goods, "Shop.BuyThis", cancellationToken).ConfigureAwait(false);
        Pace.LastClick = Now();
        await WaitForPaymentAsync(gold, "Shop.BuyThis", cancellationToken).ConfigureAwait(false);
        var bought = Purse() < gold;
        if (bought)
            LogBoughtThis(_logger, goods.Quality, goods.Class, gold - Purse());
        if (bought && price is { } shown && gold - Purse() != shown)
            LogPriceWrong(_logger, goods.Class, shown, gold - Purse());
        return bought;
    }

    /// <summary>
    /// Buys up to <paramref name="count"/> of an item from the open shop (a right click on it), while there is gold for it;
    /// returns how many were bought, checked through the gold.
    /// </summary>
    /// <param name="item">What to buy.</param>
    /// <param name="count">How many at most.</param>
    /// <param name="keepGold">The gold not spent on it (kept for repairs); buying stops below it.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<int> BuyAsync(ItemId item, int count, int keepGold, CancellationToken cancellationToken = default)
    {
        var (bought, started) = (0, Now());
        int? tab = null;
        // (Each purchase: from its click to the gold going down, and from the click before it.)
        var paid = new List<string>();
        for (var i = 0; i < count; i++)
        {
            // Gold kept for repairs (potions bought at every visit of a long Act 4 struggle left their 17 gold, and a
            // broken shield).
            if (Purse() < keepGold)
                break;
            if (_reader.ReadInventory().Items.FirstOrDefault(v => v.Location == ItemLocation.Vendor && v.Class == item) is not { } goods)
                break;
            // Not clicked for when its price is more than the character has: the shop takes nothing, and the click and the wait for it
            // are time lost. (Run3809, 16:58:35-42, 21 December 2026: Kessra, a new Assassin with 8 gold, clicked a Tome of
            // Identify, scrolls, a potion and a key, 1.7 s each, none taken.) Its price is the one worked out from the game's
            // tables, for a tome or a key too, not only the table cost of a potion or scroll: Thornwyn, a Druid with 47 gold,
            // clicked a Tome of Identify and a key at each visit, 1.5 s each, none taken (run3846 07:45:34, 07:51:00).
            var price = WorkedOutPrice(goods) ?? MostItCosts(goods);
            if (price is { } cost && cost > Purse())
            {
                LogTooDear(_logger, item, cost, Purse());
                break;
            }

            await WaitToBuyAsync("Shop.Buy", cancellationToken).ConfigureAwait(false);
            var gold = Purse();
            // Asked again with the gold of now: a scroll can be in its tome before it is paid for, and the purse read right
            // after still holds its price, for the same goods or the next. (Thornwyn clicked a second Scroll of Town Portal
            // with 2 gold left, run3847 08:34:17, and a healing potion with 16 after a scroll, run3849 09:09:18: 1.5 s each
            // for nothing.)
            if (gold < keepGold)
                break;
            if (price is { } costsNow && costsNow > gold)
            {
                LogTooDear(_logger, item, costsNow, gold);
                break;
            }

            var had = Carried(item);
            // (The tab shown once, not again for each of nine potions.)
            await RightClickGoodsAsync(goods, "Shop.Buy", cancellationToken, tabShown: tab == goods.Page).ConfigureAwait(false);
            tab = goods.Page;
            var clicked = Now();
            var since = Pace.LastClick is { } before ? $"{(clicked - before).TotalMilliseconds:0} ms after the click before" : "the first click";
            Pace.LastClick = clicked;
            // (Taken when the gold goes down or the item is theirs. A potion bought into the belt is paid for some 700 ms after
            // its click, the item theirs later still, against some 15 ms for one into the bag (run3644, 17:06): the game's own
            // time, within a little of the half second it refuses a next purchase in anyway, so nothing to cut but by a fill.)
            bool Taken() => Purse() != gold || Carried(item) > had;
            await _clock.UntilAsync(Taken, TimeSpan.FromSeconds(1.5), "Shop.Buy", cancellationToken).ConfigureAwait(false);
            paid.Add($"{(Now() - clicked).TotalMilliseconds:0}");
            if (!Taken())
            {
                // Not enough gold, or the click missed.
                var listed = _reader.ReadInventory().Items.Where(v => v.Location == ItemLocation.Vendor && v.Class == item).ToList();
                LogNotTaken(_logger, item, count - bought, gold, goods.Id.Value, goods.Page, goods.Position, since,
                    string.Join(", ", listed.Select(v => $"{v.Id.Value} on tab {v.Page} at {v.Position.X},{v.Position.Y}")), Tooltip()?.ReplaceLineEndings(" "));
                break;
            }
            bought++;
        }

        if (bought > 0)
            LogBought(_logger, bought, item, (Now() - started).TotalSeconds, string.Join(", ", paid));
        return bought;
    }

    // What was seen where the price should have been (the shop's text and where it was looked for, the hover, the panel
    // open), for goods that showed none: Larzuk's Chaos Armor read no text at all at two visits (run2893, run2900), the
    // same reads as Anya's gambles, which have shown their prices since 141246e.
    private string NoPriceSeen(Item goods) =>
        $"{(ReadTooltip is null ? _reader.DescribeShopTooltip() : $"the tooltip: \"{_lastTooltip?.ReplaceLineEndings(" | ")}\"")}; hovered at {CentreOf(goods)} on tab {goods.Page}, "
        + $"its cells {goods.Position.X},{goods.Position.Y} ({goods.Info?.InventoryWidth ?? 1}x{goods.Info?.InventoryHeight ?? 1}); the shop's panel {(_reader.ReadMenus().NpcShop ? "open" : "not open")}"
        + CostTextsOnce();

    // Where the interface holds a text with a price now, looked for once a run when none was read where the tooltip was
    // found (19 December 2026: the grid's text at 0x558 read "" for every hover of the Warlock's, and no price was read in
    // any log kept; the game may keep it elsewhere since).
    private string CostTextsOnce()
    {
        if (ReadTooltip is not null || _costTextsLooked)
            return "";
        _costTextsLooked = true;
        var found = _reader.FindWidgetTexts((_, _, text) => text.Contains("Cost", StringComparison.OrdinalIgnoreCase) || text.Contains("Sell", StringComparison.OrdinalIgnoreCase));
        return found.Count == 0 ? "; no text of the interface names a cost"
            : "; texts naming a cost: " + string.Join("; ", found.Take(8).Select(f => $"{f.Path} +0x{f.Offset:X}: \"{f.Text.ReplaceLineEndings(" | ")}\""));
    }

    private bool _costTextsLooked;

    // How many of it the character carries: loose in the bag and the belt, and in its tome for a scroll.
    private int Carried(ItemId item)
    {
        var tome = item == ItemId.ScrollOfTownPortal ? ItemId.TomeOfTownPortal : item == ItemId.ScrollOfIdentify ? ItemId.TomeOfIdentify : (ItemId?)null;
        return _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Belt)
            .Sum(i => i.Class == item ? 1 : i.Class == tome ? i.GetStat(StatId.Quantity) ?? 0 : 0);
    }

    // Dearer than any potion or scroll a vendor sells (a Greater Mana Potion is a few hundred in Hell).
    private const int NoPriceMatters = 5_000;

    // The most goods cost whose price the game takes from its item table, not from the goods' own stats: potions and scrolls,
    // at their table cost, for a vendor npc.txt has no row of. Null for the rest, whose price is read.
    private static int? MostItCosts(Item goods) =>
        (goods.IsPotion || goods.IsAntidotePotion || goods.IsThawingPotion || goods.IsStaminaPotion || goods.IsType(ItemTypeCode.Scroll)) && goods.Info is { Cost: > 0 } kind ? kind.Cost : null;

    /// <summary>What the open shop asks for one of a kind it has; null: none there, or no price known without reading it.</summary>
    internal int? AsksFor(ItemId item) =>
        _reader.ReadInventory().Items.FirstOrDefault(v => v.Location == ItemLocation.Vendor && v.Class == item) is { } goods ? WorkedOutPrice(goods) ?? MostItCosts(goods) : null;

    /// <summary>From how many on one click that fills is worth looking at the price first.</summary>
    public const int FillFrom = 3;

    /// <summary>
    /// Buys a belt's worth of potions or a tome's of scrolls with one click (a right click with Shift held), when its price
    /// leaves <paramref name="keepGold"/>; else, and for what that click did not bring, up to <paramref name="count"/> one by
    /// one (<see cref="BuyAsync"/>). Returns how many were bought.
    /// </summary>
    /// <remarks>
    /// The game buys until the belt takes no more (columns of the kind, then empty ones) or the tome is full, for goods the
    /// vendor always has: SUNITNPC_BuyItem's <c>bMultibuy</c> in D2MOO, https://github.com/ThePhrozenKeep/D2MOO
    /// (source/D2Game/src/UNIT/SUnitNpc.cpp), and https://classic.battle.net/diablo2exp/basics/controls.shtml.
    /// </remarks>
    /// <param name="item">What to buy.</param>
    /// <param name="fills">How many the one click buys: the belt's free slots for it (<c>BeltFill.Slots</c>), the tome's room; 0: it is not used.</param>
    /// <param name="count">How many are wanted.</param>
    /// <param name="keepGold">The gold not spent on it.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<int> BuyFillAsync(ItemId item, int fills, int count, int keepGold, CancellationToken cancellationToken = default)
    {
        var got = 0;
        if (count >= FillFrom && fills >= count && Pace.FillsWork
            && _reader.ReadInventory().Items.FirstOrDefault(v => v.Location == ItemLocation.Vendor && v.Class == item) is { } goods)
        {
            var started = Now();
            var carried = Carried(item);
            // Rich enough that no price of potions or scrolls matters: no price read (the tooltip read empty in run 2789, and no
            // click had ever filled: 12 potions one by one at the game's half-second pace).
            // Goods the game prices by its table (potions, scrolls) cost at most their cost there (450 or 500 paid for a Super
            // Healing Potion of cost 500): that answers whether the fill is affordable, with no tooltip. (Run 3554, Jamella: the
            // tooltip of the Super Healing Potion at 9,9 read empty twice, a text of length 37 starting with a nul; no fill and
            // no healing potion bought, and the character went to the Hellforge with none in their belt.)
            // (What this vendor asks, first: Malah asks double until the siege is lifted.)
            var price = (WorkedOutPrice(goods) ?? MostItCosts(goods)) is { } most ? ((long)most * fills <= Purse() - keepGold ? 0 : -1)
                : (long)NoPriceMatters * fills <= Purse() - keepGold ? 0 : await PriceOfAsync(goods, cancellationToken).ConfigureAwait(false) ?? -1;
            if (price >= 0 && (long)price * fills <= Purse() - keepGold)
            {
                await WaitToBuyAsync("Shop.BuyFill", cancellationToken).ConfigureAwait(false);
                var (gold, stashed) = (Purse(), _reader.ReadInventory().StashGold.FirstOrDefault());
                // (Its tab is shown: the price was read on it.)
                _ui.ShiftRightClickLeftPanel(CentreOf(goods));
                Pace.LastClick = Now();
                await WaitForPaymentAsync(gold, "Shop.BuyFill", cancellationToken).ConfigureAwait(false);
                // (What the character carries goes first, the stash's share a moment later: read in between, 343 gold for four Super Mana Potions was taken for one of them, three more
                // were bought singly, and every tome of the run scroll by scroll, 18 in 12 s; run4462 21:40:03-21:48:58, 29 December 2026, and 13 runs before it.)
                bool Halfway() => stashed > 0 && _reader.ReadInventory() is { Gold: 0 } now && now.StashGold.FirstOrDefault() == stashed;
                // Every one of them is paid for by itself: until the gold stands still.
                for (var (before, deadline) = (gold, Now().AddSeconds(1.5)); (Purse() != before || Halfway()) && Now() < deadline;)
                {
                    before = Purse();
                    await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "Shop.BuyFill", cancellationToken).ConfigureAwait(false);
                }

                // (No price read before: what the character carries more, else the fill, which buys what the room holds: the character was rich enough
                // for it. Not the price read now: the goods a fill buys are not in the game's item list for seconds (16:00 and
                // 16:33, 3,600 gold gone for 4 Super Mana and 8 Super Healing Potions, none seen for 2.3 s), and the price
                // looked for then cost a second each, the tooltip empty.)
                if (price == 0 && Carried(item) - carried is > 0 and var more)
                    price = (gold - Purse()) / more;
                // (None seen yet, no price: the gold tells one from a fill. One costs about its cost in the item table, 450 and 900
                // for Super Healing and Super Mana Potions of costs 500 and 1,000 at Lysander; two at least 1.5 times it. A fill that
                // brought one was counted as the whole fill, and not made up singly, CI 17 December 2026.)
                var spent = gold - Purse();
                got = price > 0 ? spent / (int)price
                    : spent <= 0 ? 0
                    : goods.Info is { Cost: > 0 } kind && spent < kind.Cost * 3 / 2 ? 1
                    : fills;
                Pace.Filled(got);
                LogFilled(_logger, got, item, fills, gold - Purse(), (Now() - started).TotalSeconds);
            }
        }

        return got < count ? got + await BuyAsync(item, count - got, keepGold, cancellationToken).ConfigureAwait(false) : got;
    }

    /// <summary>
    /// The goods of every tab of the open shop. The game holds them all once the shop is open: no tab is shown for them.
    /// </summary>
    // (Measured 17 December 2026, four shops: every tab's goods were read before any tab was shown, the same after each
    // tab; showing the four tabs one by one cost a second a shop, 21 times a run. The shop's goods come a moment after it
    // opens, and page by page: until the same goods are read on two frames in a row. 600 ms caps a shop that never fills.)
    // (Taken at the first goods read, Akara's weapons came without their potions' page, and a new Barbarian went out with an
    // empty belt, run3651 18:42:51, 19 December 2026; the same three times before, run3593, run3601.)
    public async Task<List<Item>> AllGoodsAsync(CancellationToken cancellationToken = default)
    {
        var deadline = Now().AddMilliseconds(600);
        var before = -1;
        while (true)
        {
            var goods = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor).ToList();
            if (goods.Count > 0 && goods.Count == before || Now() >= deadline)
                return goods;
            before = goods.Count;
            await _clock.DelayAsync(GameFrames.One, "Shop.AllGoods", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The shop of a potion seller opened for trade, not gamble: one showing no potions is Gamble (a menu whose rows are
    /// not where <see cref="TradeOption"/> has them), closed, and the row beside it taken.
    /// </summary>
    /// <param name="vendor">The potion seller.</param>
    /// <param name="mercenaryDead">Whether their mercenary is dead (for a hireling's menu).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> OpenPotionShopAsync(MonsterId vendor, Func<bool> mercenaryDead, CancellationToken cancellationToken = default)
    {
        if (!await OpenTradeAsync(vendor, mercenaryDead, cancellationToken).ConfigureAwait(false))
            return false;
        await ShownAsync("Shop.OpenPotionShop", cancellationToken).ConfigureAwait(false);
        if ((await AllGoodsAsync(cancellationToken).ConfigureAwait(false)).Any(g => g.IsPotion))
            return true;
        // (No pause after it: the close waits for the menu's and the shop's flags to go down.)
        await _dialog.CloseAsync(cancellationToken).ConfigureAwait(false);
        return await _dialog.ChooseOptionByKeysAsync(vendor, IsOpen, settle: 1.5, option: OtherTradeOption(vendor), cancellationToken).ConfigureAwait(false)
            && (await AllGoodsAsync(cancellationToken).ConfigureAwait(false)).Any(g => g.IsPotion);
    }

    /// <summary>The row to try when <see cref="TradeOption"/>'s showed no potions: the first, or the second where that was the first.</summary>
    internal static int OtherTradeOption(MonsterId npc) => TradeOption(npc, mercenaryDead: false) == 0 ? 1 : 0;

    private DateTimeOffset Now() => _clock.Time.GetUtcNow();

    [LoggerMessage(Level = LogLevel.Information, Message = "No price read for the {Item} on tab {Page} at {X},{Y} within a second: the tooltip read \"{Tooltip}\" (the one before it: {Same}); {Where}.")]
    private static partial void LogNoPrice(ILogger logger, string item, int page, int x, int y, string tooltip, bool same, string where);

    [LoggerMessage(Level = LogLevel.Information, Message = "Not buying the {Item}: it costs {Cost:N0} gold, and the character has {Gold:N0} the shop takes.")]
    private static partial void LogTooDear(ILogger logger, ItemId item, int cost, int gold);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bought {Quality} {Item} for {Gold} gold.")]
    private static partial void LogBoughtThis(ILogger logger, ItemQuality quality, ItemId item, int gold);

    [LoggerMessage(Level = LogLevel.Information, Message = "Not bought: the {Quality} {Item} {Price}, with {Most:N0} to spend on it.")]
    private static partial void LogNotBought(ILogger logger, ItemQuality quality, string item, string price, int most);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The price of the {Item} was taken for {Shown} and the shop took {Paid}.")]
    private static partial void LogPriceWrong(ILogger logger, ItemId item, int shown, int paid);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bought {Count} {Item} in {Seconds:F1} s (paid after {Paid} ms).")]
    private static partial void LogBought(ILogger logger, int count, ItemId item, double seconds, string paid);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bought {Count} {Item} with one click (room for {Fills}) for {Gold:N0} gold in {Seconds:F1} s.")]
    private static partial void LogFilled(ILogger logger, int count, ItemId item, int fills, int gold, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "The shop took nothing for the {Item} ({Wanted} still wanted, {Gold:N0} gold): clicked {Id} on tab {Tab} at {At}, {Since}; listed: {Listed}; shown: \"{Shown}\".")]
    private static partial void LogNotTaken(ILogger logger, ItemId item, int wanted, int gold, uint id, int tab, Point at, string since, string listed, string? shown);
}
