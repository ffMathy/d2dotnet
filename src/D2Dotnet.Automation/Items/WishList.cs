using System.Collections.Concurrent;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>What the wish list is worked out from: their plans, each the owner of its own part.</summary>
/// <param name="Reader">What the character has, the mercenary and the quests.</param>
/// <param name="Data">The item types and the runewords.</param>
/// <param name="Gear">What an item is worth to them and to the mercenary.</param>
/// <param name="Runewords">The runewords aimed at, their bases and the gems kept for sockets.</param>
/// <param name="Imbue">The item Charsi's imbue is for.</param>
/// <param name="Former">What the character wore before.</param>
/// <param name="Profiles">What their build keeps carried.</param>
/// <param name="Plan">The supplies the character travels with (asked on first use: the plan reads what the character carries).</param>
/// <param name="Field">Gold farming's no-potion rule.</param>
/// <param name="Player">Them, read anew.</param>
public sealed record WishSources(GameReader Reader, GameDatabase Data, GearEvaluator Gear, RunewordPlanner Runewords, IImbueBases Imbue, FormerGear Former,
    ICharacterProfileProvider Profiles, Lazy<IRestockPlan> Plan, FieldMode Field, Func<MainPlayer> Player)
{
    /// <summary>The crafts worth making in the Horadric Cube; null: none is made.</summary>
    public CraftPlanner? Crafts { get; init; }
}

/// <summary>
/// The wish list over their plans: nothing is decided here that a plan decides, it is only asked in one place. Their quest items,
/// tomes and cube; the keys, potions and scrolls of the restock plan; runes and gems; the best base for each runeword their
/// runes make, and the item for Charsi's imbue; what the character or the mercenary would wear, now or within ten levels; what the character
/// wore before; good charms; unique and set items until the stash gives the worst of them up.
/// </summary>
public sealed partial class WishList : IWishList, IGameLifecycleHandler
{
    /// <summary>Gear is kept for later when the character can wear it within this many levels (a day's play at the most).</summary>
    public const int LevelsAhead = 10;

    // What gear for later must add over what is worn now: as a runeword is worth making.
    private const double WorthWaitingFor = RunewordPlanner.WorthMaking;

    // Keys beyond a full stack's worth are clutter. (Three stacks, 34 keys, took three cells. Kept until twelve are, not the
    // first stack only: two single keys picked up, unmerged, one was sold, and with it the next locked chest.)
    private const int KeysWanted = 12, ABeltColumn = 4;

    // With no stacking tabs, the gems carried for the cube's rejuvenations; and the rejuvenations kept while none is drunk.
    private const int GemsWanted = 2, RejuvenationsWhileFarming = 2;

    // What was answered is kept while what it was worked out from stays the same, this long at most (a quest done).
    private static readonly TimeSpan AnswersFor = TimeSpan.FromSeconds(10);

    private readonly WishSources _of;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<UnitId, Wish> _reasons = new();
    private readonly Dictionary<Asked, Wish?> _answers = [];
    private (int Stamp, DateTimeOffset At)? _answered;
    private IReadOnlyList<RunewordPlan>? _ownBases;
    private IReadOnlyList<RunewordPlan> _aimed = [];
    private volatile IReadOnlyList<OpenWish> _open = [];

