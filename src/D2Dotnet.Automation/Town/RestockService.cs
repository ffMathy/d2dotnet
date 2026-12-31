using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's Shop.cs purchases (BuyPotions with its tabs and the Trade row's
// fallback, BuyScrolls, BuyKeysAtKeyVendor and BuyKeys) and the cube's rejuvenations (CubeRejuvenations), moved verbatim
// with their comments. What to buy is the IRestockPlan's; the shop is the ShopService's; the cube the HoradricCube's.
// Departures: the waits are the game clock's (the same clock the bot's Clock.Sleep was), the log lines go through
// [LoggerMessage] in the same words.

/// <summary>The town's purchases: the belt filled, spares, tomes and scrolls, keys, antidotes, thawings, rejuvenations.</summary>
public sealed partial class RestockService
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly ShopService _shops;
    private readonly IRestockPlan _plan;
    private readonly ITransmuter _cube;
    private readonly Wolverine.IMessageBus _bus;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The purchases of <paramref name="plan"/> through <paramref name="shops"/>.</summary>
    /// <param name="reader">The inventory, the goods, the belt.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="shops">The shops opened and the buys.</param>
    /// <param name="plan">What to buy.</param>
    /// <param name="cube">The Horadric Cube, for the rejuvenations.</param>
    /// <param name="bus">The commands' bus: the stash's gems taken out for the rejuvenations.</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="logger">The log lines.</param>
    public RestockService(GameReader reader, IGameClock clock, ShopService shops, IRestockPlan plan, ITransmuter cube, Wolverine.IMessageBus bus,
        TownServiceRoles roles, ILogger<RestockService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(cube);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _shops, _plan, _cube, _bus, _roles) = (reader, clock, shops, plan, cube, bus, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What to buy.</summary>
    public IRestockPlan Plan => _plan;

    // A tome's scrolls when full (misc.txt: maxstack 20).
    private const int TomeSize = 20;

    // Which of the potions against poison and cold the potion sellers were seen without in this game (their goods stay as they are).
    // The potions each seller had none of, in this game (its goods are new in the next: ForgetGame).
    private (uint Game, HashSet<(MonsterId Vendor, ItemId Potion)> Of) _without = (0, []);

    /// <summary>Forgets which sellers had no antidotes or thawing potions: a new game restocks them, though offline its seed stays the same.</summary>
    public void ForgetGame() => _without = (0, []);

    // The scrolls in the Tome of Identify (0 without one).
    private int IdentifyScrolls() =>
        Carried().FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify)?.GetStat(StatId.Quantity) ?? 0;

    /// <summary>
    /// In town, fills the belt at the potion seller: healing potions in the first columns, mana potions in the last,
    /// while the gold lasts; tomes and scrolls where they are sold. Bought potions that the belt has no room for go to
    /// the inventory.
    /// </summary>
    internal async Task BuyPotionsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        // (Gold farming: the belt filled with the cheapest potions below; first the scrolls for the tomes, a way to town,
        // and keys for locked chests.)
        if (_roles.Field.NoPotions)
        {
            if ((TownPortalsForTheHunt() > 0 || KeysShort() || IdentifyScrolls() < 5) && await _shops.OpenPotionShopAsync(ui, ShopService.PotionVendor(_roles.Town), cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    if (TownPortalsForTheHunt() is > 0 and var portals)
                        await _shops.BuyFillAsync(ui, ItemId.ScrollOfTownPortal, TomeSize - _roles.Carried.TownPortals(), portals, cancellationToken).ConfigureAwait(false);
                    // Identify scrolls too: without them the tome ran empty, nothing found was identified, and nothing
                    // was sold (129 "Could not identify Amulet" in a night of farming).
                    if (Carried().FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify) is { } idTome && (idTome.GetStat(StatId.Quantity) ?? 0) < 10)
                        await _shops.BuyAsync(ui, ItemId.ScrollOfIdentify, 10 - (idTome.GetStat(StatId.Quantity) ?? 0), cancellationToken: cancellationToken).ConfigureAwait(false);
                    await BuyKeysAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                }
            }

            // (Lut Gholein's potion seller sells no identify scrolls: Drognan does. Without this the tome stayed empty.)
            if (ShopService.ScrollVendor(_roles.Town) != ShopService.PotionVendor(_roles.Town) && IdentifyScrolls() < 5)
                await BuyScrollsAsync(ui, ShopService.ScrollVendor(_roles.Town), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // (Where a visit's time goes, logged when over half a second: "buying potions and scrolls" stood 1.8 s for one potion
        // bought in 0.7 s, with 0.6 s of it in waits, 18 December 2026.)
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var phases = new List<string>();
        var total = 0L;
        void Phase(string what)
        {
            total += watch.ElapsedMilliseconds;
            phases.Add($"{what} {watch.ElapsedMilliseconds} ms");
            watch.Restart();
        }

        await BuyFromAnotherAsync(ui, cancellationToken).ConfigureAwait(false);
        await MakeRoomForSparesAsync(cancellationToken).ConfigureAwait(false);
        var (room, spare) = _plan.PotionsWanted();
        var tomes = !_roles.Carried.HasItem(ItemId.TomeOfIdentify) || !_roles.Carried.HasItem(ItemId.TomeOfTownPortal);
        // (Antidotes missing count too, with the gold for them.)
        // (Where they are sold: Ormus was gone to for antidotes at the end of every visit, 8 s, and has none, 2026-12-14, 22:59:53.)
        var seller = ShopService.PotionVendor(_roles.Town);
        // (With the room the purchase below asks for: without it Lysander was walked to for "antidotes" twice in a row and
        // nothing bought, their bag 5 cells from full, run3744 23:18:59-23:19:03, 20 December 2026.)
        var antidotesMissing = Carried().Count(i => i.IsAntidotePotion) is var antidotesHad && antidotesHad < _plan.Antidotes() && _shops.Purse() >= 500
                               && !_without.Of.Contains((seller, ItemId.AntidotePotion)) && SpecialPotionsFitting(_plan.Antidotes(), antidotesHad) > 0;
        var thawingMissing = Carried().Count(i => i.IsThawingPotion) is var thawingsHad && thawingsHad < _plan.Thawings() && _shops.Purse() >= 500
                             && !_without.Of.Contains((seller, ItemId.ThawingPotion)) && SpecialPotionsFitting(_plan.Thawings(), thawingsHad) > 0;
        // (Mana potions missing count too: a belt full of healing potions picked up, the mana columns too, and the
        // spare healing ones carried skipped the shop with no mana potion at all; out of mana in a fight, again and again
        // in Act 5.)
        var caster = _plan.UsesMana(_roles.Player.Player().Class);
        // What the belt lacks of the kinds a shop sells: its rejuvenation slots are filled from the cube, never here.
        // (Two empty rejuvenation slots sent them back to Jamella for "2 potions for the belt" and nothing bought, 4 s, run2736 05:47:09.)
        var beltNeeds = BeltNeeds.Of(_reader.ReadInventory().Belt, _plan.BeltLayout());
        room = new[] { PotionType.Healing, PotionType.Mana }
            .Sum(t => Math.Max(0, beltNeeds.GetValueOrDefault(t) - Carried().Count(i => InventoryRoom.FitsColumn(i, t))));
        KeepRoomForTheCube();
        // (With cells for them, as the purchase below asks: the bag full, "0 potions for the belt, 0 spare, mana" had Ysmira walk to Ormus for
        // nothing, 3.7 s; run3993 10:47:25, 24 December 2026, and 8 more times in three days.)
        var manaMissing = _plan.ManaMissing() && (room > 0 || SpareManaToBuy() > 0);
        var cubeShort = _plan.WantsCubeRejuvenation() && CubePotionsWanted() is var each
                        && (ForTheCube(PotionType.Healing).Count < each || ForTheCube(PotionType.Mana).Count < each);
        var keysShort = KeysShort();
        // (A tome nearly empty is a reason to go by itself: in town for scrolls alone, to wake the Ancients anew with, the belt full, nothing was asked
        // of Malah and they were back at the altar with one; run4258 14:14:07, 27 December 2026.)
        var scrollsShort = !tomes && _roles.Carried.TownPortals() < GoneForBelow(PortalAlong?.Invoke() == true) && ShopService.ScrollVendor(_roles.Town) == seller;
        // Farming gold fills the belt and buys nothing beside it (below), so nothing beside it is a reason to go. (Osmund was sent to
        // Lysander and Akara twice at each town stop for "2 spare, potions for the cube's rejuvenation" and bought none, up to 5 s each time;
        // run3907 10:05:53-10:05:57, 10:16:01-10:16:06, 23 December 2026.)
        if (_roles.Field.NoPotions)
            (spare, tomes, antidotesMissing, thawingMissing, cubeShort, keysShort, scrollsShort) = (0, false, false, false, false, false, false);
        // (Hell's shops have nothing below a Super Healing Potion at 450: twelve of them and the scrolls took all but a few hundred of the 6,709 gold two rounds of a hunt had
        // brought in; run4552 23:36:45 and 23:41:41, 30 December 2026.)
        if (_roles.Field.NoPotions && TooDearForAHunt(_roles.Act.KnownAct?.Difficulty ?? Difficulty.Normal, id => _reader.Database.Items.Find(id)?.Cost ?? 0))
            room = 0;
        if ((room + spare <= 0 && !manaMissing && !tomes && !antidotesMissing && !thawingMissing && !cubeShort && !keysShort && !scrollsShort)
            || _shops.Purse() < 50 || _roles.Player.Player().Area != _roles.Town)
            return;
        Phase("deciding");
        var vendor = seller;
        // (What the character goes for: opened at the end of a visit for nothing the character then bought, 10 s, 2026-12-14, 22:40:06.)
        Log(_logger, $"To {vendor} for: {room} potions for the belt, {spare} spare{(manaMissing ? ", mana" : "")}{(tomes ? ", a tome" : "")}{(antidotesMissing ? ", antidotes" : "")}{(thawingMissing ? ", thawing potions" : "")}"
                     + $"{(cubeShort ? ", potions for the cube's rejuvenation" : "")}{(keysShort ? ", keys" : "")}{(scrollsShort ? ", town portal scrolls" : "")}.");
        // (Who opened the shop closes it: the one the character has just sold in stays open for the look over its goods that comes next.
        // Closed here, it was opened again at once, 3 s, 2026-12-14, 22:25:07.)
        var foundOpen = _shops.IsOpen();
        if (!await _shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not open {vendor}'s shop.");
            return;
        }

        Phase("walking to the vendor and opening the shop");
        try
        {
            // (Every tab's goods are in memory once the shop is open: VendorPanel.AllGoodsAsync. Three tabs were shown here at
            // 400 ms each when no potions were read, a gamble menu taken for trade.)
            var goods = await _shops.AllGoodsAsync(ui, cancellationToken).ConfigureAwait(false);
            // No potions at all: the row picked as Trade was Gamble, whose goods are never potions (nothing was bought in
            // Act 4 for an hour, Jamella's menu having no Talk row). The row beside it.
            if (!goods.Any(g => g.IsPotion))
            {
                // (No pause after it: the close waits for the menu's and the shop's flags to go down.)
                await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                if (await _shops.ChooseOptionByKeysAsync(vendor, _shops.IsOpen, settle: 1.5, option: VendorPanel.OtherTradeOption(vendor), cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    await _shops.On(ui).ShownAsync("Shop.BuyPotions", cancellationToken).ConfigureAwait(false);
                    goods = await _shops.AllGoodsAsync(ui, cancellationToken).ConfigureAwait(false);
                    Log(_logger, goods.Any(g => g.IsPotion) ? $"{vendor}'s Trade is the menu's row {VendorPanel.OtherTradeOption(vendor) + 1}." : $"{vendor}'s row {VendorPanel.OtherTradeOption(vendor) + 1} shows no potions either.");
                }
            }

            if (!goods.Any(g => g.IsPotion))
                Log(_logger, $"{vendor}'s goods show no potion: {goods.Count} items on pages {string.Join(", ", goods.Select(g => g.Page).Distinct().Order())}"
                             + $" ({string.Join(", ", goods.Take(12).Select(g => g.Class))}); room {room}, spare {spare}.");
            else
                _without.Of.UnionWith(new[] { ItemId.AntidotePotion, ItemId.ThawingPotion }.Where(p => goods.TrueForAll(g => g.Class != p)).Select(p => (vendor, p)));
            // The strongest kind whose potions for this visit cost at most a third of their gold, by the game's prices: those that are
            // missing, not a whole belt of them.
            // (Priced as a whole belt and all spares against a fifth, the three potions missing between two rounds with Diablo were
            // Light ones, 9 life a second against the 60 to 150 their lightning takes, with 5,977 gold and Greater ones at 250;
            // run3879 22:24:02, 22 December 2026.)
            // (A tenth bought Minor Healing Potions, 6 a second, for a belt emptied on the way to Radament: sixteen Light ones
            // at 75 gold asked for 12,000 gold and the character had some 9,000; driven out at 47 % life with "the best the character can drink
            // heals 6 a second", run3738 22:25-22:26, 20 December 2026. A third still keeps a whole belt of Hell's Greater potions, 4,000 a
            // visit, to a purse of 12,000.)
            // (Greater potions at every visit took 80,000 gold in a few hours. A fixed 20,000 gold before the best kind took
            // the second-best wherever a shop sells several, whatever they cost against their gold: Light potions at 75 gold
            // passed over with 15,000. Akara in Normal sells Minor ones only, misc.txt's AkaraMin.)
            var purse = _shops.Purse();
            var (quests, reduced) = (_reader.ReadQuests(), _reader.ReadMainPlayer()?.GetStat(StatId.ReducePrices) ?? 0);
            // (Each kind priced by its own count: what the belt lacks of it, and the spares for healing. Priced by both kinds' count
            // together, 16, a Light Mana Potion asked for 12,000 gold and Sereth, with 6,000, bought Minor ones, run3739 22:37.)
            // What fills the belt, column by column (a column begun with more of its kind, an empty one with the layout's
            // kind), less what the character carries for it: the whole belt, and nothing over for the inventory.
            var layout = _plan.BeltLayout();
            // (The belt as it is now: what the claims below put in it is not bought again.)
            int Lacking(PotionType type) => Math.Max(0, BeltNeeds.Of(_reader.ReadInventory().Belt, layout).GetValueOrDefault(type) - Carried().Count(i => InventoryRoom.FitsColumn(i, type)));
            ItemId Kind(PotionType type, ItemId none)
            {
                // (The mana spares too: six for the belt priced, twelve spare ones bought with them, 9,000 gold for all, and the mercenary stayed
                // dead for want of 8,113; run4001 13:01:56-13:02:05, 24 December 2026.)
                var bought = Lacking(type) + (type == PotionType.Healing ? spare : caster ? Math.Max(0, SpareManaToBuy()) : 0);
                var kinds = goods.Where(g => g.IsPotionOf(type)).GroupBy(g => g.Class).OrderBy(k => k.Key).ToList();
                if (kinds.Count == 0)
                    return none;
                // (Gold farming: the cheapest kind, minor potions cost a few gold.)
                if (_roles.Field.NoPotions)
                    return kinds[0].Key;
                // (No stronger mana potion than their pool has use for.)
                if (type == PotionType.Mana && _reader.ReadMainPlayer() is { } me && me.GetStat(StatId.MaxMana) is > 0 and var pool)
                    kinds = kinds.Take(1 + EnoughFor([.. kinds.Select(k => new PotionEffects(_reader.Database).Of(k.Key, me.Class)?.Amount ?? 0)], pool)).ToList();
                return kinds[StrongestFor([.. kinds.Select(k => _reader.Database.ShopPrices.Price(k.First(), vendor, quests, reduced))], bought, purse)].Key;
            }

            Phase("reading the goods");
            (_sparesForTheCube, _manaSparesForTheCube) = (0, 0);
            var healing = Kind(PotionType.Healing, ItemId.MinorHealingPotion);
            var mana = Kind(PotionType.Mana, ItemId.MinorManaPotion);
            // The belt first, then the tomes (a way back to town, identifying), then spares with what gold is left.
            // (A kind's columns with one click, when no column empty for another kind would be filled with it.)
            int Fills(PotionType type) => BeltFill.Slots(_reader.ReadInventory().Belt, layout, type);
            // An empty column for the other kind keeps the click from filling (it would take that column too): one potion of
            // the other kind first, bought alone, claims it. (Run 2786: 6 healing and 6 mana one by one, half a second each
            // by the game's pace, 10 to 19 s at Jamella; no click had ever filled.)
            // (Every empty column of the other kind: one potion claims only the first, the next stack on it until it is full.
            // With two mana columns empty, one mana potion left the second empty, no fill was made, and 13 potions were bought
            // one by one at the game's 700 ms each, 10.5 s at Lysander, run3738 22:25:35-46, 20 December 2026.)
            // (Each kind filled as soon as its columns are claimed for, the one that can be filled at once first: a kind filled leaves
            // no empty column, and the other needs no claims. Both kinds claimed for before either was filled: eight potions one by one,
            // 6.4 s at Jamella with Diablo waiting at 55 %, run3881 22:47:26, 22 December 2026.)
            foreach (var (kind, item, other, otherItem) in new[] { (PotionType.Healing, healing, PotionType.Mana, mana), (PotionType.Mana, mana, PotionType.Healing, healing) }
                         .OrderByDescending(k => Fills(k.Item1)).ToList())
            {
                for (var claims = 0; claims < 4 * _reader.ReadInventory().Belt.Rows
                                     && Fills(kind) == 0 && Lacking(kind) >= VendorPanel.FillFrom && Lacking(other) > 0; claims++)
                {
                    if (await _shops.BuyFillAsync(ui, otherItem, 0, 1, cancellationToken).ConfigureAwait(false) == 0)
                        break;
                }

                await _shops.BuyFillAsync(ui, item, Fills(kind), Lacking(kind), cancellationToken).ConfigureAwait(false);
            }

            Phase("the belt");
            if (_roles.Field.NoPotions)
                return;
            foreach (var tome in new[] { ItemId.TomeOfTownPortal, ItemId.TomeOfIdentify })
            {
                if (!_roles.Carried.HasItem(tome) && InventoryRoom.FreeCellsOf(Carried()) >= 4)
                    await _shops.BuyAsync(ui, tome, 1, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // No gold for the tome yet: one scroll, for one way home. (Osmund had none for the first hour, and walked every way back;
            // the first scroll found took them out of the Underground Passage in 5 s, run3899 08:13:46, 23 December 2026.)
            if (!_roles.Carried.HasItem(ItemId.TomeOfTownPortal) && _roles.Carried.TownPortals() == 0 && InventoryRoom.FreeCellsOf(Carried()) >= 1)
                await _shops.BuyAsync(ui, ItemId.ScrollOfTownPortal, 1, cancellationToken: cancellationToken).ConfigureAwait(false);

            // Scrolls for the tomes (bought scrolls go into the tome): town portals to get home, identifying.
            if (_roles.Carried.HasItem(ItemId.TomeOfTownPortal) && TownPortalsShort())
                await _shops.BuyFillAsync(ui, ItemId.ScrollOfTownPortal, TomeSize - _roles.Carried.TownPortals(), TownPortalsWanted(), cancellationToken).ConfigureAwait(false);
            if (Carried().FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify) is { } idTome && (idTome.GetStat(StatId.Quantity) ?? 0) < 5)
                await _shops.BuyFillAsync(ui, ItemId.ScrollOfIdentify, TomeSize - (idTome.GetStat(StatId.Quantity) ?? 0), 5 - (idTome.GetStat(StatId.Quantity) ?? 0), cancellationToken).ConfigureAwait(false);

            Phase("tomes and scrolls");
            // Antidotes against poison (Andariel's, the spiders' and the Venom Lords'), more while a poisoning boss is ahead (Andariel, Radament:
            // their blows and their skeletons' poison), and thawing potions while Duriel is: their Holy Freeze and cold blows, half of it resisted.
            async Task BuySpecialAsync(ItemId kind, int planned, int had)
            {
                if (goods.Any(g => g.Class == kind) && _shops.Purse() >= 500 && SpecialPotionsFitting(planned, had) is > 0 and var fitting)
                    await _shops.BuyAsync(ui, kind, fitting, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // (Those a boss ahead asks for before the spares, which took the last cells of the bag: four visits in a row on the way back to Andariel
            // bought no antidote, and each was driven home by the poison; run4193 23:16:56-23:20:37, 26 December 2026.)
            if (_plan.Antidotes() > ForLoot)
                await BuySpecialAsync(ItemId.AntidotePotion, _plan.Antidotes(), Carried().Count(i => i.IsAntidotePotion)).ConfigureAwait(false);
            if (_plan.Thawings() > ForLoot)
                await BuySpecialAsync(ItemId.ThawingPotion, _plan.Thawings(), Carried().Count(i => i.IsThawingPotion)).ConfigureAwait(false);
            async Task BuySpareMana()
            {
                if (caster && SpareManaToBuy() is > 0 and var spares)
                    await _shops.BuyAsync(ui, mana, spares, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // (A small pool's mana before the healing spares: what the gold buys last is what a new character goes without. Eight healing
            // potions and one of mana for 393 gold, and the next fight fought at 1 % mana, run3899 08:09:13, 23 December 2026.)
            var manaFirst = _plan.MinimumSpareMana > 0;
            if (manaFirst)
                await BuySpareMana().ConfigureAwait(false);
            KeepRoomForTheCube();
            var spares = _sparesForTheCube == 0 ? spare : Math.Clamp(_plan.SpareHealing - _sparesForTheCube - Carried().Count(i => i.IsHealingPotion), 0, spare);
            await _shops.BuyAsync(ui, healing, Math.Min(spares, InventoryRoom.FreeCellsOf(Carried())), cancellationToken: cancellationToken).ConfigureAwait(false);
            await BuyKeysAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
            await BuySpecialAsync(ItemId.AntidotePotion, _plan.Antidotes(), Carried().Count(i => i.IsAntidotePotion)).ConfigureAwait(false);
            await BuySpecialAsync(ItemId.ThawingPotion, _plan.Thawings(), Carried().Count(i => i.IsThawingPotion)).ConfigureAwait(false);
            // (For who goes on foot; no reason to walk to the shop by itself: every act's sells it, and the character is there at nearly every visit.)
            if (OnFoot?.Invoke() == true)
                await BuySpecialAsync(ItemId.StaminaPotion, StaminaPotions, Carried().Count(i => i.IsStaminaPotion)).ConfigureAwait(false);
            if (!manaFirst)
                await BuySpareMana().ConfigureAwait(false);

            // For a rejuvenation from the cube (none is sold): 3 healing and 3 mana potions in the inventory beyond what
            // the belt takes and the spares of the trip, the cheapest sold. (After the spares: bought before them, the cube's nine
            // counted as the eight spares, none of those was bought, and the cube took them all. Thornwyn, a Druid, went into the
            // Maggot Lair with the belt's six mana potions and was out of mana in three and a half minutes, run3858
            // 17:08:58-17:12:02, 22 December 2026.)
            if (_plan.WantsCubeRejuvenation())
            {
                // (The mana spares there was no room for are not waited for: the three bought for the cube counted as them, and none was made;
                // run4023 20:01:50 and 20:08:49, 24 December 2026.)
                _manaSparesForTheCube = Math.Max(_manaSparesForTheCube, _plan.SpareMana - Carried().Count(i => i.IsManaPotion));
                var cheapHealing = goods.Where(g => g.IsPotionOf(PotionType.Healing)).Select(g => g.Class).DefaultIfEmpty(healing).Min();
                var cheapMana = goods.Where(g => g.IsPotionOf(PotionType.Mana)).Select(g => g.Class).DefaultIfEmpty(mana).Min();
                // (For as many as there are gems and cells for: what is left over would lie in the inventory.)
                var wantedEach = CubePotionsWanted();
                // (A cell kept for each rejuvenation's gem, taken from the stash after: the mana potions bought last took every
                // cell left, "No room to take the Normal ChippedDiamond from the stash", no rejuvenation made, and the nine
                // Minor Mana Potions went into their belt and were drunk in the Chaos Sanctuary; run3819 21:31-21:34, 21
                // December 2026.)
                var gemCells = wantedEach / 3;
                var healingShort = Math.Max(0, wantedEach - ForTheCube(PotionType.Healing).Count);
                var manaShort = Math.Max(0, wantedEach - ForTheCube(PotionType.Mana).Count);
                await _shops.BuyAsync(ui, cheapHealing, HealingForTheCube(InventoryRoom.FreeCellsOf(Carried()) - gemCells, healingShort, manaShort), cancellationToken: cancellationToken).ConfigureAwait(false);
                await _shops.BuyAsync(ui, cheapMana, Math.Min(InventoryRoom.FreeCellsOf(Carried()) - gemCells, Math.Max(0, wantedEach - ForTheCube(PotionType.Mana).Count)), cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            Phase("spares, keys and the cube's");
        }
        finally
        {
            if (!foundOpen)
                await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            Phase("closing");
            if (total > 500)
                Log(_logger, $"Potions at {vendor} took {total} ms: {string.Join(", ", phases)}.");
        }

        if (ShopService.ScrollVendor(_roles.Town) != vendor)
            await BuyScrollsAsync(ui, ShopService.ScrollVendor(_roles.Town), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How many healing potions are bought for the cube: those short, with cells left for the mana potions short.</summary>
    /// <param name="cells">The bag's free cells, less those for the gems.</param>
    /// <param name="healing">The healing potions short.</param>
    /// <param name="mana">The mana potions short.</param>
    // (Half the cells before, whatever was short of mana: two of three bought with room for four, and no rejuvenation for the round with
    // Diablo; run3930 16:31:18, 23 December 2026.)
    internal static int HealingForTheCube(int cells, int healing, int mana) => Math.Clamp(cells - mana, 0, healing);

    // How strong a mana potion the character has use for, of kinds giving them amounts from the weakest up: the first that gives their
    // pool and a quarter (what is empty when they drink, three quarters of it, and half as much again cast away while it works), else the
    // strongest. (Level 23, a pool of 93: fifteen Greater Mana Potions of 300 each at 500 gold gave 65 each in 65 s in the Chaos Sanctuary,
    // where plain ones hold 160 for 300 gold; 9,000 gold a trip, run3999 12:47:37-12:49:07, 24 December 2026.)
    internal static int EnoughFor(IReadOnlyList<double> amounts, double pool)
    {
        for (var i = 0; i < amounts.Count; i++)
        {
            if (amounts[i] >= 1.25 * pool)
                return i;
        }

        return Math.Max(0, amounts.Count - 1);
    }

    // Which of a shop's kinds of a potion, by their prices from the weakest to the strongest, is bought: the strongest of which so
    // many cost at most a third of the gold, else the weakest.
    internal static int StrongestFor(IReadOnlyList<int?> prices, int count, int gold)
    {
        for (var i = prices.Count - 1; i > 0; i--)
        {
            if (prices[i] is { } price && (long)price * Math.Max(1, count) <= gold / 3)
                return i;
        }

        return 0;
    }

    /// <summary>Whether a visit to a seller would bring mana potions: some are missing, and the belt's mana columns or the bag have a place for them.</summary>
    public bool HasRoomForMana() => _plan.ManaMissing()
        && (BeltNeeds.Of(_reader.ReadInventory().Belt, _plan.BeltLayout()).GetValueOrDefault(PotionType.Mana) > Carried().Count(i => InventoryRoom.FitsColumn(i, PotionType.Mana))
            || SpareManaToBuy() > 0);

    // Spares of mana beside the belt only for a build that asks for them (the built-in ones while their mana is small:
    // ProfileRestockPlan.SmallPoolSpareMana); half the loot room at most.
    private int SpareManaToBuy()
    {
        var carried = Carried();
        var (mana, free) = (carried.Count(i => i.IsManaPotion), InventoryRoom.FreeCellsOf(carried));
        var room = Math.Max(free - ProfileRestockPlan.LootRoom / 2, Math.Min(_plan.MinimumSpareMana - _manaSparesForTheCube - mana, free - 2));
        // (What is still to be bought after them: the healing spares, and a rejuvenation's potions and gem.)
        var others = Math.Max(0, Math.Min(OneColumn, _plan.SpareHealing) - carried.Count(i => i.IsHealingPotion))
            + (_plan.WantsCubeRejuvenation() ? CubeRecipes.RejuvenationHealingPotions + CubeRecipes.RejuvenationManaPotions + 2 : 0);
        return ManaSpares(_plan.SpareMana - _manaSparesForTheCube - mana, room, mana, others);
    }

    // A belt column's worth of potions.
    private const int OneColumn = 4;

    /// <summary>
    /// The spare mana potions bought with so much room: a column's worth first, the rest only in what is left beside the healing spares and
    /// a rejuvenation from the cube.
    /// </summary>
    /// <param name="wanted">The mana spares still short.</param>
    /// <param name="room">The cells they may take.</param>
    /// <param name="carried">The mana potions in the bag.</param>
    /// <param name="others">The cells the other potions still to be bought need.</param>
    // (Ten mana spares took the bag, the cube the three healing ones there was room for: Ysmira met Duriel with eighteen mana potions and the
    // belt's three of healing, two of them given to the mercenary; one drunk in 45 s, and the game left at 17 % life with Duriel at 8 %;
    // run4021 19:50:12 and 19:51:06-19:51:52, 24 December 2026.)
    internal static int ManaSpares(int wanted, int room, int carried, int others) =>
        Math.Max(0, Math.Min(wanted, Math.Max(Math.Min(room, OneColumn - carried), room - others)));

    // How many of the antidotes or thawing potions planned are carried on any trip, and only when loot keeps its room; more are for a boss ahead.
    private const int ForLoot = 2;

    // What is carried of it, the belt's included.
    private int Had(Func<Item, bool> kind) => Carried().Count(kind) + _reader.ReadInventory().Belt.Items.Count(kind);

    // The potions against poison and cold, and stamina potions, that the town's potion seller never has and another of its people always does: Alkor in Kurast, where Ormus has none.
    // On a trip back to a fight only those a boss ahead asks for.
    private async Task BuyFromAnotherAsync(GameUi ui, CancellationToken cancellationToken)
    {
        var town = _roles.Town;
        if (_roles.Field.NoPotions || _roles.Player.Player().Area != town || _shops.Purse() < 500)
            return;
        var wanted = new[]
            {
                (Kind: ItemId.ThawingPotion, Planned: _plan.Thawings(), Had: Had(i => i.IsThawingPotion)),
                (Kind: ItemId.AntidotePotion, Planned: _plan.Antidotes(), Had: Had(i => i.IsAntidotePotion)),
                (Kind: ItemId.StaminaPotion, Planned: OnFoot?.Invoke() == true ? StaminaPotions : 0, Had: Had(i => i.IsStaminaPotion)),
            }
            .Where(w => SpecialPotionsFitting(w.Planned, w.Had) > 0 && (w.Planned > ForLoot || BackToTheFight?.Invoke() != true))
            .Select(w => (w.Kind, w.Planned, w.Had, Seller: AnotherSeller(_reader.Database.ShopSupply, town, w.Kind))).ToList();
        foreach (var at in wanted.Where(w => w.Seller is not null).GroupBy(w => w.Seller!.Value).Where(g => g.Any(w => WorthTheWalk(w.Planned, w.Had))).ToList())
        {
            Log(_logger, $"To {at.Key} for what {ShopService.PotionVendor(town)} never has: {string.Join(", ", at.Select(w => $"{w.Planned - w.Had} {w.Kind}"))}.");
            if (!await _shops.OpenTradeAsync(at.Key, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                _roles.Proof.Failure($"Could not open {at.Key}'s shop.");
                continue;
            }

            try
            {
                foreach (var (kind, planned, had, _) in at)
                    if (SpecialPotionsFitting(planned, had) is > 0 and var fitting)
                        await _shops.BuyAsync(ui, kind, fitting, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Whether a kind is worth the walk to a second seller: it has run out, or a boss ahead asks for more of it than any trip does and half of that or less is
    /// left. What else is short of is bought there too, then.
    /// </summary>
    // (11 s to Alkor and back for the second antidote and the second stamina potion, one of each in the bag: run4455 19:48:34-19:48:45, 29 December 2026.)
    // (17 s to Alkor and back for the fourth thawing potion, three in the bag and the High Council's fight under way: run4578 08:45:03-08:45:20, 31 December 2026.)
    internal static bool WorthTheWalk(int planned, int had) => had < planned && (had == 0 || planned > ForLoot && had * 2 <= planned);

    /// <summary>Who in the town always has <paramref name="kind"/> where the town's potion seller never does; null when that one has it, or nobody does.</summary>
    internal static MonsterId? AnotherSeller(ShopSupply supply, AreaId town, ItemId kind) =>
        TownNpcs.Of(town) is not { } here || supply.AlwaysHas(here.Potions, kind) ? null
        : here.Residents.Where(r => supply.AlwaysHas(r, kind)).Select(r => (MonsterId?)r).FirstOrDefault();

    /// <summary>Whether the character goes on foot, and runs out of stamina on a long way; null: they do not.</summary>
    public Func<bool>? OnFoot { get; init; }

    // Stamina potions carried: one gives all of it back, some three minutes of running, and town comes sooner than that.
    // (Two: the Spider Forest's mosquitoes take 500 to 600 of their stamina with one bite, monstats' El1 of mosquito1 to 4: 477 to 4 in 3 s, one drunk 20 s into the run, and none for the rest of it;
    // run4442 16:31:22-16:32:04, 29 December 2026.)
    internal const int StaminaPotions = 2;

    private int SpecialPotionsFitting(int planned, int had) => SpecialPotionsFitting(planned, had, InventoryRoom.FreeCellsOf(Carried()));

    /// <summary>
    /// How many antidotes, thawing or stamina potions the bag takes: all that are missing with four cells left free for loot; for a boss ahead, who asks for
    /// more than a trip's two, as many as there are cells.
    /// </summary>
    /// <param name="planned">How many are to be carried.</param>
    /// <param name="had">How many are.</param>
    /// <param name="cells">The bag's free cells.</param>
    internal static int SpecialPotionsFitting(int planned, int had, int cells) =>
        Math.Max(0, planned - had) is var missing && planned > ForLoot ? Math.Min(missing, cells) : cells >= 4 + missing ? missing : 0;

    // Each of healing and mana potions the cube's rejuvenations take (three a potion), for as many as there are gems and cells for.
    private int CubePotionsWanted()
    {
        var made = Math.Min(_plan.Rejuvenations - _plan.RejuvenationsCarried(), ProfileRestockPlan.RejuvenationGems(_reader.ReadInventory().Items, SocketBases).Count);
        // (The potions carried already that go into the cube: their cells count. Counted as taken, the three spare healing
        // potions bought first left 6 cells of 7, and no mana potion was bought for it, 18 December 2026.)
        var potions = ForTheCube(PotionType.Healing).Count + ForTheCube(PotionType.Mana).Count;
        return 3 * Math.Min(made, (InventoryRoom.FreeCellsOf(Carried()) + potions - 1) / 7);
    }

    // The potions of the kind the cube may take, the cheapest first: those carried beyond the spares of the trip.
    private List<Item> ForTheCube(PotionType kind) =>
        BeyondTheSpares(Carried(), kind, kind == PotionType.Healing ? _plan.SpareHealing - _sparesForTheCube : _plan.SpareMana - _manaSparesForTheCube);

    // The healing and mana spares this visit does without, so that the bag has room for a rejuvenation's potions and gem.
    private int _sparesForTheCube, _manaSparesForTheCube;

    /// <summary>
    /// Whether their town portal stands to go straight back through to the fight they came from: a round of seconds, where one rejuvenation
    /// is worth more than spares of mana (null: never).
    /// </summary>
    // (Diablo went from 100 to 46 % in the round with two rejuvenations; the visit after it had a gem for a full one, bought seven spare mana
    // potions into the bag's last cells and made none, and the next round took nothing; run3970 00:55:33-00:56:13, 24 December 2026.)
    public Func<bool>? BackToTheFight { get; init; }

    private void KeepRoomForTheCube()
    {
        (_sparesForTheCube, _manaSparesForTheCube) = (0, 0);
        if (!_plan.WantsCubeRejuvenation())
            return;
        var carried = Carried();
        var others = Math.Max(0, _plan.Thawings() - carried.Count(i => i.IsThawingPotion)) + Math.Max(0, _plan.Antidotes() - carried.Count(i => i.IsAntidotePotion));
        // (Bought first, the mana spares are those carried: no more of them come this visit.)
        var mana = carried.Count(i => i.IsManaPotion);
        var manaSpares = _plan.MinimumSpareMana > 0 ? Math.Min(_plan.SpareMana, mana) : _plan.SpareMana;
        (_sparesForTheCube, _manaSparesForTheCube) = SparesForTheCube((_plan.SpareHealing, carried.Count(i => i.IsHealingPotion)),
            (manaSpares, mana), InventoryRoom.FreeCellsOf(carried) - others, BackToTheFight?.Invoke() == true);
        _manaSparesForTheCube += _plan.SpareMana - manaSpares;
    }

    /// <summary>
    /// How many spares a trip does without for one rejuvenation from the cube: the fewest that leave room for its potions and its
    /// gem (one cell over), the healing ones first, none when that is no use.
    /// </summary>
    /// <param name="healing">The healing potions the trip takes beside the belt, and those in the bag.</param>
    /// <param name="mana">The mana potions the trip takes beside the belt, and those in the bag.</param>
    /// <param name="cells">The bag's free cells, less those for what else is bought.</param>
    /// <param name="manaToo">Whether mana spares may be done without too, once the healing ones are not enough.</param>
    // (Osmund's eight spares left no room for it, and with two dozen gems in the stash no rejuvenation was made in three visits; the
    // rounds with Duriel lasted 24 s with three of them and 5 s with none, run3913 11:54-11:56, 23 December 2026.)
    internal static (int Healing, int Mana) SparesForTheCube((int Spares, int Carried) healing, (int Spares, int Carried) mana, int cells, bool manaToo)
    {
        // (What is bought of a kind with so many of it kept as spares: up to those, and what the cube takes beyond them.)
        static int Bought(int kept, int carried, int cube) => Math.Max(0, kept - carried) + Math.Max(0, cube - Math.Max(0, carried - kept));
        for (var ofMana = 0; ofMana <= (manaToo ? mana.Spares : 0); ofMana++)
        {
            var manaBought = Bought(mana.Spares - ofMana, mana.Carried, CubeRecipes.RejuvenationManaPotions);
            for (var ofHealing = 0; ofHealing <= healing.Spares; ofHealing++)
            {
                if (Bought(healing.Spares - ofHealing, healing.Carried, CubeRecipes.RejuvenationHealingPotions) + manaBought + 2 <= cells)
                    return (ofHealing, ofMana);
            }
        }

        return (0, 0);
    }

    /// <summary>
    /// The potions of <paramref name="kind"/> among <paramref name="carried"/> that are no spares of the trip, the cheapest first: all but
    /// the <paramref name="spares"/> strongest.
    /// </summary>
    /// <param name="carried">What lies in the inventory.</param>
    /// <param name="kind">Healing or mana.</param>
    /// <param name="spares">How many the trip takes beside the belt.</param>
    internal static List<Item> BeyondTheSpares(IEnumerable<Item> carried, PotionType kind, int spares)
    {
        var potions = carried.Where(i => i.IsPotionOf(kind)).OrderBy(i => i.Class).ToList();
        return [.. potions.Take(Math.Max(0, potions.Count - spares))];
    }

    /// <summary>True when fewer town portals are carried than a trip may take: the tome is filled again below it.</summary>
    internal bool TownPortalsShort() => _roles.Carried.TownPortals() < FilledBelow(PortalAlong?.Invoke() == true);

    /// <summary>Whether the character's town portal is brought along through a level they go to (<see cref="PortalTracker.BroughtAlong"/>): their tome is kept full then (null: never).</summary>
    public Func<bool>? PortalAlong { get; init; }

    /// <summary>With how many scrolls or more in the tome none are bought, and with how many the character goes to the seller for no other reason.</summary>
    // (Brought along, a portal is opened every 25 to 40 steps. With gold kept for repairs six scrolls were bought, five were opened in 20 s of the Durance's second level, and
    // the character left the game at 44 % with the last 81 steps behind and the three that are kept for a flight in the tome; run4362 17:18:05-17:19:03, 28 December 2026.)
    internal static int FilledBelow(bool along) => along ? TomeSize - TownPortalsFew : TownPortalsLow;

    /// <inheritdoc cref="FilledBelow"/>
    internal static int GoneForBelow(bool along) => along ? TownPortalsLow : TownPortalsFew;

    /// <summary>How many scrolls the tome is to hold when some are bought: a few trips' worth, or all it takes where it was used up at once or the portal is brought along.</summary>
    internal static int FilledTo(bool along, bool usedUp) => along || usedUp ? TomeSize : TownPortalsLow;

    // Fewer than this, and the tome is filled again: a few trips back and forth at a boss.
    private const int TownPortalsLow = 8;

    // A tome short again so soon after it was filled is used up where the character is: all of it is wanted then, whatever the rest of the gold is for.
    // (The Ancients of Hell woken anew at a portal each, some sixty times before a fight: with 8,965 gold seven scrolls a visit, and 25 s to town and
    // back after every fourth to seventh; run4266 16:33:30-16:36:03, 27 December 2026.)
    private static readonly TimeSpan UsedUpWithin = TimeSpan.FromMinutes(5);

    private DateTimeOffset? _portalsBought;

    // How many town portals to buy now: up to a few trips' worth, or the whole tome (above).
    private int TownPortalsWanted()
    {
        var now = _clock.Time.GetUtcNow();
        var usedUp = _portalsBought is { } last && now - last < UsedUpWithin;
        _portalsBought = now;
        return FilledTo(PortalAlong?.Invoke() == true, usedUp) - _roles.Carried.TownPortals();
    }

    /// <summary>How many scrolls a hunt for gold sets out with more: a few trips' worth, or the whole tome where the portal is brought along and a third of the gold pays for it.</summary>
    // (Filled to eight, and only below four, five portals were opened in the first half minute of the Jail in Hell and the last three kept for a flight: none stood by when
    // a pack of archers shot the character to 42 %, and the game was left with the hunt; run4379 21:18:46-21:20:59, 28 December 2026.)
    internal static int ForTheHunt(int gold, int carried, bool along) => carried >= GoneForBelow(along) ? 0
        : along && ShopService.FillsTome(gold, TomeSize - carried, ScrollCosts) ? TomeSize - carried : TownPortalsLow - carried;

    /// <summary>
    /// Whether a healing potion of the shops costs more than a scroll of town portal, with which the healer heals for nothing: a hunt for gold buys none then. Nightmare's and Hell's
    /// shops sell the dearer kinds only.
    /// </summary>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="cost">The table's cost of an item.</param>
    internal static bool TooDearForAHunt(Difficulty difficulty, Func<ItemId, int> cost) =>
        difficulty != Difficulty.Normal && Upkeep.PotionCost(PotionType.Healing, difficulty, cost) > ScrollCosts;

    private int TownPortalsForTheHunt() => ForTheHunt(_shops.Purse(), _roles.Carried.TownPortals(), PortalAlong?.Invoke() == true);

    // What a scroll costs in most towns (misc.txt), before a shop is open to ask.
    private const int ScrollCosts = 100;

    // Fewer than this, and the character goes to the seller for them alone.
    private const int TownPortalsFew = 4;

    // The tomes and their scrolls from the town's scroll seller when the potion seller has none (Drognan).
    private async Task BuyScrollsAsync(GameUi ui, MonsterId vendor, CancellationToken cancellationToken = default)
    {
        var idTome = Carried().FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify);
        var wanted = !_roles.Carried.HasItem(ItemId.TomeOfTownPortal) || !_roles.Carried.HasItem(ItemId.TomeOfIdentify) || TownPortalsShort()
            || (idTome?.GetStat(StatId.Quantity) ?? 0) < 5;
        if (!wanted || _shops.Purse() < 50 || !await _shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken).ConfigureAwait(false))
            return;
        try
        {
            foreach (var tome in new[] { ItemId.TomeOfTownPortal, ItemId.TomeOfIdentify })
            {
                if (!_roles.Carried.HasItem(tome) && InventoryRoom.FreeCellsOf(Carried()) >= 4)
                    await _shops.BuyAsync(ui, tome, 1, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            if (_roles.Carried.HasItem(ItemId.TomeOfTownPortal) && TownPortalsShort())
                await _shops.BuyFillAsync(ui, ItemId.ScrollOfTownPortal, TomeSize - _roles.Carried.TownPortals(), TownPortalsWanted(), cancellationToken).ConfigureAwait(false);
            if (Carried().FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify) is { } tomeNow && (tomeNow.GetStat(StatId.Quantity) ?? 0) < 5)
                await _shops.BuyFillAsync(ui, ItemId.ScrollOfIdentify, TomeSize - (tomeNow.GetStat(StatId.Quantity) ?? 0), 5 - (tomeNow.GetStat(StatId.Quantity) ?? 0), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Keys from the town's key seller when fewer than <see cref="IRestockPlan.MinKeys"/> are carried and they are not the
    /// potion seller (Hratli in Act 3; elsewhere they are bought with the potions).
    /// </summary>
    internal async Task BuyKeysAtKeyVendorAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        var vendor = ShopService.KeyVendor(_roles.Town);
        if (!KeysShort() || vendor == ShopService.PotionVendor(_roles.Town) || _shops.Purse() < 500)
            return;
        if (!await _shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not open {vendor}'s shop for keys.");
            return;
        }

        await _shops.On(ui).ShownAsync("Shop.BuyKeysAtKeyVendor", cancellationToken).ConfigureAwait(false);
        await BuyKeysAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // Fewer keys than wanted, and a cell of the bag for the one bought: the game asks for it although the key then goes onto the stack.
    // (The bag full, the game said "You do not have enough free space to do that", and Akara was walked to a second time for the key: 14 s;
    // run4324 07:21:13-07:21:33, 28 December 2026.)
    private bool KeysShort() => _roles.Carried.KeysCarried() < _plan.MinKeys && InventoryRoom.FreeCellsOf(Carried()) > 0;

    // A stack of keys when fewer than MinKeys are carried and the shop sells them.
    private async Task BuyKeysAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        if (!KeysShort())
            return;
        var before = _roles.Carried.KeysCarried();
        if (await _shops.BuyAsync(ui, ItemId.Key, 1, cancellationToken: cancellationToken).ConfigureAwait(false) > 0)
            Log(_logger, $"Keys: {before} -> {_roles.Carried.KeysCarried()}.");
    }

    /// <summary>The gems kept for the cube's socket recipes; null: none is.</summary>
    public Items.ISocketBases? SocketBases { get; init; }

    /// <summary>
    /// Rejuvenation potions made in the Horadric Cube (cubemain.txt: 3 healing potions, any, and 3 mana potions, any,
    /// with a chipped gem: a rejuvenation; with a standard gem: a full one), the cheapest potions carried going in, while
    /// fewer than <see cref="IRestockPlan.Rejuvenations"/> are carried and the inputs are there. With no room in the bag for the potions, what lies in
    /// it is parked in the stash and they are bought for it. What was made goes into the belt.
    /// </summary>
    internal async Task CubeRejuvenationsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        var before = _plan.RejuvenationsCarried();
        await MakeRejuvenationsAsync(cancellationToken).ConfigureAwait(false);
        await BuyForTheCubeAsync(ui, cancellationToken).ConfigureAwait(false);
        // (The belt was filled earlier in the visit, before there was one: a healing potion held the rejuvenations' column, and the character
        // went back to Duriel with the full rejuvenation just made in the bag and lost the round, run3912 11:38:28, 23 December 2026.)
        if (_plan.RejuvenationsCarried() > before)
            await _bus.InvokeAsync<int>(new Survival.RefillBelt(), cancellationToken).ConfigureAwait(false);
    }

    // Room for the healing spares that are carried whatever else lies in the bag: charms and the like wait in the stash.
    private async Task MakeRoomForSparesAsync(CancellationToken cancellationToken)
    {
        var carried = Carried();
        // (Mana too where healing has room made for it, at the Ancients: elsewhere the mana spares take what room there is.)
        var missing = _roles.Field.NoPotions || _roles.Player.Player().Area != _roles.Town || _plan.MinimumSpareHealing == 0 ? 0
            : Math.Max(0, _plan.MinimumSpareHealing - carried.Count(i => i.IsHealingPotion)) + Math.Max(0, _plan.MinimumSpareMana - carried.Count(i => i.IsManaPotion));
        if (missing > InventoryRoom.FreeCellsOf(carried))
            await ParkForPotionsAsync(missing, carried.Where(i => i.IsPotion).Select(i => i.Id).ToHashSet(), cancellationToken).ConfigureAwait(false);
    }

    // Room for so many potions, what lies in the way parked in the stash; false when there is none.
    private Task<bool> ParkForPotionsAsync(int cells, IReadOnlySet<UnitId> keep, CancellationToken cancellationToken)
    {
        var cell = new Item { Class = ItemId.MinorHealingPotion, Info = _reader.Database.Items.Find(ItemId.MinorHealingPotion) };
        return _bus.InvokeAsync<bool>(new ParkInStash([.. Enumerable.Repeat(cell, cells)], keep), cancellationToken);
    }

    // The cells one rejuvenation's potions and gem take.
    private const int CellsARejuvenation = CubeRecipes.RejuvenationHealingPotions + CubeRecipes.RejuvenationManaPotions + 1;

    // How many can be brewed one after another, each for a third of the gold then left at most.
    internal static int BrewsAffordable(int wanted, int purse, int kept, int price)
    {
        var brews = 0;
        for (; brews < wanted && GoldForTheCube(purse, kept) >= Math.Max(1, price); brews++)
            purse -= price;
        return brews;
    }

    // At the stash once, for all that will be brewed: room made for the potions of one and every gem, and the gems taken out. False with no room for one.
    // (The gem of each fetched after its potions were bought: from the stash to Akara and back for every single one, 06:36 to 07:24 for two of them, run4323,
    // 28 December 2026. The cube opens wherever the character stands: beside the seller too.)
    private async Task<bool> GemsForTheCubeAsync(int brews, Action parking, CancellationToken cancellationToken)
    {
        const int potions = CubeRecipes.RejuvenationHealingPotions + CubeRecipes.RejuvenationManaPotions;
        var gems = ProfileRestockPlan.RejuvenationGems(_reader.ReadInventory().Items, SocketBases).Take(brews).ToList();
        var stacked = gems.Where(g => g.Location == ItemLocation.StackedStash).ToList();
        var keep = gems.Where(g => g.Location == ItemLocation.Inventory).Select(g => g.Id).ToHashSet();
        if (InventoryRoom.FreeCellsOf(Carried()) < potions + stacked.Count)
        {
            parking();
            if (!await ParkForPotionsAsync(potions + stacked.Count, keep, cancellationToken).ConfigureAwait(false)
                && (stacked.Count < 2 || !await ParkForPotionsAsync(CellsARejuvenation, keep, cancellationToken).ConfigureAwait(false)))
                return false;
        }

        var room = Math.Max(0, InventoryRoom.FreeCellsOf(Carried()) - potions);
        if (stacked.Count > 0 && room > 0)
            await _bus.InvokeAsync<bool>(new TakeFromStash([.. stacked.Take(room)], "for a rejuvenation potion"), cancellationToken).ConfigureAwait(false);
        return true;
    }

    // While rejuvenations are short and there are gems: room made for the potions and the gems taken out, then beside the seller the cheapest potions bought and
    // brewed, one rejuvenation after another (or as many as there is room for), and what was parked carried again. For a third of the gold at most, as the potions' kind is chosen (StrongestFor).
    // (Charms on 24 of the bag's 40 cells, and 133 visits of one day told "0 healing and 0 mana potions", with 16 standard gems in the stash: the Ancients
    // of Hell were met without a single one, where a full one gives at once what three Super Healing Potions give in half a minute; run4258, 27 December 2026.)
    private async Task BuyForTheCubeAsync(GameUi ui, CancellationToken cancellationToken)
    {
        var vendor = ShopService.PotionVendor(_roles.Town);
        var parked = false;
        try
        {
            if (_roles.Field.NoPotions || _roles.Player.Player().Area != _roles.Town || !_plan.WantsCubeRejuvenation(toBuy: false)
                || BrewsAffordable(_plan.Rejuvenations - _plan.RejuvenationsCarried(), _shops.Purse(), GoldKept?.Invoke() ?? 0, _cubePrice ?? CubePriceAtMost) is not (> 0 and var brews)
                || !await GemsForTheCubeAsync(brews, () => parked = true, cancellationToken).ConfigureAwait(false))
                return;
            for (var round = 0; round < ProfileRestockPlan.Rejuvenations && !_roles.Field.NoPotions && _roles.Player.Player().Area == _roles.Town
                                && _plan.WantsCubeRejuvenation(toBuy: false); round++)
            {
                // (Priced before anything is moved: by what the seller sold last, else by the strongest kinds.)
                var before = _plan.RejuvenationsCarried();
                if (GoldForTheCube(_shops.Purse(), GoldKept?.Invoke() ?? 0) < (_cubePrice ?? CubePriceAtMost))
                    return;
                // (With its gem in the bag, one takes the cells of its potions alone.)
                var gems = ProfileRestockPlan.RejuvenationGems(Carried(), SocketBases).Count;
                var free = InventoryRoom.FreeCellsOf(Carried());
                var missing = Math.Min(_plan.Rejuvenations - before, ProfileRestockPlan.RejuvenationGems(_reader.ReadInventory().Items, SocketBases).Count);
                var fits = gems > 0 ? Math.Min(Math.Min(missing, gems), free / (CellsARejuvenation - 1)) : Math.Min(missing, free / CellsARejuvenation);
                if (fits < 1)
                {
                    parked = true;
                    if (!await ParkForPotionsAsync(CellsARejuvenation, new HashSet<UnitId>(), cancellationToken).ConfigureAwait(false))
                        return;
                    fits = 1;
                }

                if (!await _shops.OpenPotionShopAsync(ui, vendor, cancellationToken).ConfigureAwait(false))
                    return;
                try
                {
                    var goods = await _shops.AllGoodsAsync(ui, cancellationToken).ConfigureAwait(false);
                    if (Cheapest(goods, PotionType.Healing) is not { } healing || Cheapest(goods, PotionType.Mana) is not { } mana)
                        return;
                    var (quests, reduced) = (_reader.ReadQuests(), _reader.ReadMainPlayer()?.GetStat(StatId.ReducePrices) ?? 0);
                    int? Price(Item potion) => _reader.Database.ShopPrices.Price(potion, vendor, quests, reduced);
                    if (CubeRecipes.RejuvenationHealingPotions * Price(healing) + CubeRecipes.RejuvenationManaPotions * Price(mana) is not { } price)
                        return;
                    _cubePrice = price;
                    fits = Math.Min(fits, GoldForTheCube(_shops.Purse(), GoldKept?.Invoke() ?? 0) / Math.Max(1, price));
                    if (fits < 1)
                        return;
                    // (All the bag has now are the trip's: what is bought here is the cube's.)
                    _sparesForTheCube = _plan.SpareHealing - Carried().Count(i => i.IsHealingPotion);
                    _manaSparesForTheCube = _plan.SpareMana - Carried().Count(i => i.IsManaPotion);
                    Log(_logger, $"For {fits} from the cube: {3 * fits} {healing.Class} and {3 * fits} {mana.Class}, {fits * price:N0} gold.");
                    await _shops.BuyAsync(ui, healing.Class, CubeRecipes.RejuvenationHealingPotions * fits, cancellationToken).ConfigureAwait(false);
                    await _shops.BuyAsync(ui, mana.Class, CubeRecipes.RejuvenationManaPotions * fits, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                await MakeRejuvenationsAsync(cancellationToken).ConfigureAwait(false);
                if (_plan.RejuvenationsCarried() <= before)
                    return;
            }
        }
        finally
        {
            (_sparesForTheCube, _manaSparesForTheCube) = (0, 0);
            if (parked && !cancellationToken.IsCancellationRequested)
                await _bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
        }

        static Item? Cheapest(IEnumerable<Item> goods, PotionType kind) => goods.Where(g => g.IsPotionOf(kind)).MinBy(g => g.Class);
    }

    // What the potions for one rejuvenation cost at the last look, and at most: three of the strongest healing and mana potions sold.
    private int? _cubePrice;

    /// <summary>The gold the next visit needs, under which gold would be farmed first: not spent on potions for the cube (null: nothing is kept back).</summary>
    // (Five full rejuvenations for 22,500 gold, 12,568 left, under the 17,419 a visit needs, and the character went off to the tombs of Nightmare instead of to Baal;
    // run4287 00:34:36 to run4288 00:36:50, 28 December 2026.)
    public Func<int>? GoldKept { get; init; }

    /// <summary>What may go into the cube's potions: a third of the gold at most, and nothing of what is kept for the next visit.</summary>
    /// <param name="purse">Their gold.</param>
    /// <param name="kept">What the next visit needs.</param>
    internal static int GoldForTheCube(int purse, int kept) => Math.Max(0, Math.Min(purse / 3, purse - kept));

    private const int CubePriceAtMost = 4500;

    private async Task MakeRejuvenationsAsync(CancellationToken cancellationToken)
    {
        if (_roles.Field.NoPotions)
            return;
        if (!_plan.WantsCubeRejuvenation(toBuy: false))
        {
            if (_roles.Carried.HasItem(ItemId.HoradricCube) && _plan.RejuvenationsCarried() < _plan.Rejuvenations)
                Log(_logger, $"No rejuvenation from the cube: {_plan.RejuvenationsCarried()} carried, no chipped or standard gem there.");
            return;
        }

        // The gems out of the stash's stacks, for as many as the potions carried make.
        var enough = Math.Min(ForTheCube(PotionType.Healing).Count / CubeRecipes.RejuvenationHealingPotions, ForTheCube(PotionType.Mana).Count / CubeRecipes.RejuvenationManaPotions);
        if (enough == 0)
        {
            Log(_logger, $"No rejuvenation from the cube: {ForTheCube(PotionType.Healing).Count} healing and {ForTheCube(PotionType.Mana).Count} mana potions beyond the trip's spares (3 of each wanted).");
            return;
        }

        var missing = Math.Min(enough, _plan.Rejuvenations - _plan.RejuvenationsCarried());
        var stacked = ProfileRestockPlan.RejuvenationGems(_reader.ReadInventory().Items, SocketBases).Take(Math.Max(0, missing)).Where(g => g.Location == ItemLocation.StackedStash).ToList();
        if (stacked.Count > 0)
            await _bus.InvokeAsync<bool>(new TakeFromStash(stacked, "for a rejuvenation potion"), cancellationToken).ConfigureAwait(false);

        for (var made = 0; made < _plan.Rejuvenations && _plan.WantsCubeRejuvenation(toBuy: false); made++)
        {
            var carried = Carried();
            var healing = ForTheCube(PotionType.Healing).Take(CubeRecipes.RejuvenationHealingPotions).ToList();
            var mana = ForTheCube(PotionType.Mana).Take(CubeRecipes.RejuvenationManaPotions).ToList();
            // (One of the colour kept for a base's sockets last.)
            if (ProfileRestockPlan.RejuvenationGems(carried, SocketBases) is not [var gem, ..])
            {
                if (made == 0)
                    Log(_logger, $"No rejuvenation from the cube: no gem taken from the stash, with {healing.Count} healing and {mana.Count} mana potions in the inventory (3 of each wanted).");
                return;
            }

            if (healing.Count < CubeRecipes.RejuvenationHealingPotions || mana.Count < CubeRecipes.RejuvenationManaPotions)
            {
                Log(_logger, $"No rejuvenation from the cube: {healing.Count} healing and {mana.Count} mana potions beyond the trip's spares (3 of each wanted).");
                return;
            }

            // (The recipe from D2Dotnet.Data.CubeRecipes, stage 11: a chipped gem makes a rejuvenation, a standard one a full one.)
            var recipe = CubeRecipes.Rejuvenation(healing, mana, gem);
            var output = recipe.Output;
            var before = _plan.RejuvenationsCarried();
            Log(_logger, $"The Horadric Cube: {string.Join(", ", healing.Concat(mana).Select(i => i.Class))} and a {gem.Class} into a {output}.");
            try
            {
                await _cube.TransmuteAsync(recipe.Inputs, output, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (NavigationStuckException stuck)
            {
                _roles.Proof.Failure($"The rejuvenation from the cube failed: {stuck.Message}");
                return;
            }

            if (_plan.RejuvenationsCarried() <= before)
            {
                _roles.Proof.Failure("The cube made no rejuvenation potion.");
                return;
            }
        }
    }

    private List<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
