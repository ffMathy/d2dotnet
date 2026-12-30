using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Globalization;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration: the SampleBot's look over the shops and the hunt for runeword bases (TownChores.cs:
// InspectShops, ShopBudget, ShopGain, InspectFromGold, HuntBases, GearVendors and Describe), moved verbatim with their
// comments. The state stage 37 gave the tasks (InspectShopsTask.LookedOverIn, HuntBasesTask.NextHunt: once TownChores'
// statics) is this service's now. The shops go through the ShopService, the plans through the
// RunewordPlanner, what an item is worth through the GearEvaluator, the kinds the mercenary refused through the
// MercenaryService; the travel, the acts reached and the game's seed were the bot's (ILegacyMercenary), the player, the
// town, the dialog's close and Proof too (ILegacyTownServices), until stage 69 (step 14): now the Traveler, the
// WaypointRegistry, the act's map and the TownServiceRoles, the same calls in the same order. The waits are the game's clock with their old names
// and the times its TimeProvider (the system's in the bot, as DateTime.UtcNow was); the log lines go through
// [LoggerMessage] in the same words.

/// <summary>
/// The town's shops looked over for gear clearly better for them or the mercenary and for runeword bases, and every
/// reached town's shops hunted for the bases of the runewords their runes make.
/// </summary>
public sealed partial class BaseHunter
{
    /// <summary>The gold (carried and stashed) from which the shops are looked over for upgrades.</summary>
    public const int InspectFromGold = 10_000;

    /// <summary>What the worn set must gain from an item bought (about this much life's worth).</summary>
    public const double ShopGain = 8;

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly GameDatabase _data;
    private readonly ShopService _shops;

    // What a base never takes: the gold their repairs cost (ShopService.RepairReserve, as the smith has charged them), and
    // at least the 3,000 the base hunts were tuned with, which also keeps a belt of potions bought after a base.
    private const int LeastKept = 3_000;

    private int Kept => Math.Max(LeastKept, _shops.RepairReserve);
    private readonly GearEvaluator _rules;
    private readonly RunewordPlanner _runewords;
    private readonly MercenaryService _mercenary;
    private readonly TownServiceRoles _roles;
    private readonly Lazy<ITraveler> _traveler;
    private readonly IWaypointRegistry _waypoints;
    private readonly ILogger _logger;
    private readonly ICharacterProfileProvider? _profiles;

    /// <summary>Lays the bag out for what a shop may have; null: what fits as it lies is all that is bought.</summary>
    public ItemMover? Mover { get; init; }