    /// <summary>The wish list over <paramref name="sources"/>.</summary>
    /// <param name="sources">Their plans.</param>
    /// <param name="time">How long an answer is kept.</param>
    /// <param name="logger">The log lines: a wish added, a wish met.</param>
    public WishList(WishSources sources, TimeProvider time, ILogger<WishList>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(time);
        (_of, _time) = (sources, time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>True when the stash's gems and runes tabs take a gem (then any number of them is wanted); null: they do not.</summary>
    public Func<bool>? GemsStack { get; init; }

    /// <summary>
    /// The unique and set items, former and later gear, the stash gave up for better ones (the stash service's, to be sold):
    /// wanted no more, unless they have become of use since. Null: none was.
    /// </summary>
    public Func<Item, bool>? GivenUp { get; init; }

    /// <summary>The best outfit of all the character has: what is part of it, now or soon, is wanted. Null: not asked.</summary>
    public IOutfits? Outfits { get; init; }

    /// <inheritdoc/>
    public IReadOnlyDictionary<UnitId, Wish> Reasons => _reasons;

    /// <inheritdoc/>
    public IReadOnlyList<OpenWish> Open => _open;

    /// <inheritdoc/>
    public Wish? For(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var now = Fresh();
        var asked = new Asked(item.Id, item.Class, PlaceOf(item), item.IsIdentified, item.Stats.Count, item.Stats.Sum(s => (long)s.Value * ((int)s.Id + 1)), GivenUp?.Invoke(item) == true);
        if (!_answers.TryGetValue(asked, out var wish))
            _answers[asked] = wish = Judge(item, now);
        if (wish is null)
            _reasons.TryRemove(item.Id, out _);
        else if (!RunewordPlanner.IsPlanned(item))
            _reasons[item.Id] = wish;
        return wish;
    }

    /// <inheritdoc/>
    public int Needed(ItemId rune) =>
        _aimed.Concat(_of.Runewords.AimedAt is { } countess ? [countess.Plan] : []).DistinctBy(p => p.Runeword.Key).Sum(p => p.Runeword.Runes.Count(r => r == rune));

    /// <summary>
    /// The runeword base rule alone: whether <paramref name="item"/> is wanted as a runeword's base (the gear rules ask it of
    /// every item, so it asks nothing of them in turn).
    /// </summary>
    public bool IsWantedBase(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return BaseWish(item, Fresh()) is not null;
    }

    // ---- What an item is wanted for ----

    // What every answer is worked out from, read once.
    private sealed record Now(IReadOnlyList<Item> Items, MainPlayer Character, IReadOnlyList<Item> Worn, Monster? Mercenary, IReadOnlyList<Item> Wears, int Stamp)
    {
        public IEnumerable<Item> Carried => Items.Where(i => i.Location == ItemLocation.Inventory);

        // What Charsi's imbue is for, asked once for all the items judged by this read.
        public required Lazy<UnitId?> ForCharsi { get; init; }

        // The potions wanted for the cube's rejuvenations (three of each go into one): the plan reads what the character carries for it.
        public required Lazy<int> ForCube { get; init; }

        // The weapon and shield among what the character has that are better together than what the character holds.
        public required Lazy<IReadOnlyList<Item>> Pair { get; init; }
    }

    // As read a moment ago; the answers kept are forgotten once anything they were worked out from has changed. (Every item
    // the character has is asked about, one after another: their inventory read anew for each was a second of standing with a full stash.)
    private Now Fresh()
    {
        if (_read is not { } read || _time.GetUtcNow() - read.At >= ReadFor)
            _read = read = (_time.GetUtcNow(), ReadNow());
        var now = read.Now;
        if (_answered is not { } answered || answered.Stamp != now.Stamp || _time.GetUtcNow() - answered.At > AnswersFor)
        {
            _answers.Clear();
            (_ownBases, _answered) = (null, (now.Stamp, _time.GetUtcNow()));
        }

        return now;
    }

    // An item as it was asked about, whichever read it comes from.
    private readonly record struct Asked(UnitId Id, ItemId Class, ItemLocation Place, bool Identified, int Stats, long Sum, bool GivenUp);

    // Gear is worth the same in their bag and in the stash: carried from one to the other nothing is judged anew. (A plain piece
    // not: Charsi's imbue is for one the character carries.)
    private ItemLocation PlaceOf(Item item) =>
        item.Location == ItemLocation.Stash && _of.Gear.SlotOf(item) != GearSlot.None && !RunewordPlanner.IsPlain(item) ? ItemLocation.Inventory : item.Location;

    private static readonly TimeSpan ReadFor = TimeSpan.FromMilliseconds(200);

    private (DateTimeOffset At, Now Now)? _read;

    private Now ReadNow()
    {
        var items = _of.Reader.ReadInventory().Items;
        var character = _of.Player();
        // (Dead or out of sight, the mercenary still wants what they wanted: their body is gone from memory, and what they wear with it.)
        (Monster? Mercenary, IReadOnlyList<Item> Wears) them = _of.Runewords.MercenaryOf(character.Name, items);
        var stamp = new HashCode();
        // (By id: the order they are read in is no change.)
        foreach (var i in items.OrderBy(i => i.Id.Value))
        {
            if (i.Location is ItemLocation.Ground or ItemLocation.Vendor)
                continue;
            stamp.Add(i.Id);
            stamp.Add(PlaceOf(i));
            stamp.Add(GivenUp?.Invoke(i) == true);
            stamp.Add(i.IsIdentified);
        }

        stamp.Add(character.Level);
        stamp.Add(character.BaseStats.GetValue(StatId.Strength));
        stamp.Add(character.BaseStats.GetValue(StatId.Dexterity));
        stamp.Add(_of.Gear.Needs(character).Resist);
        stamp.Add(_of.Field.NoPotions);
        stamp.Add(them.Mercenary?.Id);
        var worn = items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        return new Now(items, character, worn, them.Mercenary, them.Wears ?? [], stamp.ToHashCode()) {
            ForCharsi = new(() => _of.Imbue.ForCharsi()?.Id),
            ForCube = new(() => !_of.Field.NoPotions && _of.Plan.Value.WantsCubeRejuvenation(toBuy: false) ? 3 * Math.Max(0, _of.Plan.Value.Rejuvenations - _of.Plan.Value.RejuvenationsCarried()) : 0),
            Pair = new(() => _of.Gear.PairOfHands(character, worn, items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash))),
        };
    }

    private Wish? Judge(Item item, Now now)
    {
        // (The Pandemonium keys, organs and essences: kept like quest items, but for the event, not for a quest.)
        if (item.IsCollectible)
            return new Wish(WishKind.Quest, "kept for the Pandemonium event");
        if (item.IsQuestItem)
            // (Not a second of one the character holds: the game gives none, Inventory.HoldsAnother.)
            return item.Location == ItemLocation.Ground && new Inventory { Items = now.Items }.HoldsAnother(item)
                ? null : new Wish(WishKind.Quest, "needed for a quest");
        if (item.Class is ItemId.TomeOfIdentify or ItemId.TomeOfTownPortal or ItemId.HoradricCube)
            return new Wish(WishKind.Tool, "always carried");
        if (SupplyWish(item, now) is { } supply)
            return supply;
        if (item.IsPotion || item.Class is ItemId.Gold or ItemId.Key or ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal)
            return null;
        if (KeepPolicy.IsRune(item))
            return new Wish(WishKind.Rune, RuneReason(item.Class));
        if (CubeRecipes.IsGem(item.Class))
            return GemWish(item, now);
        // (What the character and the mercenary wear is theirs as long as they wear it.)
        if (item.Location == ItemLocation.Equipped)
            return new Wish(WishKind.Gear, "the character wears it");
        if (item.Location == ItemLocation.Mercenary)
            return new Wish(WishKind.MercenaryGear, "the mercenary wears it");
        if (GearWish(item, now) is { } gear)
            return gear;
        if (BaseWish(item, now) is { } @base)
            return @base;
        if (now.ForCharsi.Value == item.Id || _of.Imbue.Best([item]) is not null)
            return new Wish(WishKind.Imbue, "for Charsi to imbue");
        // (Only as many as leave a 4x4 block of the bag free, the best first: a bag full of charms had no room for loot.)
        if (item.IsIdentified && CharmRules.IsKept(_of.Data, _of.Gear, item, now.Items, now.Character))
            return new Wish(WishKind.Charm, "its magic helps them while the character carries it");
        if (GivenUp?.Invoke(item) == true)
            return null;
        if (LaterWish(item, now) is { } later)
            return later;
        // (A fine shield waits for its sword.)
        if (item.IsIdentified && Outfits?.Keeps(item) == true)
            return new Wish(WishKind.LaterGear, "part of the best the character will wear together, in a few levels or with another piece beside it");
        if (_of.Crafts?.For(item, now.Items) is { } craft)
            return new Wish(WishKind.Craft, $"for crafting {craft.Words}");
        if (_of.Crafts?.MayYetWant(item, now.Items) == true)
            return new Wish(WishKind.Craft, "for a craft of the Horadric Cube, should one be worth making");
        if (_of.Former.Holds(item))
            return new Wish(WishKind.FormerGear, $"worn before: kept until the character has gained {FormerGear.LevelsOfProof} levels without it");
        return KeepPolicy.IsTreasure(item)
            ? new Wish(WishKind.Treasure, item.IsIdentified ? $"a {(item.Quality == ItemQuality.Set ? "set" : "unique")} item, kept while the stash has room" : "not identified yet")
            : null;
    }

    private Wish? SupplyWish(Item item, Now now)
    {
        var plan = _of.Plan.Value;
        // The strongest first, the others after: the number wanted is counted off from there.
        bool AmongTheBest(Func<Item, bool> kind, int wanted) =>
            kind(item) && now.Carried.Count(i => i.Id != item.Id && kind(i) && (i.Class > item.Class || (i.Class == item.Class && i.Id.Value < item.Id.Value))) < wanted;
        if (item.Class == ItemId.Key)
        {
            int Size(Item key) => key.GetStat(StatId.Quantity) ?? 1;
            var before = now.Carried.Where(k => k.Class == ItemId.Key && k.Id != item.Id && (Size(k) > Size(item) || (Size(k) == Size(item) && k.Id.Value < item.Id.Value))).Sum(Size);
            return before < KeysWanted ? new Wish(WishKind.Key, "keys for the locked chests") : null;
        }

        if (item.IsAntidotePotion)
            return AmongTheBest(i => i.IsAntidotePotion, plan.Antidotes()) ? new Wish(WishKind.Supply, "against poison") : null;
        if (item.IsThawingPotion)
            return AmongTheBest(i => i.IsThawingPotion, plan.Thawings()) ? new Wish(WishKind.Supply, "against a boss's cold") : null;
        if (item.IsStaminaPotion)
            return AmongTheBest(i => i.IsStaminaPotion, Town.RestockService.StaminaPotions) ? new Wish(WishKind.Supply, "for a long run") : null;
        if (item.IsRejuvenationPotion)
            return !_of.Field.NoPotions || AmongTheBest(i => i.IsRejuvenationPotion, RejuvenationsWhileFarming) ? new Wish(WishKind.Supply, "for when the character is nearly dead") : null;
        if (item.IsHealingPotion || item.IsManaPotion)
        {
            if (item.Location == ItemLocation.Belt)
                return new Wish(WishKind.Supply, "drunk from the belt");
            var forCube = now.ForCube.Value;
            // (A gold hunt takes no more of them, and keeps those already carried: five healing and four mana potions sold at half
            // their price for a hunt, and twelve bought again right after it, run3870 20:07:51-20:10:09, 22 December 2026. What a
            // find needs their room for they give way to all the same: WantedGuard.IsSparePotion.)
            var spare = _of.Field.NoPotions && item.Location != ItemLocation.Inventory ? 0 : item.IsHealingPotion ? plan.SpareHealing : plan.SpareMana;
            bool OfItsKind(Item i) => item.IsHealingPotion ? i.IsHealingPotion : i.IsManaPotion;
            // (The spares go up and down by a column of the belt with what was drunk of late: seven Super Mana Potions bought at 1,000 at 20:46:39 and four of them sold at 500
            // at 20:48:17, the quarter of an hour they were counted by over; run4277, 27 December 2026. One as strong as any carried is kept that much longer.)
            if (item.Location == ItemLocation.Inventory && !now.Carried.Any(i => OfItsKind(i) && i.Class > item.Class))
                spare += ABeltColumn;
            if (AmongTheBest(OfItsKind, spare + forCube))
                return new Wish(WishKind.Supply, forCube > 0 ? "for a rejuvenation potion from the Horadric Cube" : "a spare for the belt");
            return null;
        }

        if (item.Class is ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal)
            return KeepPolicy.IsLooseScroll(item, now.Carried, full: false) ? null : new Wish(WishKind.Supply, "read, while the character has no tome for it");
        return null;
    }

    private string RuneReason(ItemId rune) =>
        _aimed.FirstOrDefault(p => p.Runeword.Runes.Contains(rune)) is { } plan ? $"for {Whose(plan)}" : "for a runeword, or three of them for a better rune in the Horadric Cube";

    private Wish? GemWish(Item gem, Now now)
    {
        if (_of.Runewords.KeepsGem(gem.Class))
            return new Wish(WishKind.Gem, "for sockets from the Horadric Cube");
        if (_of.Crafts?.KeepsGem(gem.Class) == true && _of.Crafts.For(gem, now.Items) is { } craft)
            return new Wish(WishKind.Gem, $"for crafting {craft.Words}");
        if (!gem.IsChippedGem && !gem.IsStandardGem)
            return new Wish(WishKind.Gem, "for the Horadric Cube");
        return GemsStack?.Invoke() == true
               || now.Carried.Count(i => i.Id != gem.Id && (i.IsChippedGem || i.IsStandardGem)
                   && ((i.IsStandardGem && !gem.IsStandardGem) || (i.IsStandardGem == gem.IsStandardGem && i.Id.Value < gem.Id.Value))) < GemsWanted
            ? new Wish(WishKind.Gem, "for a rejuvenation potion from the Horadric Cube")
            : null;
    }

    // The best base for each runeword, for them and for the mercenary: one is enough (two where the cube's roll decides).
    private Wish? BaseWish(Item item, Now now)
    {
        if (!RunewordPlanner.IsPlain(item) || !_of.Runewords.IsWorthyBase(item) || _of.Runewords.WantedIn(item) is not { } plan)
            return null;
        _ownBases ??= OwnBases(now);
        var own = now.Items.Any(i => i.Id == item.Id && i.Location is not (ItemLocation.Ground or ItemLocation.Vendor));
        var better = _ownBases.Where(p => p.Base.Id != item.Id && p.Runeword.Key == plan.Runeword.Key && p.ForMercenary == plan.ForMercenary
            && (p.Gain > plan.Gain || (p.Gain >= plan.Gain && (!own || p.Base.Id.Value < item.Id.Value))));
        return better.Sum(p => p.Chance) >= 1 ? null : new Wish(WishKind.Base, $"a base for {Whose(plan)}");
    }

    private List<RunewordPlan> OwnBases(Now now) =>
        [.. now.Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.Cube
            && RunewordPlanner.IsPlain(i) && i.Info?.MaxSockets > 0).Select(_of.Runewords.WantedIn).OfType<RunewordPlan>()];

