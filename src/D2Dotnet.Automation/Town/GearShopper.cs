using System.Collections.Immutable;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim at stage 69 (step 19) of the architecture's migration from the SampleBot's TownChores: an empty slot filled from the
// smith's goods (BuyMissingGearAsync) and their bow's ammunition (SeeToAmmunitionAsync, stage 47). What they asked of the bot
// is given to it: the reader, the game's tables, the gear rules, the shops, the gold out of the stash, the gear worn, the
// skills their weapon casts and the town's roles. The visit's panels' clicks are passed in. The log lines go through ILogger
// in the same words; the waits are the game clock's under the same names.

/// <summary>What the character must wear and does not, bought from the town's smith: an empty slot's item, their bow's arrows.</summary>
public sealed partial class GearShopper
{
    // The slots worth filling from a shop when empty.
    private static readonly ImmutableArray<GearSlot> ShopSlots = [GearSlot.Belt, GearSlot.Gloves, GearSlot.Feet, GearSlot.Head];

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IGameClock _clock;
    private readonly IItemEvaluator _rules;
    private readonly ShopService _shops;
    private readonly GoldService _gold;

    // The least the goods wanted at each smith cost when last seen (the process's: a base's price only rises with the difficulty).
    private readonly Dictionary<MonsterId, int> _cheapest = [];
    // The level at which the vendors' weapons were last weighed against theirs (the process's).
    private int _weaponsSeenAt;

    // The gold from which they are weighed again at that level: what the cheapest one worth having asks for.
    private int _weaponGold = int.MaxValue;

    // Gold (all theirs) from which the vendors' weapons are weighed: below it, three quarters of it buy none (a Scepter is some 350 in Act 1).
    private const int WeaponLookFrom = 300;

