using System.Collections.Immutable;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// The best outfit of all there is (<see cref="IOutfits"/>), their own by their build's needs and the mercenary's by theirs: what each
/// piece is worth comes from <see cref="GearEvaluator"/>, the search from <see cref="OutfitSolver"/>. Answers are kept until the
/// items, their level, their points or their skills change.
/// </summary>
public sealed partial class OutfitPlanner : IOutfits, IGameLifecycleHandler
{
    /// <summary>How many levels on a piece is still kept for.</summary>
    public const int LevelsAhead = 5;

    // What a piece already worn is worth more than its like: no swapping for nothing (the old rule's margin of 1).
    private const double Worn = 1;

    // Anything in an empty place beats none.
    private const double Filled = 0.5;

    // A purchase worth making: what a runeword worth making adds, and a point for each so much gold.
    private const double WorthBuying = RunewordPlanner.WorthMaking;
    private const double GoldAPoint = 1_000;

    private const int MostKept = 64;

    private static readonly ImmutableArray<GearSlot> OnePiece = [GearSlot.Head, GearSlot.Torso, GearSlot.Gloves, GearSlot.Feet, GearSlot.Belt, GearSlot.Neck];

    private readonly GearEvaluator _gear;
    private readonly GameDatabase _data;
    private readonly ICharacterProfileProvider _profiles;
    private readonly GameReader _reader;
    private readonly Func<MainPlayer> _player;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Outfit> _known = new(StringComparer.Ordinal);

    /// <summary>The outfits over what <paramref name="reader"/> reads.</summary>
    /// <param name="reader">What the character owns and wears, and the mercenary.</param>
    /// <param name="data">The item kinds, the sets.</param>
    /// <param name="gear">What a piece is worth to them and to the mercenary.</param>
    /// <param name="profiles">What each class holds in its hands.</param>
    /// <param name="player">Them, read anew.</param>
    /// <param name="time">The time (how long what was read last is used again).</param>
    public OutfitPlanner(GameReader reader, GameDatabase data, GearEvaluator gear, ICharacterProfileProvider profiles, Func<MainPlayer> player, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(time);
        (_reader, _data, _gear, _profiles, _player, _time) = (reader, data, gear, profiles, player, time);
    }

    /// <inheritdoc/>
    public Outfit Best()
    {
        var (player, items) = Now();
        return Best(player, items);
    }

    /// <inheritdoc/>
    public OutfitGain Adds(params IReadOnlyList<Item> pieces)
    {
        var (player, items) = Now();
        return Adds(pieces, player, items);
    }

    /// <inheritdoc/>
    public bool Keeps(Item item)
    {
        var (player, items) = Now();
        return Keeps(item, player, items);
    }

    /// <inheritdoc/>
    public OutfitPurchase? BestBuy(IReadOnlyList<OutfitOffer> offers, long gold)
    {
        var (player, items) = Now();
        return BestBuy(offers, gold, player, items);
    }