    private static string Whose(RunewordPlan plan) => $"{(plan.ForMercenary ? "the mercenary's" : "their")} {plan.Runeword.Name}";

    private Wish? GearWish(Item item, Now now)
    {
        var gear = _of.Gear;
        // (Not seen yet since the bot started, the mercenary cannot be asked: a runeword is kept until they are. 15 December 2026,
        // 20:03: Hustle made for them three minutes before, sold 26 s after a restart, before they had come into sight.)
        if (now.Mercenary is null && item.IsRuneword && now.Items.Any(i => i.Location == ItemLocation.Mercenary))
            return new Wish(WishKind.Gear, "perhaps the mercenary's, who has not been seen yet");
        var forThem = now.Mercenary is { } mercenary && gear.IsMercenaryUpgrade(item, mercenary, now.Wears);
        if (gear.SlotOf(item) is not GearSlot.None)
        {
            // ("Better" is what the wearing asks: the best of all the character owns, their charms counted. 15 December
            // 2026: two resistance rings kept for hours as "better than what the character wears", +6 and +2 by the worn set alone, never put
            // on: with their charms their fire resistance was at its cap, and the outfit was worse by 2.3 without their Energy ring.)
            if (item.IsIdentified && Outfits?.Best().Holds(item.Id) == true)
                return new Wish(WishKind.Gear, "better than what the character wears");
            if (gear.IsWorthRepairing(item, now.Character, now.Worn))
                return new Wish(WishKind.Gear, "better than what the character wears, once it is repaired");
            // Anything the character can wear for a slot whose worn item is broken: a broken one gives nothing. (Magic Heavy Boots left
            // lying twice for want of room while their ethereal Heavy Boots were broken, run3745 23:24:48 and 23:26:19, 20
            // December 2026.)
            if (!KeepPolicy.IsBroken(item) && gear.SlotOf(item) is var slot && now.Worn.Any(w => KeepPolicy.IsBroken(w) && gear.SlotOf(w) == slot)
                && gear.CanWear(now.Character, item))
                return new Wish(WishKind.Gear, "to wear instead of the broken one");
            // (A weapon and a shield better together than the staff the character holds, each nothing beside it alone; a set's items too.)
            var owned = now.Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash && i.Id != item.Id).Append(item).ToList();
            var pair = now.Items.Contains(item, ReferenceEqualityComparer.Instance) && item.Location is ItemLocation.Inventory or ItemLocation.Stash
                ? now.Pair.Value : gear.PairOfHands(now.Character, now.Worn, owned);
            if (pair.Any(p => p.Id == item.Id))
                return new Wish(WishKind.Gear, "a weapon and a shield, better together than what the character holds");
            if (item.Quality == ItemQuality.Set && gear.SetGroup(now.Character, now.Worn, owned).Any(p => p.Id == item.Id))
                return new Wish(WishKind.Gear, "better than what the character wears together with the rest of its set");
        }