    // What a vendor's weapon must be worth to be bought, in their life: a quarter more damage (ln 1.25).
    private const double WeaponGainWorth = 0.22;
    private readonly GearWearer _wearer;
    private readonly WeaponSkills _weapons;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>Gear bought through <paramref name="shops"/>.</summary>
    /// <param name="reader">The inventory and the smith's goods read.</param>
    /// <param name="data">The game's tables (which ammunition their bow shoots).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="rules">The gear rules: what slot an item takes, whether the character can wear it, its score.</param>
    /// <param name="shops">The smith's shop and the purse.</param>
    /// <param name="gold">Gold out of the stash, when the character carries little.</param>
    /// <param name="wearer">A quiver put in their other hand.</param>
    /// <param name="weapons">The skills their weapon casts, read again once the quiver is worn.</param>
    /// <param name="roles">Them, the act's town, the shop closed, the failures and moments pictured.</param>
    /// <param name="logger">The log lines.</param>
    public GearShopper(GameReader reader, GameDatabase data, IGameClock clock, IItemEvaluator rules, ShopService shops, GoldService gold,
        GearWearer wearer, WeaponSkills weapons, TownServiceRoles roles, ILogger<GearShopper>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(gold);
        ArgumentNullException.ThrowIfNull(wearer);
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _data, _clock, _rules, _shops, _gold) = (reader, data, clock, rules, shops, gold);
        (_wearer, _weapons, _roles) = (wearer, weapons, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// An empty belt, gloves, boots or helm slot: the best item for it the character can wear bought from the town's smith (gold
    /// out of the stash for it if need be); and a weapon for a mercenary who has none. The character lost theirs with a corpse, and with no belt only four potions fit in it.
    /// True when something was bought.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> BuyMissingGearAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var player = _roles.Player.Player();
        var empty = ShopSlots.Where(s => !Equipped().Any(e => _rules.SlotOf(e) == s)
            && !Carried().Any(c => _rules.SlotOf(c) == s && _rules.CanWear(player, c))).ToList();
        // A weapon their attack is cast with, when the character has none the character can wear (worn or carried; one in the stash the outfit has
        // taken already): Sereth, a new Amazon, had 4 points in Fire Arrow and only their javelins, the Short Battle Bow found
        // too much for their Strength and Dexterity, and swung a javelin at Carvers for nothing at level 5 (run3729 19:49,
        // 20 December 2026). For every build whose attack asks a weapon type (a bow, javelins, a claw).
        var wanted = (_rules as GearEvaluator)?.WeaponsWanted(player) ?? [];
        bool Fits(Item i) => _rules.SlotOf(i) == GearSlot.Weapon && i.TypeCode is { } type && wanted.Any(t => _data.IsItemType(type, t));
        var weaponWanted = (_rules as GearEvaluator)?.HasWantedWeapon(player, _reader.ReadInventory().Items) == false;
        // A mercenary with nothing in their hands: Ysmira's, hired in Lut Gholein for 402 gold, went through the Sewers with no spear, as only the
        // look over the shops from 10,000 gold on buys for them, and the character was driven out five times in ten minutes
        // (run3983 08:25:23-08:37:19, 24 December 2026).
        var unarmed = UnarmedMercenary();
        if (empty.Count == 0 && !weaponWanted && unarmed is null)
            return false;
        await _roles.Bus.InvokeAsync(new BringGoldWithinReach(5000), cancellationToken).ConfigureAwait(false);
        var smith = ShopService.SmithIn(_roles.Town);
        // Not to the smith while all the gold the character has is below the least the wanted goods cost there last time (the
        // table's price of a base is its least; a shop's prices only rise with the difficulty): a Druid of level 3 with 26 gold
        // went to Charsi each visit, 3.4 s, to read a Sash at 64 or more (run3846 07:45:44-48, 22 December 2026).
        if (_cheapest.TryGetValue(smith, out var least) && _shops.Purse() < least)
        {
            LogTooPoor(_logger, smith, _shops.Purse(), least);
            return false;
        }

        if (!await _shops.OpenTradeAsync(smith, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not open {smith}'s shop to buy gear.");
            return false;
        }

        var bought = false;
        try
        {
            await _shops.On(ui).ShownAsync("TownChores.BuyMissingGear", cancellationToken).ConfigureAwait(false);
            // (The goods come page by page: read until they stop coming, VendorPanel.AllGoodsAsync.)
            var goods = await _shops.AllGoodsAsync(ui, cancellationToken).ConfigureAwait(false);
            if (_wearer.Mover is { } room)
                await room.ReserveInBagAsync(ui, cancellationToken).ConfigureAwait(false);
            if (weaponWanted)
            {
                // (The best the character can wear of the types wanted, within what a plain one costs them: the purse's share.)
                var weapons = goods.Where(g => Fits(g) && _rules.CanWear(player, g))
                    .OrderByDescending(g => _rules.Score(g, player.Class) ?? 0).Take(4).ToList();
                if (weapons.Count == 0)
                    // (What they do sell: Charsi has 2 to 3 javelins by weapons.txt, and Sereth found none in Nightmare; run4170 13:30:54, 26 December 2026.)
                    Log(_logger, $"{smith} sells no {string.Join(" or ", wanted)} the character can wear for their attack. Their weapons: "
                                 + string.Join(", ", goods.Where(g => _rules.SlotOf(g) == GearSlot.Weapon).Select(g => $"{g.Class} ({g.TypeCode}{(_rules.CanWear(player, g) ? "" : ", not wearable")})")) + $"; {goods.Count} goods in all.");
                foreach (var one in weapons)
                {
                    if (!await RoomForAsync(ui, one, cancellationToken).ConfigureAwait(false) || !await _shops.BuyThisAsync(ui, one, Math.Max(1000, BaseHunter.ShopBudget(_shops.Purse())), cancellationToken: cancellationToken).ConfigureAwait(false))
                        continue;
                    Log(_logger, $"Bought a {one.Class} from {smith}: the weapon their attack is cast with.");
                    bought = true;
                    break;
                }
            }

            var arms = unarmed is null ? [] : WeaponsFor(unarmed, goods);
            if (unarmed is not null && arms.Count == 0)
                Log(_logger, $"{smith} sells no weapon their mercenary can use.");
            foreach (var one in arms)
            {
                if (!await RoomForAsync(ui, one, cancellationToken).ConfigureAwait(false) || !await _shops.BuyThisAsync(ui, one, Math.Max(1000, BaseHunter.ShopBudget(_shops.Purse())), cancellationToken: cancellationToken).ConfigureAwait(false))
                    continue;
                _boughtForMercenary.Add(one.Class);
                Log(_logger, $"Bought a {one.Class} from {smith} for the mercenary, who has no weapon.");
                bought = true;
                break;
            }

            // The least the goods wanted here cost, for the next visit's purse.
            var wantedGoods = goods.Where(g => arms.Contains(g) || _rules.CanWear(player, g) && (weaponWanted && Fits(g) || empty.Contains(_rules.SlotOf(g))))
                .Select(g => g.Info?.Cost ?? 0).Where(c => c > 0).ToList();
            if (wantedGoods.Count > 0)
                _cheapest[smith] = wantedGoods.Min();
            foreach (var slot in empty)
            {
                var best = goods.Where(g => _rules.SlotOf(g) == slot && _rules.CanWear(player, g))
                    .OrderByDescending(g => _rules.Score(g, player.Class) ?? 0).Take(4).ToList();
                if (best.Count == 0)
                {
                    Log(_logger, $"{smith} sells nothing the character can wear for the empty {slot} slot.");
                    continue;
                }

                // (The best the character can afford: a plain one for an empty slot is cheap.)
                var atMost = Math.Max(5000, BaseHunter.ShopBudget(_shops.Purse()));
                foreach (var one in best)
                {
                    if (!await RoomForAsync(ui, one, cancellationToken).ConfigureAwait(false) || !await _shops.BuyThisAsync(ui, one, atMost, cancellationToken: cancellationToken).ConfigureAwait(false))
                        continue;
                    bought = true;
                    break;
                }
            }
        }
        finally
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (bought)
            _roles.Proof.Proof("gear bought");
        return bought;
    }

    /// <summary>The sale in the open shop of the potions in the way of what the character goes without (null: none is sold for room).</summary>
    public LootSale? Loot { get; init; }

    // Room in the bag for what the character or the mercenary goes without: the fewest potions in its way sold, which the next visit buys again.
    // (Charsi had javelins, and an Amazon whose every skill asks one had two cells free: "sells no jave the character can wear", and out to the
    // Tower with a sword; run4154 08:38:13, 26 December 2026.)
    private async Task<bool> RoomForAsync(GameUi ui, Item item, CancellationToken cancellationToken)
    {
        var (width, height) = ItemGrid.SizeOf(item);
        if (InventoryRoom.Fits(Carried(), width, height))
            return true;
        if (Loot is { } sale && InventoryRoom.PotionsInTheWay(Carried(), width, height) is { Count: > 0 } potions)
        {
            Log(_logger, $"No room in the bag for the {WantedGuard.NameOf(item)}: {potions.Count} potions sold for it.");
            await sale.SellInOpenShopAsync(ui, potions, evenPotions: true, cancellationToken).ConfigureAwait(false);
        }

        if (InventoryRoom.Fits(Carried(), width, height))
            return true;
        _roles.Proof.Failure($"No room in the bag for the {WantedGuard.NameOf(item)}, though nothing is worn in its place.");
        return false;
    }

    // Their mercenary, alive and with no weapon worn, and none in the bag for them; null otherwise.
    private Monster? UnarmedMercenary() =>
        _rules is GearEvaluator gear && _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0) is { } mercenary
        && gear.IsUnarmed(mercenary, _reader.ReadInventory().Items) && WeaponsFor(mercenary, Carried()).Count == 0 ? mercenary : null;

