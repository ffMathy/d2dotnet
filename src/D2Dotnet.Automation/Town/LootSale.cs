using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim at stage 69 (step 14) of the architecture's migration from the SampleBot's TownChores (SellLootHereAsync, which
// the repairs asked through ILegacyTownServices.SellLootToSmithAsync, and SellInOpenShopAsync, which the town chores'
// SellAsync calls too). What they asked of the bot is given to it: the reader, them (Bot.Player, which beats the
// heartbeat), the sell policy and the gear rules (what the mercenary would wear better), the purse, the inventory panel
// (where an item is), the cursor put back and the failures pictured. The visit's panels' clicks are passed in (the GameUi
// the town chores clicked through). The log lines go through ILogger in the same words; the waits are the town's
// (TownChores.Wait's loop, on the game's clock, under the same name).

/// <summary>Carried items sold in the open shop: the loot the rules sell, or a list of them.</summary>
public sealed partial class LootSale
{
    // A shop's goods (vendorpanellayouthd, a left panel) are from (91, 233), in 98-pixel cells: an item is dropped on them.
    private const int Cell = 98;
    // What the shop's pages hold, and on which a place of the item's size is free: a vendor takes an item only where it has room
    // for it (a diagnosis; a Throwing Spear and a Morning Star were refused, 14 and 15 December 2026).
    private string ShopRoom(Item item)
    {
        var (width, height) = ItemGrid.SizeOf(item);
        var goods = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor).ToList();
        return $"Its size {width}x{height}; the shop: " + string.Join("; ", goods.GroupBy(g => g.Page).OrderBy(g => g.Key).Select(page =>
        {
            var taken = new bool[10, 10];
            foreach (var good in page)
            {
                var (w, h) = ItemGrid.SizeOf(good);
                for (var x = good.Position.X; x < Math.Min(10, good.Position.X + w); x++)
                    for (var y = good.Position.Y; y < Math.Min(10, good.Position.Y + h); y++)
                        if (x >= 0 && y >= 0)
                            taken[x, y] = true;
            }

            var free = Enumerable.Range(0, 11 - width).Any(x => Enumerable.Range(0, 11 - height).Any(y =>
                Enumerable.Range(x, width).All(a => Enumerable.Range(y, height).All(b => !taken[a, b]))));
            return $"page {page.Key} {page.Count()} goods, {(free ? "room" : "no room")} for it";
        })) + ".";
    }

    private static readonly (int X, int Y) ShopDropPoint = (91 + 5 * Cell, 233 + 4 * Cell);

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly HeartbeatPlayer _player;
    private readonly SellPolicy _selling;
    private readonly GearEvaluator _rules;
    private readonly ShopService _shops;
    private readonly InventoryPanel _inventory;
    private readonly ICursorClearer _cursor;
    private readonly ProofTrail _proof;
    private readonly WantedGuard _guard;
    private readonly ILogger _logger;

    /// <summary>Items sold through the open shop.</summary>
    /// <param name="reader">The inventory, the gold and the mercenary read.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="player">Them, read afresh at a safe point (what the character sells).</param>
    /// <param name="selling">What is sold.</param>
    /// <param name="rules">What the mercenary would wear better (kept from the sale).</param>
    /// <param name="shops">The purse, before and after the sale.</param>
    /// <param name="inventory">The inventory panel (where each item is clicked).</param>
    /// <param name="cursor">An item that did not come up put back from the cursor.</param>
    /// <param name="proof">The failures pictured.</param>
    /// <param name="guard">What is wanted is refused, whoever chose it.</param>
    /// <param name="logger">The log lines.</param>
    public LootSale(GameReader reader, IGameClock clock, HeartbeatPlayer player, SellPolicy selling, GearEvaluator rules, ShopService shops,
        InventoryPanel inventory, ICursorClearer cursor, ProofTrail proof, WantedGuard guard, ILogger<LootSale>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(selling);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(guard);
        (_reader, _clock, _player, _selling, _rules, _shops, _inventory, _cursor, _proof, _guard) = (reader, clock, player, selling, rules, shops, inventory, cursor, proof, guard);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// Sells, in the open shop, the carried loot the rules sell, but nothing the mercenary would wear better (the visit's
    /// sale comes after their gear is seen to); the gold it brought.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<int> SellLootToSmithAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var player = _player.Player();
        var equipped = Equipped();
        var mercenary = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        var mercenaryWears = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var loot = Carried().Where(i => _selling.IsToSell(i, player, equipped)
                                        && (mercenary is null || !_rules.IsMercenaryUpgrade(i, mercenary, mercenaryWears))).ToList();
        if (loot.Count == 0)
            return 0;
        var before = _shops.Purse();
        Log(_logger, $"Short of gold for the repair: {loot.Count} items of loot sold to the smith, the repair tried again.");
        await SellInOpenShopAsync(ui, loot, cancellationToken: cancellationToken).ConfigureAwait(false);
        return _shops.Purse() - before;
    }

    // Each item picked up and dropped on the open shop, checked through the gold.
    /// <summary>Each of <paramref name="toSell"/> picked up and dropped on the open shop, checked through the gold.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="toSell">The carried items to sell.</param>
    /// <param name="evenPotions">Potions the character wants go too: the room is needed for more.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task SellInOpenShopAsync(GameUi ui, IReadOnlyList<Item> toSell, bool evenPotions = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(toSell);
        foreach (var item in toSell)
        {
            var phases = new PhaseTimes(_clock.Time);
            var gold = _reader.ReadInventory().Gold;
            // Where the item is now (selling moves nothing, but the list read before may be stale).
            var now = Carried().FirstOrDefault(i => i.Id == item.Id) ?? item;
            if (!(evenPotions && WantedGuard.IsSparePotion(now)) && !_guard.MaySell(now))
                continue;
            phases.Ended("whether it may go");
            ui.ClickRightPanel(_inventory.CentreOf(now));
            if (!await WaitAsync(() => OnCursor()?.Id == item.Id, 2, cancellationToken).ConfigureAwait(false))
            {
                _proof.Failure($"Could not pick up {item.Quality} {item.Class} at {now.Position} to sell it (on the cursor: {OnCursor()?.Class.ToString() ?? "nothing"}).");
                await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                continue;
            }

            phases.Ended("picked up");
            // (Clicked again while it is still in hand: the second sale of a visit, right after the first, did not take in five of
            // five, 2026-12-14, and a Reflex Bow of 11,386 gold went out of the shop again, for a trip of its own.)
            // (The game's half second, as between two purchases: the shop does not take a sale sooner after the last one's click. Of 52
            // sales after another, 14 December 2026, the 3 clicked 331 to 464 ms after it were refused and cost 1.4 s each, the 49
            // at 500 ms and more were all taken.)
            if (_soldWith is { } last && BetweenSales - _clock.Time.GetElapsedTime(last) is var pause && pause > TimeSpan.Zero)
                await _clock.DelayAsync(pause, "LootSale.BetweenSales", cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Nor sooner after a purchase's click: one pace for the shop's trade, both ways.)
            if (Pace?.LastClick is { } bought && VendorPanel.PauseBeforeNextPurchase(_clock.Time.GetUtcNow() - bought) is var wait && wait > TimeSpan.Zero)
                await _clock.DelayAsync(wait, "LootSale.BetweenSales", cancellationToken: cancellationToken).ConfigureAwait(false);
            var (clicks, sold, started) = (0, false, _clock.Time.GetTimestamp());
            var afterLast = _soldWith is { } with ? $", {_clock.Time.GetElapsedTime(with, started).TotalMilliseconds:0} ms after the last sale's click" : "";
            var clicked = started;
            while (!sold && clicks < DropClicks && (clicks == 0 || OnCursor()?.Id == item.Id))
            {
                clicks++;
                clicked = _clock.Time.GetTimestamp();
                ui.ClickLeftPanel(ShopDropPoint);
                // (Sold once it is gone from them: in hand no more, nor back in their bag. Their gold going up said it before, and a
                // Key sold for next to nothing read as refused and was clicked back into their bag, run3679 23:33:24.)
                sold = await WaitAsync(() => OnCursor() is null && (_reader.ReadInventory().Gold > gold || Full(gold) || Gone(item)), 0.7, cancellationToken).ConfigureAwait(false);
            }

            // (Three sales took three seconds, 2026-12-14, 19:10:31: each part of one is told.)
            string Took()
            {
                phases.Ended("dropped on the shop");
                return $" ({phases}{afterLast})";
            }

            if (sold)
            {
                // (The payment, which comes after the item is gone: 29 of 49 sales read "for 0 gold", and the belt's fill right after
                // one read its late payment as gold spent, "Bought 0 HealingPotion ... for -4,066 gold", run3706 05:49:13. Every
                // sale brings at least 1 gold; a purse that is full takes none.)
                if (_reader.ReadInventory().Gold <= gold && !Full(gold))
                    await WaitAsync(() => _reader.ReadInventory().Gold > gold, LatePayment, cancellationToken).ConfigureAwait(false);
                _soldWith = clicked;
                // (A purchase waits for a sale's click as for a purchase's: the belt's fill right after a sale bought nothing, its
                // gold going up by the sale's late payment, four times in an hour, run3699-3700, and 12 potions were then bought one
                // by one at 700 ms each.)
                if (Pace is { } pace)
                    pace.LastClick = _clock.Time.GetUtcNow() - _clock.Time.GetElapsedTime(clicked);
                Log(_logger, $"Sold {item.Quality} {item.Class} for {_reader.ReadInventory().Gold - gold} gold"
                    + Took()
                    + (clicks > 1 ? $", at click {clicks}, {_clock.Time.GetElapsedTime(started).TotalMilliseconds:0} ms after the first." : "."));
            }
            else
            {
                _proof.Failure($"Could not sell {item.Class}; putting it back. {ShopRoom(item)}");
                ui.ClickRightPanel(_inventory.CentreOf(item));
                await WaitAsync(() => OnCursor() is null, 2, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The shop's pace shared with the purchases (null: sales keep only their own).</summary>
    public PurchasePace? Pace { get; init; }

    // The click the last sale was taken with, and the time the shop wants between two.
    private long? _soldWith;

    private static readonly TimeSpan BetweenSales = TimeSpan.FromMilliseconds(550);

    // A cap on the wait for a sale's payment, which ends on the gold going up: the latest seen came 1.5 s after the click
    // (run3706 05:49:29, a purchase's).
    private const double LatePayment = 2;

    // The clicks on the shop with one item in hand.
    private const int DropClicks = 4;

    // A purse as full as their level lets it be (10,000 a level) takes no more gold: the item gone is all there is to see.
    private bool Full(int gold) => gold >= _player.Player().Level * 10_000;

    private IReadOnlyList<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    // Gone from them: neither in hand, nor in their bag or belt (sold: the shop has it).
    private bool Gone(Item item) => _reader.ReadInventory().Items.All(i => i.Id != item.Id);

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) =>
        TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