        if (forThem)
            return new Wish(WishKind.MercenaryGear, "better than what the mercenary wears");
        // (Stage 47: a spare quiver for their bow, the wand waiting for their weapon swap.)
        if (WeaponSkills.Keeps(_of.Data, now.Items, item))
            return new Wish(WishKind.Gear, "the ammunition their weapon shoots");
        if (SwapCurses.Keeps(_of.Profiles.For(now.Character), now.Character, item))
            return new Wish(WishKind.Gear, "its charges, for their weapon swap");
        // (With no mercenary there to ask, a runeword the character could wear waits for them.)
        if (item.IsRuneword && gear.SlotOf(item) != GearSlot.None && !TownSeller.RunewordOfNoUse(gear.CanWear(now.Character, item), upgrade: false, now.Mercenary is null ? null : forThem))
            return new Wish(WishKind.MercenaryGear, "a runeword the next mercenary may wear");
        return null;
    }

    // ---- Gear for later ----

    private Wish? LaterWish(Item item, Now now)
    {
        if (LaterWorth(item, now) is not { } worth)
            return null;
        // (One for each slot, the best.)
        var rivals = now.Items.Where(i => i.Id != item.Id && i.Location is ItemLocation.Inventory or ItemLocation.Stash && GivenUp?.Invoke(i) != true
            && _of.Gear.SlotOf(i) == _of.Gear.SlotOf(item));
        if (rivals.Any(r => LaterWorth(r, now) is { } other && other.ForMercenary == worth.ForMercenary
                && (other.Gain > worth.Gain || (other.Gain >= worth.Gain && r.Id.Value < item.Id.Value))))
            return null;
        return new Wish(WishKind.LaterGear, (worth.ForMercenary ? "better than what the mercenary wears" : "better than what the character wears") + ", in a few levels");
    }

    // The Dexterity their build gives them by then: what the character has, or its targets on the way (an Amazon's; a Sorceress's has none).
    private int DexterityAhead(MainPlayer character) =>
        (_of.Profiles.For(character).AsPlayed(character).Plan is { } plan ? plan.Stats.Concat(plan.AfterRespec?.Stats ?? []) : [])
            .Where(t => t.Stat == StatId.Dexterity && t.FromLevel <= character.Level + LevelsAhead).Select(t => t.UpTo)
            .Append(character.BaseStats.GetValue(StatId.Dexterity) ?? 0).Max();

    // Whether the character can have what the item asks by then: the points that may go to gear for Strength and Dexterity together (as
    // many as the outfits count on), and the Dexterity their build gives them anyway.
    private bool InReach(Item item, Now now)
    {
        var (strength, dexterity) = (now.Character.BaseStats.GetValue(StatId.Strength) ?? 0, now.Character.BaseStats.GetValue(StatId.Dexterity) ?? 0);
        return Math.Max(0, GearEvaluator.RequiredStrength(item) - strength) + Math.Max(0, GearEvaluator.RequiredDexterity(item) - Math.Max(dexterity, DexterityAhead(now.Character)))
            <= GearEvaluator.PointsToCome(now.Character, OutfitPlanner.LevelsAhead);
    }

    // (The mercenary: every hireling gains one or more of Strength and Dexterity each level, hireling.txt's 8 to 15 eighths.)
    // What an item the character (or the mercenary) cannot wear yet adds once worn, and whose it is; null: nothing, or not soon.
    private (double Gain, bool ForMercenary)? LaterWorth(Item item, Now now)
    {
        var gear = _of.Gear;
        if (!item.IsIdentified || item.IsQuestItem || gear.RequiredLevel(item, now.Character.Class) is not { } level || KeepPolicy.IsBroken(item))
            return null;
        if (gear.SlotOf(item) != GearSlot.None && gear.IsForClass(item, now.Character.Class) && !gear.CanWear(now.Character, item, now.Worn) && level <= now.Character.Level + LevelsAhead
            && InReach(item, now)
            && gear.Gain(item, now.Character, now.Worn) is { } gain && gain >= WorthWaitingFor)
            return (gain, false);
        if (now.Mercenary is not { } them || gear.MercenarySlotOf(item, them.Class) is var slot && slot == GearSlot.None || gear.MercenaryMayWear(them, item)
            || gear.RequiredLevel(item, null) > (them.GetStat(StatId.Level) ?? 0) + LevelsAhead
            || GearEvaluator.RequiredStrength(item) > (them.GetStat(StatId.Strength) ?? int.MaxValue - LevelsAhead) + LevelsAhead
            || GearEvaluator.RequiredDexterity(item) > (them.GetStat(StatId.Dexterity) ?? int.MaxValue - LevelsAhead) + LevelsAhead
            || gear.MercenaryScore(item) is not { } score)
            return null;
        var worn = now.Wears.Where(w => gear.MercenarySlotOf(w, them.Class) == slot).Select(w => gear.MercenaryScore(w) ?? 0).DefaultIfEmpty(0).Max();
        return score - worn >= WorthWaitingFor ? (score - worn, true) : null;
    }

    // ---- What the character is still looking for ----

    /// <inheritdoc/>
    public void Refresh()
    {
        _read = null;
        var now = Fresh();
        var plans = _of.Runewords.Wanted();
        // (The runeword worth most to them, and to them: one base each is looked for at a time.)
        _of.Crafts?.Refresh();
        _aimed = [.. plans.Where(p => !p.ForMercenary).Take(1).Concat(plans.Where(p => p.ForMercenary).Take(1))];
        var open = new List<OpenWish>();
        _ownBases = OwnBases(now);
        // (Of the runeword whose runes are hunted too: one without the other makes nothing.)
        foreach (var plan in _aimed.Concat(_of.Runewords.AimedAt is { } hunted ? [hunted.Plan] : []).DistinctBy(p => (p.Runeword.Key, p.ForMercenary)).Where(p => !_ownBases.Any(b => b.Runeword.Key == p.Runeword.Key && b.ForMercenary == p.ForMercenary)))
            open.Add(new OpenWish(WishKind.Base, $"a {plan.Base.Info?.Name ?? plan.Base.Class.ToString()} with {plan.Runeword.Runes.Count} sockets, or the like", $"for {Whose(plan)}"));
        if (_of.Runewords.AimedAt is { } countess)
        {
            var owned = _of.Runewords.OwnedRunes(now.Items);
            foreach (var rune in countess.Plan.Runeword.Runes.GroupBy(r => r).Select(g => (Rune: g.Key, Missing: g.Count() - owned.GetValueOrDefault(g.Key))).Where(r => r.Missing > 0))
                open.Add(new OpenWish(WishKind.Rune, $"{rune.Rune.ToString().Replace("Rune", "", StringComparison.Ordinal)} rune", $"for {Whose(countess.Plan)}", rune.Missing));
        }

        if (Outfits?.Waiting() is { } waiting)
            // (The character may well wear that piece now, held by a lesser one that the points would free.)
            open.Add(new OpenWish(WishKind.LaterGear, waiting.Lacks, $"for a better outfit with {waiting.For}"));
        if ((_of.Reader.ReadQuests().GetValueOrDefault(QuestId.Act1ToolsOfTheTrade) & QuestStatus.RewardPending) != 0 && _of.Imbue.ForCharsi() is null)
            open.Add(new OpenWish(WishKind.Imbue, "a plain helm, gloves, belt or boots", "for Charsi to imbue"));
        // (The best craft that lacks something: one at a time, as the runewords' bases.)
        if (_of.Crafts is { } crafts && crafts.Missing(now.Items).FirstOrDefault() is { Plan: { } next } lacks)
        {
            foreach (var (missing, what) in new[]
                     {
                         (lacks.Base, next.BaseWords), (lacks.Jewel, "a jewel"), (lacks.Gem, $"a {_of.Data.Items.Find(next.Recipe.Gem)?.Name}"),
                     })
            {
                if (missing)
                    open.Add(new OpenWish(WishKind.Craft, what, $"for crafting {next.Words}"));
            }
        }

        var plan2 = _of.Plan.Value;
        var keys = now.Carried.Where(i => i.Class == ItemId.Key).Sum(k => k.GetStat(StatId.Quantity) ?? 1);
        if (keys < plan2.MinKeys)
            open.Add(new OpenWish(WishKind.Key, "keys", "for the locked chests", plan2.MinKeys - keys));
        if (!_of.Field.NoPotions && plan2.Rejuvenations - plan2.RejuvenationsCarried() is > 0 and var rejuvenations)
            open.Add(new OpenWish(WishKind.Supply, "rejuvenation potions", "for when the character is nearly dead", rejuvenations));
        foreach (var added in open.Where(o => !_open.Any(b => b.What == o.What && b.Reason == o.Reason)))
            Log(_logger, $"On their wish list now: {(added.Count > 1 ? $"{added.Count} " : "")}{added.What}, {added.Reason}.");
        foreach (var met in _open.Where(o => !open.Any(b => b.What == o.What && b.Reason == o.Reason)))
            Log(_logger, $"Off their wish list: {met.What}, {met.Reason}.");
        _open = open;
        // (Each thing the character has judged again, for the panel; what has left their hands is forgotten.)
        _answered = null;
        foreach (var gone in _reasons.Keys.Except(now.Items.Select(i => i.Id)).ToList())
            _reasons.TryRemove(gone, out _);
        foreach (var item in now.Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.Cube))
        {
            var before = _reasons.GetValueOrDefault(item.Id);
            if (For(item) is { } wish && wish != before && wish.Kind is WishKind.Base or WishKind.Imbue or WishKind.LaterGear)
                Log(_logger, $"Kept: the {WantedGuard.NameOf(item)}, {wish.Reason}.");
        }
    }

    // ---- The game scope ----

    /// <inheritdoc/>
    public int Order => 0;

    /// <inheritdoc/>
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc/>
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        // (Unit ids are another game's items. What is looked for is theirs, not the game's: kept.)
        _reasons.Clear();
        _answers.Clear();
        (_answered, _read) = (null, null);
        return default;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