    /// <summary>The look over the shops and the hunt for bases.</summary>
    /// <param name="reader">The inventory, the gold, the mercenary.</param>
    /// <param name="clock">The waits and the time.</param>
    /// <param name="data">The towns' acts.</param>
    /// <param name="shops">The shops opened, their goods, the purchases.</param>
    /// <param name="rules">What an item is worth to them and to the mercenary.</param>
    /// <param name="runewords">The runeword plans and the bases' sockets.</param>
    /// <param name="mercenary">The kinds the mercenary refused.</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="traveler">The travel between towns (made late: the travel's legs talk to NPCs and fight on the way).</param>
    /// <param name="waypoints">The acts the character has been in (their towns reached), in this difficulty.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their build's profile (stage 47: a curse wanted from a wand on the weapon swap); none: no such wand is bought.</param>
    public BaseHunter(GameReader reader, IGameClock clock, GameDatabase data, ShopService shops, GearEvaluator rules, RunewordPlanner runewords,
        MercenaryService mercenary, TownServiceRoles roles, Lazy<ITraveler> traveler, IWaypointRegistry waypoints,
        ILogger<BaseHunter>? logger = null,
        ICharacterProfileProvider? profiles = null)
    {
        _profiles = profiles;
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(runewords);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(waypoints);
        (_reader, _clock, _data, _shops, _rules, _runewords, _mercenary, _roles, _traveler, _waypoints) =
            (reader, clock, data, shops, rules, runewords, mercenary, roles, traveler, waypoints);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The plain item Charsi's imbue waits for; null: none is bought.</summary>
    public IImbueBases? ImbueBases { get; init; }

    /// <summary>What each vendor was seen with.</summary>
    public ShopSocketRecord Goods => _seen;

    /// <summary>The crafts of the cube a shop's magic item may be the last ingredient of; null: none is bought.</summary>
    public CraftPlanner? Crafts { get; init; }

    /// <summary>The seed of the game the shops were last looked over in (their goods are new each game).</summary>
    public uint? LookedOverIn { get; set; }

    /// <summary>
    /// Forgets that this game's shops were looked over: a new game has new goods, though offline its map, and so its seed,
    /// stays the same. (Keyed by the seed alone, the shops were looked over once a run of the bot: four new games in ten
    /// minutes at Khalim's Brain and none looked at, run3702 04:41-04:48.)
    /// </summary>
    public void ForgetGame() => (LookedOverIn, _seenIn, _askedForCurse) = (null, null, false);

    // Their gold at the last look over the shops, and whether Larzuk's sockets waited then.
    private (int Gold, bool Larzuk) _lookedWith;

    /// <summary>Whether shops looked over with <paramref name="then"/> gold are worth another look, their goods the same: with twice as much to spend, and 5,000 or more.</summary>
    /// <param name="then">Their gold (carried and stashed) at the last look.</param>
    /// <param name="gold">Their gold now.</param>
    public static bool WorthAnotherLook(int then, int gold) => ShopBudget(gold) >= Math.Max(5_000, 2 * ShopBudget(then));

    /// <summary>
    /// No hunt before this, for the character and the difficulty the character plays (each has its own gold, runes and shops).
    /// </summary>
    public DateTime NextHunt
    {
        get => _nextHunts.GetValueOrDefault(HuntKey(), DateTime.MinValue);
        set => _nextHunts[HuntKey()] = value;
    }

    private (string Character, Difficulty Difficulty) HuntKey() =>
        (_reader.ReadMainPlayer()?.Name is { Length: > 0 } character ? character : "unknown", _roles.Act.KnownAct?.Difficulty ?? Difficulty.Normal);

    /// <summary>What the character wants now: no base bought when one as good lies in the stash. Null: only what the character carries is asked.</summary>
    public IWishList? Wishes { get; init; }

    /// <summary>Whether a town portal of theirs stands in the town a round sets out from, to go back through; null: taken for standing.</summary>
    public Func<bool>? PortalStands { get; init; }

    private readonly ShopSocketRecord _seen = new();
    private readonly BaseHuntPatience _patience = new();
    private uint? _seenIn;
    private readonly Dictionary<(string Character, Difficulty Difficulty), DateTime> _nextHunts = [];

    private DateTime UtcNow => _clock.Time.GetUtcNow().UtcDateTime;

    // How many of the goods for one slot are asked the price of: the best, then the next ones down.
    private const int AffordableTries = 3;

    /// <summary>What a look over the shops may spend on small gains and on the mercenary: 35% of all their gold, at most 25,000. An outfit of theirs clearly better may cost more.</summary>
    // (The cap is from a magic Gothic Plate of 106,496 for the mercenary, who died the same hour. The share was 15%: a
    // Barbarian of level 22 in Act 3, defence 134, carried 29,000 gold and left boots of 5,500 to 7,500 and a Breast Plate of
    // 10,078 in the shops with 4,366 to spend, and was driven out of the Flayer Jungle again and again, run3704 05:00-05:07.)
    public static int ShopBudget(int totalGold) => Math.Min(25_000, totalGold * 35 / 100);

    /// <summary>
    /// Whether the shops are looked over with this much gold (carried and stashed): from <see cref="InspectFromGold"/>, and
    /// not while the character saves up for something (<paramref name="savingUp"/>). Run 2629: 11,021 gold on the way to the 26,230
    /// of their mercenary's resurrection, six minutes round every town's shops with 1,653 of it to spend.
    /// </summary>
    public static bool WorthALook(int gold, bool savingUp) => !savingUp && gold >= InspectFromGold;

    /// <summary>
    /// Whether every other town's shops are gone round for a runeword's base with this much gold: four minutes, worth it only
    /// with 5,000 or more to spend. (Run 2649: five towns, with 2,665 of 17,770 to spend, and nothing bought.)
    /// </summary>
    public static bool WorthTheRound(int gold, bool savingUp) => WorthALook(gold, savingUp) && ShopBudget(gold) >= 5_000;

    // Gold farmed for something, or a dead mercenary waiting for their gold (before the farming for it has begun).
    private bool SavingUp() => _roles.Field.Farming || _mercenary.WaitsForGold();

    /// <summary>
    /// With 10,000 gold or more (at most every ten minutes): the smith's and the potion seller's goods (staves, wands
    /// and orbs are the potion seller's) looked over for what the character or the mercenary would wear instead of theirs, clearly
    /// better (a score 5 higher); the best for each slot bought while the repair reserve stays. True when bought.
    /// </summary>
    internal Task<bool> InspectShopsAsync(GameUi ui, bool now = false, CancellationToken cancellationToken = default) =>
        InspectAsync(ui, now, NearestFirst(GearVendors()), cancellationToken);

    // (Whoever stands by them first, not after a walk to another and back; those out of sight in the town's order.)
    private List<MonsterId> NearestFirst(IEnumerable<MonsterId> vendors)
    {
        var (character, seen) = (_roles.Player.Player().Position, _reader.ReadMonsters());
        return [.. vendors.OrderBy(v => seen.Where(m => m.Class == v).Select(m => m.Position.DistanceTo(character)).DefaultIfEmpty(double.MaxValue).Min())];
    }

    private async Task<bool> InspectAsync(GameUi ui, bool now, IEnumerable<MonsterId> vendors, CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        // (Its own mark, 10,000: gold farming stops at 5,000 now, and shopping from there spent it all.)
        // Once a game, at its start (the shops' goods are new each game), in this town only: a look over every shop
        // takes a minute or more.
        // (Again with far more gold, or once a plain base can have Larzuk's sockets: looked over with 9,000 gold at 15:24, and not again with
        // 66,000 and the sockets waiting, the base for Spirit still the one thing missing; run4010, 24 December 2026.)
        var larzuk = _runewords.LarzukWaits;
        if (!now && LookedOverIn == _roles.Act.Act.Seed && !WorthAnotherLook(_lookedWith.Gold, inventory.Gold + inventory.StashGold.Sum())
            && (!larzuk || _lookedWith.Larzuk))
            return false;
        // Not while the character saves up, but for the base of a runeword clearly better than what the character has: a few thousand gold.
        var (gold, forBasesOnly) = (inventory.Gold + inventory.StashGold.Sum(), false);
        if (!WorthALook(gold, SavingUp()))
        {
            if (WantedBase() is not { } wanted || gold < wanted.Gold)
                return false;
            forBasesOnly = true;
        }

        (LookedOverIn, _lookedWith) = (_roles.Act.Act.Seed, (gold, larzuk));
        // The visit's budget counted, not carried: the game pays from the stash too, so no trips there to carry only the
        // budget (four a visit, 25 s each); buying stops once it is spent. (Unbounded, a magic Gothic Plate for the
        // mercenary took 106,496 of 157,000, and they died the same hour.)
        var purseBefore = _shops.Purse();
        var budget = ShopBudget(purseBefore);
        bool BudgetLeft() => purseBefore - _shops.Purse() < budget;
        // What one item may cost: what is left of the budget, the repair reserve kept.
        int MayCost() => Math.Min(budget - (purseBefore - _shops.Purse()), _shops.Purse() - Kept);
        Log(_logger, forBasesOnly ? $"Looking over the shops for a runeword's base only (of {purseBefore:N0} gold)."
            : $"Looking over the shops with {budget:N0} gold to spend (of {purseBefore:N0}).");
        var bought = false;
        if (_seenIn != LookedOverIn)
            _seen.ForgetGame();
        _seenIn = LookedOverIn;
        foreach (var vendor in vendors)
        {
            // (Each part timed: a look took 0.8 to 2 s a shop with the waits explaining under half, 17 December 2026.)
            var phases = new PhaseTimes(_clock.Time);
            var open = vendor == ShopService.PotionVendor(_roles.Town) ? await _shops.OpenPotionShopAsync(ui, vendor, cancellationToken: cancellationToken).ConfigureAwait(false) : await _shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!open)
                continue;
            try
            {
                await _shops.On(ui).ShownAsync("TownChores.InspectShops", cancellationToken).ConfigureAwait(false);
                var goods = await _shops.AllGoodsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                phases.Ended("walked to, opened and read");
                if (Mover is { } mover)
                    await mover.ReserveInBagAsync(ui, cancellationToken).ConfigureAwait(false);
                phases.Ended("room in the bag");
                var player = _roles.Player.Player();
                var equipped = Equipped();
                var mercenary = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
                var wears = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
                // What the worn set gains with it (resistances counted up to the cap over the whole set, skills only the
                // build's), clearly: 8 or more, about 8 life's worth. The best three for each slot: the best one the character can afford.
                // (With the whole outfits weighed, BuyOutfitAsync buys for them.)
                var forCharacter = goods.Where(g => Outfits is null && _rules.IsUpgrade(g, player, equipped, margin: ShopGain))
                    .GroupBy(g => _rules.SlotOf(g)).SelectMany(s => s.OrderByDescending(g => _rules.Gain(g, player, equipped) ?? 0).Take(AffordableTries))
                    .OrderByDescending(g => _rules.Gain(g, player, equipped) ?? 0).ToList();
                // (The mercenary's too only clearly better, 5 more than theirs: a bardiche and a spetum took turns, one bought
                // at each visit, 11,500 gold in 40 minutes.)
                double TheirWorn(GearSlot slot) => wears.Where(w => mercenary is not null && _rules.MercenarySlotOf(w, mercenary.Class) == slot)
                    .Select(w => _rules.MercenaryScore(w) ?? 0).DefaultIfEmpty(0).Min();
                var forMercenary = mercenary is null
                    ? []
                    : goods.Where(g => _rules.IsMercenaryUpgrade(g, mercenary, wears)
                                       && !_mercenary.IsRefusedKind(g.Class, mercenary.GetStat(StatId.Level) ?? 0)
                                       && (_rules.MercenaryScore(g) ?? 0) >= TheirWorn(_rules.MercenarySlotOf(g, mercenary.Class)) + 5
                                       // (And not when something better for them lies in the bag or the stash already.)
                                       && Outfits?.AddsForMercenary(g) is not { Gain: < 5 })
                        .GroupBy(g => _rules.MercenarySlotOf(g, mercenary.Class)).SelectMany(s => s.OrderByDescending(g => _rules.MercenaryScore(g) ?? 0).Take(AffordableTries));
                // A base for the best runeword their runes make, unless one as good is carried already.
                // (A plain one too, while Larzuk's reward waits or the cube's recipe is at hand.)
                var ownedPlan = OwnedPlan();
                var plain = goods.Where(RunewordPlanner.IsPlain).ToList();
                var planned = _runewords.BestFor(plain);
                foreach (var seen in plain.Where(g => _rules.SlotOf(g) != GearSlot.None))
                {
                    _seen.Saw(vendor, _rules.Difficulty, seen, _runewords.Sockets(seen) ?? 0);
                    if (_runewords.Sockets(seen) is > 0 || planned.Exists(p => p.Base.Id == seen.Id))
                        _runewords.LogSeen(seen, planned.Find(p => p.Base.Id == seen.Id), $"In {vendor}'s shop");
                }

                foreach (var magic in goods.Where(g => g.Quality == ItemQuality.Magic && _rules.SlotOf(g) is not GearSlot.None))
                    _seen.SawMagic(vendor, _rules.Difficulty, magic);
                phases.Ended("judged for the character, the mercenary and runewords");
                bought |= await BuyBaseAsync(ui, vendor, planned.Where(p => p.Gain >= ShopGain && p.Gain > ownedPlan + 1 && (Wishes is null || Wishes.For(p.Base) is not null)), cancellationToken).ConfigureAwait(false);
                if (forBasesOnly)
                    continue;

                // (For the imbue waiting at Charsi's, in a shop looked over anyway: no trip is made for it.)
                if (ImbueBases?.Best(goods) is { } imbue && BudgetLeft() && _shops.Purse() >= Kept * 2
                    && InventoryRoom.Fits(Carried(), imbue.Info?.InventoryWidth ?? 1, imbue.Info?.InventoryHeight ?? 1)
                    && await _shops.BuyThisAsync(ui, imbue, MayCost(), cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    bought = true;
                    Log(_logger, $"From {vendor}'s shop: a plain {imbue.Info?.Name ?? imbue.Class.ToString()} for Charsi's imbue.");
                }

                // (The last thing a craft waits for: its jewel and its perfect gem are there.)
                if (Crafts?.LastMissing(goods, _reader.ReadInventory().Items) is { } craft && BudgetLeft() && _shops.Purse() >= Kept * 2
                    && InventoryRoom.Fits(Carried(), craft.Base.Info?.InventoryWidth ?? 1, craft.Base.Info?.InventoryHeight ?? 1)
                    && await _shops.BuyThisAsync(ui, craft.Base, MayCost(), cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    bought = true;
                    Log(_logger, $"From {vendor}'s shop: a magic {craft.Base.Info?.Name ?? craft.Base.Class.ToString()} for crafting {craft.Plan.Words}.");
                }

                bought |= await BuySwapCurseAsync(ui, vendor, goods, player, cancellationToken: cancellationToken).ConfigureAwait(false);
                phases.Ended("bases, imbue, craft, swap curse");
                bought |= await BuyOutfitAsync(ui, vendor, goods, MayCost, cancellationToken).ConfigureAwait(false);
                phases.Ended("outfits");
                var filled = new HashSet<(bool Character, GearSlot? Slot)>();
                foreach (var item in forCharacter.Concat(forMercenary).DistinctBy(i => i.Id))
                {
                    var slot = forCharacter.Contains(item) ? (true, (GearSlot?)_rules.SlotOf(item)) : (false, _rules.MercenarySlotOf(item, mercenary!.Class));
                    if (filled.Contains(slot))
                        continue;
                    if (!BudgetLeft() || _shops.Purse() < Kept * 2
                        || !InventoryRoom.Fits(Carried(), item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1))
                        break;
                    if (await _shops.BuyThisAsync(ui, item, MayCost(), cancellationToken: cancellationToken).ConfigureAwait(false))
                    {
                        bought = true;
                        filled.Add(slot);
                        Log(_logger, forCharacter.Contains(item)
                            ? $"From {vendor}'s shop: {item.Quality} {item.Class} for them (the set {_rules.Gain(item, player, equipped):+0;-0} with it: {Describe(item)})."
                            : $"From {vendor}'s shop: {item.Quality} {item.Class} for the mercenary (score {_rules.MercenaryScore(item):F0}: {Describe(item)}).");
                    }
                }
            }
            finally
            {
                await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                phases.Ended("closed");
                Log(_logger, $"{vendor}'s shop looked over: {phases}.");
            }
        }

        if (bought)
            _roles.Proof.Proof("bought from the shops");

        return bought;
    }

    // (Stage 47 of the architecture's migration: the Lower Resist wand rule.) A curse their build wants from a weapon on the swap (the
    // Amazon's Lower Resist, from Nightmare and level 30) that the character owns no charges of: the shop's weapon with the most
    // charges of it bought (the research: a Wand of Lower Resistance from Akara or Drognan), the repair reserve kept, past
    // the look's budget (it is what their immunity fallback casts). Put on the swap by the visit's next step.
    private async Task<bool> BuySwapCurseAsync(GameUi ui, MonsterId vendor, IReadOnlyList<Item> goods, MainPlayer player, CancellationToken cancellationToken = default)
    {
        if (_profiles is not { } profiles)
            return false;
        var bought = false;
        foreach (var curse in SwapCurses.Wanted(profiles.For(player), player, _rules.Difficulty))
        {
            var owned = _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Equipped or ItemLocation.Inventory or ItemLocation.Stash
                or ItemLocation.SharedStash);
            if (SwapCurses.Holds(owned, curse) || SwapCurses.ToBuy(_data, goods, curse, g => _rules.CanWear(player, g)) is not { } weapon
                || _shops.Purse() < Kept * 2
                || !InventoryRoom.Fits(Carried(), weapon.Info?.InventoryWidth ?? 1, weapon.Info?.InventoryHeight ?? 1)
                || !await _shops.BuyThisAsync(ui, weapon, _shops.Purse() - Kept, cancellationToken: cancellationToken).ConfigureAwait(false))
                continue;
            bought = true;
            Log(_logger, $"From {vendor}'s shop: a {weapon.Info?.Name ?? weapon.Class.ToString()} with {WeaponSkills.ChargesOf(weapon, curse)?.Charges} charges of "
                         + $"{Combat.SkillWords.Of(curse)}, for their weapon swap.");
        }

        return bought;
    }

    /// <summary>
    /// The runeword bases worth having (see <see cref="RunewordPlanner.Wanted"/>: clearly better than what the character or the
    /// mercenary wears, and than the best base carried) looked for in the shops of every other town the character has reached, by
    /// waypoint, at most every 30 minutes, sooner for one not asked for before; the visit goes on in the last of them, or back in this town when their portal stands here (<see cref="PortalStands"/>). Only the vendors who can have such a base are asked
    /// (<see cref="ShopSupply"/>: nobody sells a Voulge in Nightmare, two a Broad Sword), and one seen with twenty of a kind
    /// and never the sockets wanted is not asked for it again (<see cref="ShopSocketRecord"/>). True when something was
    /// bought.
    /// </summary>
    internal async Task<bool> HuntBasesAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        return await HuntBasesCore(ui, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private StepScope? _steps;

    private async Task<bool> HuntBasesCore(GameUi ui, CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        var gold = inventory.Gold + inventory.StashGold.Sum();
        if (await HuntCurseWandAsync(ui, gold, cancellationToken).ConfigureAwait(false))
            return true;
        var savingUp = SavingUp();
        if (WantedBase() is { } wanted && gold < wanted.Gold)
        {
            AskForGold(wanted, gold);
            return false;
        }

        if (!WorthALook(gold, savingUp) && WantedBase() is null)
        {
            return false;
        }
        var weighing = System.Diagnostics.Stopwatch.StartNew();
        var home = _roles.Town;
        var shops = TownNpcs.All.Where(t => t.Town != home && _waypoints.HasBeenInAct(t.Act, _roles.Act.Act.Act))
            .SelectMany(t => t.GearShops.Where(Trades).Select(v => (t.Town, Vendor: v))).ToList();
        var (all, round, biggest) = RoundFor(shops.Select(s => s.Vendor), gold, savingUp);
        if (all.Count == 0)
        {
            return false;
        }
        // (Four minutes a round: after ones that bought nothing the same is asked again only later and later.)
        var (rounds, asks) = (HuntKey(), round.SelectMany(r => r.Value.Select(kind => $"{r.Key}: {kind}")).ToList());
        // (Not due yet, but something wanted that no shop was asked for: now. The half hour ran before the list was looked at, so
        // what the character wants since the character lost their staff waited for it, 2026-12-14.)
        if (UtcNow < NextHunt)
        {
            if (!_patience.AsksNew(rounds, asks))
                return false;
            // (Then only of those asked something new: Elzix was asked for the same Broad Sword twice in two minutes, as Charsi had not been asked yet;
            // run4497 06:32:51-06:35:11, 30 December 2026.)
            var fresh = _patience.New(rounds, asks);
            round = round.Where(r => r.Value.Any(kind => fresh.Contains($"{r.Key}: {kind}"))).ToDictionary(r => r.Key, r => r.Value);
        }

        // (The shops of this town, looked over by the visit already, count as asked: the next visit is in another town, and one round led to the next. The same two minutes.)
        if (LookedOverIn == _roles.Act.Act.Seed)
            asks.AddRange(RoundFor(GearVendors(), gold, savingUp).Asked.SelectMany(r => r.Value.Select(kind => $"{r.Key}: {kind}")));
        NextHunt = UtcNow.AddMinutes(30);
        Log(_logger, $"Runeword bases wanted (weighed in {weighing.ElapsedMilliseconds} ms): {string.Join("; ", all.OrderBy(p => p.ForMercenary))}. "
                     + (round.Count == 0 ? "No shop of another town can have one the character can pay for: no round." : $"Asking {string.Join(", ", round.Select(r => $"{r.Key} for a {string.Join(" or a ", r.Value)}"))}."));
        if (round.Count == 0)
        {
            return false;
        }
        if (!_patience.Worth(rounds, asks, UtcNow))
        {
            Log(_logger, "All of them asked for before, for nothing: no round yet.");
            return false;
        }

        // Room for the biggest of what is asked for, before the way is gone: no shop has a stash at hand.
        // (Two minutes round three towns with the bag full of mana potions: Charsi's Bardiche and Elzix's Trident for the mercenary's Strength, each
        // worth 100 more to them than their Pike, were seen and not bought, with not a word of it; run4007 14:36:34, 24 December 2026.)
        var keep = Carried().Where(i => all.Any(p => p.Runeword.Runes.Contains(i.Class))).Select(i => i.Id).ToHashSet();
        if (biggest is not null && !await _roles.Bus.InvokeAsync<bool>(new Town.ParkInStash([biggest], keep), cancellationToken).ConfigureAwait(false))
            return false;

        var bought = false;
        foreach (var town in shops.Where(s => round.ContainsKey(s.Vendor)).GroupBy(s => s.Town))
        {
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(town.Key), cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync($"looking for a runeword's base in {string.Join(", ", town.Select(s => s.Vendor))}'s shops", cancellationToken).ConfigureAwait(false);
            bought |= await InspectAsync(ui, now: true, town.Select(s => s.Vendor).ToList(), cancellationToken).ConfigureAwait(false);
        }

        _patience.Made(rounds, asks, bought, UtcNow);
        // (Not back for nothing: round four towns to the Pandemonium Fortress, 15 s back to the Rogue Encampment, and to the Fortress again for Diablo;
        // run4497 06:33:44-06:34:20, 30 December 2026.)
        if (_roles.Town != home && PortalStands?.Invoke() != false)
        {
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(home), cancellationToken).ConfigureAwait(false);
        }
        await _roles.Bus.InvokeAsync(new Town.ReturnParked(), cancellationToken).ConfigureAwait(false);
        return bought;
    }

    /// <summary>
    /// The runewords wanted for which a base could be anywhere, and what each of <paramref name="vendors"/> is asked for: the
    /// kinds it sells in this difficulty that a runeword clearly better than the best base carried goes in. A plain base the character
    /// can have sockets put in is there for certain where the shop always has the kind: worth a look's gold; one that must
    /// have its sockets already only a chance: worth the round's (<see cref="WorthTheRound"/>). One clearly better than what
    /// the character has is asked for as soon as their gold reaches its price (<see cref="BasePrices"/>).
    /// </summary>
    public (IReadOnlyList<RunewordPlan> All, IReadOnlyDictionary<MonsterId, IReadOnlyList<string>> Asked) Round(IEnumerable<MonsterId> vendors, int gold)
    {
        var (all, asked, _) = RoundFor(vendors, gold, savingUp: false);
        return (all, asked);
    }

    // (The biggest: the base asked for that takes the most room in the bag, the tallest of those as big.)
    internal (IReadOnlyList<RunewordPlan> All, IReadOnlyDictionary<MonsterId, IReadOnlyList<string>> Asked, Item? Biggest) RoundFor(IEnumerable<MonsterId> vendors, int gold, bool savingUp)
    {
        var (owned, difficulty) = (OwnedPlan(), _rules.Difficulty);
        bool Worth(RunewordPlan p) => p.Gain >= ShopGain && p.Gain > owned + 1;
        var all = _runewords.Wanted().Where(Worth).ToList();
        // (By the game's rule at once, not learned anew at each start from what the shops were seen with: two towns' shops asked for a Broad Sword in Hell, where nothing is plain,
        // at every start of the bot, 1 to 1.5 minutes; run4497 06:33:44, run4502 08:05:47, 30 December 2026.)
        var level = _roles.Player.Player().Level;
        var asked = vendors.Distinct().Where(v => ShopGoods.AnyPlain(difficulty, v, level) && _seen.SellsPlain(v, difficulty)).ToList();
        var plans = _runewords.WantedAmong(asked.SelectMany(v => _data.ShopSupply.SoldBy(v, difficulty))).Where(Worth).ToList();
        all.AddRange(plans.Where(p => p.Route != SocketRoute.Socketed && all.TrueForAll(a => a.Runeword != p.Runeword)));
        // (Never for one that even plain costs more than its runeword is worth to them or their gold reaches: nothing would be bought.
        // Thornwyn went from Kurast to Fara and back, 34 s, for a Splint Mail of 15,489 gold in the tables whose Stealth was worth
        // 1,197 to the mercenary, run3867 18:50:25-18:50:59, 22 December 2026.)
        bool Affordable(RunewordPlan p) => p.Base.Info is not { } kind || BasePrices.AtLeast(kind) <= Math.Min(BasePrices.Worth(p.Gain), gold - Kept);
        plans.RemoveAll(p => !Affordable(p));
        var round = new Dictionary<MonsterId, IReadOnlyList<string>>();
        foreach (var vendor in asked)
        {
            var kinds = plans.Where(p => CanHave(vendor, p) && ((p.Route != SocketRoute.Socketed ? WorthALook(gold, savingUp) : WorthTheRound(gold, savingUp))
                                                                || (p.Gain >= BasePrices.ClearlyBetter && gold >= NeededFor(p))))
                .Select(Words).Distinct().Take(3).ToList();
            if (kinds.Count > 0)
                round[vendor] = kinds;
        }

        var words = round.Values.SelectMany(kinds => kinds).ToHashSet();
        var biggest = plans.Where(p => words.Contains(Words(p))).Select(p => p.Base)
            .MaxBy(b => (b.Info is { } kind ? kind.InventoryWidth * kind.InventoryHeight : 1, b.Info?.InventoryHeight ?? 1));
        return (all, round, biggest);
    }

    // What the best base the character has would give, carried or put away. (A Broad Sword for Spirit, put in the stash for want of room, and gold farmed in
    // Nightmare for another from a shop; run4324 07:17:50-07:18:39, 28 December 2026.)
    private double OwnedPlan() => _runewords.BestFor(_reader.ReadInventory().Items
        .Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash && RunewordPlanner.IsPlain(i))).Max(p => (double?)p.Gain) ?? 0;

    // The town's vendors of weapons and armour: the smith, the potion seller (staves, wands and orbs: Akara, Ormus,
    // Jamella), Drognan (Lut Gholein's staves and orbs), and the gamblers' shops of plain gear (Elzix, Asheara, Anya).
    // (Anya's was named here and in no list, and never looked into: the one shop of Hell with claws. 30 December 2026.)
    private IEnumerable<MonsterId> GearVendors() => GearVendorsIn(_roles.Town).Where(Trades);

    // Whether the vendor is in their town yet: Anya only once freed.
    private bool Trades(MonsterId vendor) => TownNpcs.TradesAfter(vendor) is not { } quest || _reader.ReadQuests().GetValueOrDefault(quest).IsCompleted();

    /// <summary>The town's vendors of weapons and armour (out of town, as the old switch's default: the smith and the potion seller).</summary>
    public static IEnumerable<MonsterId> GearVendorsIn(AreaId town) =>
        TownNpcs.Of(town)?.GearShops ?? new[] { ShopService.SmithIn(town), ShopService.PotionVendor(town) }.Distinct();

    // An item's stats in a line, for the log.
    private static string Describe(Item item) =>
        StatWords.Bonuses(item);

    private List<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private List<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