    // The weapons among them the mercenary can use, the best first; not of a kind bought for them before (they are without it still: refused).
    private List<Item> WeaponsFor(Monster mercenary, IEnumerable<Item> items) =>
        _rules is not GearEvaluator gear ? [] : [.. gear.WeaponsFor(mercenary, items).Where(i => !_boughtForMercenary.Contains(i.Class))];

    // The kinds bought for an unarmed mercenary (the process's).
    private readonly HashSet<ItemId> _boughtForMercenary = [];

    /// <summary>
    /// For those whose attack swings the weapon: the best the potion seller (sceptres, staves) or the smith has that is worth enough more than
    /// theirs. Looked for once a level, and again once their gold reaches what one worth having cost. True when one was bought.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (Aldren swung their first Short Sword, 2 to 7, at nine Skeleton Archers with 800 gold in their purse, run3941
    // 19:07-19:09, 23 December 2026: a Scepter, 6 to 11, asks the 25 Strength they start with.)
    internal async Task<bool> BuyBetterWeaponAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var player = _roles.Player.Player();
        var purse = _shops.Purse();
        if (purse < WeaponLookFrom || (_weaponsSeenAt == player.Level && purse < _weaponGold) || _rules is not GearEvaluator gear || gear.NeedsOf(player).WeaponDamageLife <= 0)
            return false;
        (_weaponsSeenAt, _weaponGold) = (player.Level, int.MaxValue);
        await _roles.Bus.InvokeAsync(new BringGoldWithinReach(5000), cancellationToken).ConfigureAwait(false);
        // (The smith's looked over first, where the loot was just sold, and the potion seller's after, where the potions are bought next: the
        // other way round the character walked to Charsi, Akara, Charsi and Akara, some seven seconds each, run3945 19:43:30-19:43:58, 23
        // December 2026. Back to the smith only when theirs was the better one.)
        var (smith, seller) = (ShopService.SmithIn(_roles.Town), ShopService.PotionVendor(_roles.Town));
        if (smith == seller)
            return (await WeaponsAtAsync(ui, gear, player, smith, purse, atLeast: 0, cancellationToken).ConfigureAwait(false)).Bought;
        var (_, atSmith) = await WeaponsAtAsync(ui, gear, player, smith, purse, atLeast: null, cancellationToken).ConfigureAwait(false);
        var (bought, atSeller) = await WeaponsAtAsync(ui, gear, player, seller, purse, atLeast: atSmith, cancellationToken).ConfigureAwait(false);
        if (!bought && atSmith > 0)
            (bought, _) = await WeaponsAtAsync(ui, gear, player, smith, purse, atLeast: 0, cancellationToken).ConfigureAwait(false);
        // (The smith's too dear after all, and the seller's the lesser one: that one then.)
        if (!bought && atSmith > atSeller && atSeller > 0)
            (bought, _) = await WeaponsAtAsync(ui, gear, player, seller, purse, atLeast: 0, cancellationToken).ConfigureAwait(false);
        return bought;
    }

    // The vendor's weapons worth buying, the best first: bought when worth at least so much (null: only looked at). With the worth of the best.
    private async Task<(bool Bought, double Best)> WeaponsAtAsync(GameUi ui, GearEvaluator gear, MainPlayer player, MonsterId vendor, int purse, double? atLeast,
        CancellationToken cancellationToken)
    {
        if (!await _shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not open {vendor}'s shop to look for a better weapon.");
            return (false, 0);
        }

        try
        {
            await _shops.On(ui).ShownAsync("TownChores.BuyBetterWeapon", cancellationToken).ConfigureAwait(false);
            var goods = await _shops.AllGoodsAsync(ui, cancellationToken).ConfigureAwait(false);
            if (_wearer.Mover is { } room)
                await room.ReserveInBagAsync(ui, cancellationToken).ConfigureAwait(false);
            var worn = Equipped();
            var weapons = goods.Where(g => InventoryRoom.Fits(Carried(), g.Info?.InventoryWidth ?? 1, g.Info?.InventoryHeight ?? 1))
                .Select(g => (Item: g, Gain: gear.WeaponGain(player, g, worn) ?? 0)).Where(g => g.Gain >= WeaponGainWorth)
                .OrderByDescending(g => g.Gain).Take(4).ToList();
            if (weapons.Count == 0)
            {
                Log(_logger, $"{vendor} sells no weapon clearly better than theirs that the character can wield.");
                return (false, 0);
            }

            foreach (var (one, gain) in weapons.Where(w => w.Gain >= atLeast))
            {
                // (Three quarters of the purse: the belt's potions are paid out of the rest.)
                if (!await _shops.BuyThisAsync(ui, one, Math.Min(25_000, _shops.Purse() * 3 / 4), cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    // (Its table price is the least it costs: looked for again from the gold that pays it.)
                    _weaponGold = Math.Min(_weaponGold, Math.Max(purse + 1, (one.Info?.Cost ?? 0) * 4 / 3));
                    continue;
                }

                Log(_logger, $"Bought a {one.Class} from {vendor}: a better weapon for their attack, worth {gain:P0} of their life.");
                _roles.Proof.Proof("a better weapon bought");
                return (true, gain);
            }

            return (false, weapons[0].Gain);
        }
        finally
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The ammunition their bow shoots: a stack bought from the town's smith while the character carries no spare (WeaponSkills
    /// .AmmunitionToBuy), and a carried quiver put in their other hand when the character wears none or theirs runs low. True when one was
    /// bought or worn.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> SeeToAmmunitionAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var changed = false;
        // (No purse threshold: a bow without arrows shoots nothing. Sereth bought their first bow at 20:11 with some 400 gold
        // left and was refused arrows below 500, so the character swung their bow at Fallen for nothing (run3731, 20 December 2026). A
        // stack costs a few gold; gold out of the stash first, as for the gear.)
        var items = _reader.ReadInventory().Items;
        if ((WeaponSkills.AmmunitionToBuy(_data, items)
             ?? WeaponSkills.AmmunitionForOwned(_data, (_rules as GearEvaluator)?.WeaponsWanted(_roles.Player.Player()) ?? [], items)) is { } ammunition)
        {
            await _roles.Bus.InvokeAsync(new BringGoldWithinReach(500), cancellationToken).ConfigureAwait(false);
            var smith = ShopService.SmithIn(_roles.Town);
            var what = ammunition == ItemId.Bolts ? "bolts for their crossbow" : "arrows for their bow";
            if (!await _shops.OpenTradeAsync(smith, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                _roles.Proof.Failure($"Could not open {smith}'s shop for {what}.");
            }
            else
            {
                try
                {
                    await _shops.On(ui).ShownAsync("TownChores.SeeToAmmunition", cancellationToken).ConfigureAwait(false);
                    // Room for the quiver first: their bag laid out for it. (Twelve cells free but no hole of two by three,
                    // the shop took nothing and the character left without bolts, run3751 00:04:22, 21 December 2026.)
                    if (_data.Items.Find(ammunition) is { } info && _wearer.Mover is { } mover
                        && InventoryPanel.FreePlace([.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory)], info.InventoryWidth, info.InventoryHeight) is null)
                        await mover.RoomInBagAsync(ui, info.InventoryWidth, info.InventoryHeight, cancellationToken).ConfigureAwait(false);
                    changed = await _shops.BuyAsync(ui, ammunition, 1, cancellationToken: cancellationToken).ConfigureAwait(false) > 0;
                    Log(_logger, changed ? $"A quiver of {what} bought from {smith}." : $"{smith} sold them no {what}: {_shops.Purse()} gold on them, {(_reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Vendor && i.Class == ammunition) ? "listed" : "none in the shop")}.");
                }
                finally
                {
                    await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                }
            }
        }

        if (WeaponSkills.AmmunitionToWear(_data, _reader.ReadInventory().Items) is { } quiver && await _wearer.WearAsync(ui, quiver, GearSlot.Shield, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _weapons.Forget();
            changed = true;
        }

        return changed;
    }

    private IReadOnlyList<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "Not to {Smith} for gear: {Purse:N0} gold, and what is wanted there costs {Least:N0} or more.")]
    private static partial void LogTooPoor(ILogger logger, MonsterId smith, int purse, int least);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