    /// <inheritdoc/>
    public OutfitGain? AddsForMercenary(params IReadOnlyList<Item> pieces) =>
        _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0) is { } mercenary
            ? AddsForMercenary(pieces, mercenary, _player(), _reader.ReadInventory().Items)
            : null;

    /// <inheritdoc/>
    public void Refuse(UnitId piece)
    {
        lock (_lock)
        {
            _refused.Add(piece);
            _known.Clear();
            _asked.Clear();
            _holding = null;
        }
    }

    /// <summary>The game would not let their wear it: left out of their outfits, in later games too, until the character has gained a level.</summary>
    /// <param name="piece">The piece, taken to its place and not let in.</param>
    /// <param name="player">Them.</param>
    public void RefuseAtLevel(Item piece, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(piece);
        ArgumentNullException.ThrowIfNull(player);
        Refusals.Add(player.Name ?? "", CharacterKey, player.Level, piece);
        lock (_lock)
            _known.Clear();
    }

    /// <summary>The mercenary would not wear it: left out of their outfits until they have gained a level.</summary>
    /// <param name="piece">The piece.</param>
    /// <param name="mercenary">Them.</param>
    /// <param name="player">Whose mercenary they are.</param>
    public void RefuseAtLevel(Item piece, Monster mercenary, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(piece);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(player);
        Refusals.Add(player.Name ?? "", MercenaryKey(mercenary), mercenary.GetStat(StatId.Level) ?? int.MaxValue, piece);
        lock (_lock)
            _known.Clear();
    }

    /// <summary>What the game would not let them or the mercenary wear (forgotten with the bot by default).</summary>
    public RefusedGear Refusals { get; init; } = new();

    /// <summary>Which of the items lie in the stash for a while only, to be carried again: their charms count as carried (null: none does).</summary>
    // (Smoke and an Enlightenment each better than the other, by 18 and by 12, and changed at three visits to town in a row: two Grand Charms parked for room at the one were carried
    // at the next, and the character's lightning resistance was at its cap with them; run4309 04:57:20, 05:01:05 and 05:03:01, 28 December 2026.)
    public Func<MainPlayer, IReadOnlyList<Item>, IReadOnlyList<Item>>? Parked { get; init; }

    // The character and their items, read again after a fifth of a second: the sale asks about every item carried, one after another.
    private (MainPlayer Player, IReadOnlyList<Item> Items) Now()
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            if (_read is not { } read || now - read.At > ReadFor)
                _read = read = (now, _player(), _reader.ReadInventory().Items);
            return (read.Player, read.Items);
        }
    }

    private static readonly TimeSpan ReadFor = TimeSpan.FromMilliseconds(200);

    private (DateTimeOffset At, MainPlayer Player, IReadOnlyList<Item> Items)? _read;
    private readonly HashSet<UnitId> _refused = [];

    /// <inheritdoc/>
    public int Order => 0;

    /// <inheritdoc/>
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc/>
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        // (The old game's unit ids are other items in the new one.)
        lock (_lock)
        {
            _known.Clear();
            _asked.Clear();
            _refused.Clear();
            _holding = null;
            _read = null;
        }

        return default;
    }

    /// <summary>The best outfit for them of <paramref name="items"/> (all the character owns: worn, carried, stashed, charms among them).</summary>
    /// <param name="player">Them.</param>
    /// <param name="items">The items; those not theirs to wear are passed over.</param>
    /// <param name="levelsAhead">As the character will be so many levels on, the points of those levels, and those the character has not spent, in what the gear asks.</param>
    public Outfit Best(MainPlayer player, IReadOnlyList<Item> items, int levelsAhead = 0)
    {
        ArgumentNullException.ThrowIfNull(player);
        // (Every item of the stash is asked about by the same read, one after another: not even the question is made up again.)
        var asked = new Question(player, items, _gear.Needs(player), levelsAhead);
        lock (_lock)
        {
            if (_asked.Find(a => a.Of.Same(asked)) is { Best: { } before })
                return before;
        }

        var best = Solve(CharacterWearer(player, items, levelsAhead, levelsAhead == 0 ? 0 : GearEvaluator.PointsToCome(player, levelsAhead)));
        lock (_lock)
        {
            if (_asked.Count >= QuestionsKept)
                _asked.RemoveAt(0);
            _asked.Add((asked, best));
        }

        return best;
    }

    /// <summary>Whether what the character wears is worth more with what lies on the weapon swap in hand, and what is in hand on the swap.</summary>
    /// <param name="player">Them.</param>
    /// <param name="items">The items; those worn and the charms carried are weighed.</param>
    internal bool IsBetterInOtherHands(MainPlayer player, IReadOnlyList<Item> items)
    {
        List<Item> worn = [.. items.Where(i => i.Location == ItemLocation.Equipped || i.Location == ItemLocation.Inventory && _gear.SlotOf(i) == GearSlot.None)];
        static Item Swapped(Item item) => item.Location != ItemLocation.Equipped ? item : item.Position.X switch
        {
            WeaponSkills.WeaponHand => item with { Position = item.Position with { X = WeaponSkills.SwapWeaponHand } },
            WeaponSkills.OtherHand => item with { Position = item.Position with { X = WeaponSkills.SwapOtherHand } },
            WeaponSkills.SwapWeaponHand => item with { Position = item.Position with { X = WeaponSkills.WeaponHand } },
            WeaponSkills.SwapOtherHand => item with { Position = item.Position with { X = WeaponSkills.OtherHand } },
            _ => item,
        };
        return Best(player, [.. worn.Select(Swapped)]).Worth > Best(player, worn).Worth;
    }

    // What was asked, by the very read it was asked of.
    private readonly record struct Question(MainPlayer Player, IReadOnlyList<Item> Items, GearNeeds Needs, int LevelsAhead)
    {
        public bool Same(Question other) =>
            ReferenceEquals(Items, other.Items) && ReferenceEquals(Player, other.Player) && ReferenceEquals(Needs, other.Needs) && LevelsAhead == other.LevelsAhead;
    }

    // (Now and a few levels on, for this read and the one before it.)
    private const int QuestionsKept = 4;

    private readonly List<(Question Of, Outfit? Best)> _asked = [];

    /// <inheritdoc/>
    public WaitingOutfit? Waiting()
    {
        var (player, items) = Now();
        return Waiting(player, items);
    }

    /// <summary>The outfit of <paramref name="items"/> a few of their points short of being worn, when those points are best spent on it (see <see cref="IOutfits.Waiting"/>).</summary>
    public WaitingOutfit? Waiting(MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(items);
        var now = Best(player, items);
        var price = _gear.PointWorth(player);
        WaitingOutfit? best = null;
        // (All their points to spend again, after a reset: what the outfit is worth beyond all it costs counts then, and every cheaper one is
        // weighed too. With 190 of them free an Amazon's 68 Strength and more went to a sword and a shield, run4154 08:36:50, 26 December 2026.)
        var reset = AfterReset(player);
        var points = GearEvaluator.PointsToCome(player, reset ? 0 : LevelsAhead);
        // (The most points first: when they win nothing, fewer do not. Then whether fewer win nearly as much.)
        for (var solved = 0; points > 0 && solved < (reset ? BudgetsAfterReset : LevelsAhead + 1); solved++)
        {
            var then = Solve(CharacterWearer(player, items, 0, points));
            if (then.Worth - now.Worth < WorthWaiting)
                break;
            var (strength, dexterity) = (then.Lacks.Sum(l => l.Short.Strength), then.Lacks.Sum(l => l.Short.Dexterity));
            points = reset ? strength + dexterity - 1 : points - GearEvaluator.PointsALevel;
            if (then.Lacks.Count == 0)
                continue;
            // The most for each point first, the greater one after it: a point of Dexterity put the Leadcrow back in Ysmira's hands, and all five
            // of level 13 went to a set 19 short instead (run3984 08:53:31, 24 December 2026).
            var gain = then.Worth - now.Worth - (strength + dexterity) * price;
            var rate = reset ? 1 : strength + dexterity;
            var bestRate = best is null ? 0 : reset ? best.Gain - (best.Strength + best.Dexterity) * price : best.Gain / (best.Strength + best.Dexterity) - price;
            if (gain >= WorthWaiting && gain / rate > bestRate)
                best = new WaitingOutfit(then, strength, dexterity, then.Worth - now.Worth)
                {
                    For = string.Join(" and ", then.Lacks.Select(l => l.For).DistinctBy(i => i.Id).Select(PossessiveOf)), Why = Difference(now, then),
                };
        }

        return best;

        string PossessiveOf(Item item) => _data.RunewordCatalog.MadeIn(item) is { } made ? $"the {item.Info?.Name?.Trim() ?? item.Class.ToString()}'s {made.Name}" : $"the {NameOf(item)}";
    }

    /// <summary>True when <paramref name="player"/> has more points to spend than a few levels give: those of a reset.</summary>
    internal static bool AfterReset(MainPlayer player) => (player.GetStat(StatId.StatPoints) ?? 0) > LevelsAhead * GearEvaluator.PointsALevel;

    // The outfits weighed after a reset, each cheaper than the one before.
    private const int BudgetsAfterReset = 12;

    // Points are not got back: an outfit is worth them when it adds this much beyond what they give in Vitality.
    private const double WorthWaiting = RunewordPlanner.WorthMaking;

    /// <summary>What <paramref name="pieces"/> add for them to what can be made of <paramref name="items"/>.</summary>
    public OutfitGain Adds(IReadOnlyList<Item> pieces, MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(items);
        // (Their own list itself when the pieces are none of theirs, a shop's goods: its best outfit is then asked of the same
        // read for every piece, and found once (Best keeps it by the list). A new list each time searched it anew for each
        // of 53 goods, 0.2 to 0.6 s a shop with none worth it, 17 December 2026.)
        IReadOnlyList<Item> others = items.Any(i => pieces.Any(p => p.Id == i.Id)) ? [.. items.Where(i => pieces.All(p => p.Id != i.Id))] : items;
        var without = Best(player, others);
        return Compared(pieces, without, Best(player, [.. others, .. pieces.Select(Had)]));
    }

    /// <summary>Whether <paramref name="item"/> is to be kept for them (see <see cref="IOutfits.Keeps"/>).</summary>
    public bool Keeps(Item item, MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(items);
        if (_gear.SlotOf(item) == GearSlot.None || !_gear.IsForClass(item, player.Class))
            return false;
        var all = items.Any(i => i.Id == item.Id) ? items : [.. items, Had(item)];
        if (Best(player, all).Holds(item.Id))
            return true;
        var soon = Best(player, all, LevelsAhead);
        if (soon.Holds(item.Id))
            return true;
        // (The shield beside the sword the character has not found yet.)
        return _gear.SlotOf(item) == GearSlot.Shield && soon.Pieces.All(p => _gear.SlotOf(p) != GearSlot.Shield) && soon.OffHandWeapon is null
            && Best(player, [.. all.Where(i => _gear.SlotOf(i) != GearSlot.Weapon)], LevelsAhead).Holds(item.Id);
    }

    /// <summary>The best buy of <paramref name="offers"/> (see <see cref="IOutfits.BestBuy"/>).</summary>
    public OutfitPurchase? BestBuy(IReadOnlyList<OutfitOffer> offers, long gold, MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(offers);
        var affordable = offers.Where(o => o.Price <= gold && _gear.SlotOf(o.Item) != GearSlot.None).ToList();
        if (affordable.Count == 0)
            return null;
        var single = affordable.Select(o => Purchase([o])).Where(p => p.Gain.Gain > 0).ToList();
        // Two together: what goes in the two hands, and of the rest the pieces of one set; anything else adds up by itself.
        var pairs = from a in affordable
                    from b in affordable
                    where a.Item.Id.Value != b.Item.Id.Value && a.Price + (long)b.Price <= gold && Together(a.Item, b.Item)
                    select Purchase([a, b]);
        return single.Concat(pairs).Where(p => p.Gain.Gain >= WorthBuying && p.Items.All(i => p.Gain.With.Holds(i.Id)))
            .OrderByDescending(p => p.Gain.Gain - p.Price / GoldAPoint).FirstOrDefault(p => p.Gain.Gain * GoldAPoint > p.Price);

        OutfitPurchase Purchase(IReadOnlyList<OutfitOffer> bought)
        {
            IReadOnlyList<Item> pieces = [.. bought.Select(b => b.Item)];
            return new OutfitPurchase(pieces, bought.Sum(b => b.Price), Adds(pieces, player, items));
        }

        bool Together(Item a, Item b) => (_gear.SlotOf(a) == GearSlot.Weapon && _gear.SlotOf(b) == GearSlot.Shield)
            || (a.Id.Value < b.Id.Value && SetOf(a) is { } set && set == SetOf(b));
    }

    /// <summary>What <paramref name="pieces"/> add for the mercenary to what can be made of what they wear and what the character leaves of <paramref name="items"/>.</summary>
    public OutfitGain AddsForMercenary(IReadOnlyList<Item> pieces, Monster mercenary, MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(items);
        var without = BestForMercenary(mercenary, player, [.. items.Where(i => pieces.All(p => p.Id != i.Id))]);
        var character = Best(player, items);
        return Compared(pieces, without, Solve(MercenaryWearer(mercenary, player,
            [.. items.Where(i => pieces.All(p => p.Id != i.Id) && !character.Holds(i.Id)), .. pieces.Select(Had)])));
    }

    /// <summary>The best outfit for the mercenary of what they wear and what the character leaves of <paramref name="items"/> (theirs first).</summary>
    public Outfit BestForMercenary(Monster mercenary, MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(items);
        var character = Best(player, items);
        return Solve(MercenaryWearer(mercenary, player, [.. items.Where(i => !character.Holds(i.Id))]));
    }

    /// <summary>What the mercenary wears that the character would do clearly better with, of <paramref name="items"/>: theirs first. Empty where nothing is.</summary>
    // (The Smoke given up for a Mage Plate at 14:52:44 went to the mercenary at 14:55:30, and was weighed for the character no more once its 50 to every resistance was
    // wanted again; run4687, 2 January 2027.)
    internal IReadOnlyList<Item> WantedOffMercenary(MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.All(i => i.Location != ItemLocation.Mercenary))
            return [];
        var with = Best(player, [.. items.Select(i => i.Location == ItemLocation.Mercenary ? Had(i) : i)]);
        return with.Worth < Best(player, items).Worth + RunewordPlanner.WorthMaking ? [] : [.. items.Where(i => i.Location == ItemLocation.Mercenary && with.Holds(i.Id))];
    }

    // To be had: as though it lay in their bag, identified.
    private static Item Had(Item piece) => piece with { Location = ItemLocation.Inventory };

    private OutfitGain Compared(IReadOnlyList<Item> pieces, Outfit without, Outfit with) =>
        pieces.Any(p => with.Holds(p.Id)) ? new OutfitGain(Math.Max(0, with.Worth - without.Worth), with, without) { Why = Difference(without, with) }
            : new OutfitGain(0, without, without);

    private string? SetOf(Item item) => item.Quality == ItemQuality.Set && item.IsIdentified ? _data.SetItems.Find(item.FileIndex)?.Set : null;
}
