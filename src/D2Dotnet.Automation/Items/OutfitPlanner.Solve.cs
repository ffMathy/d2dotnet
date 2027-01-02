using System.Globalization;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// An outfit's problem made of the items, for them or the mercenary, and its answer told in words.
public sealed partial class OutfitPlanner
{
    // Who wears it: what the character or the mercenary has without gear, what the gear is worth to them, where each piece goes.
    private sealed record Wearer(string Key, string Character, int Level, int Strength, int Dexterity, GearNeeds Needs, IReadOnlyList<Item> Items)
    {
        public required Func<Item, GearSlot> SlotOf { get; init; }

        public required Func<Item, double> More { get; init; }

        public required Func<Item, bool> Allowed { get; init; }

        public HandRules Hands { get; init; } = HandRules.Usual;

        public IReadOnlyList<Item> Charms { get; init; } = [];

        public IReadOnlyList<string> WeaponsWanted { get; init; } = [];

        public bool TwoHandersInOneHand { get; init; }

        // The character's class, null for the mercenary: what an affix asks depends on it.
        public CharacterClass? Class { get; init; }

        // The points that may still go into Strength and Dexterity, the two together.
        public int Points { get; init; }
    }

    // With the charms that count for what a piece asks (null: those in the bag).
    private Wearer CharacterWearer(MainPlayer player, IReadOnlyList<Item> items, int levelsAhead, int toSpend, IReadOnlyList<Item>? held = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(items);
        var hands = _profiles.For(player).Hands;
        var charms = items.Where(i => i.Location == ItemLocation.Inventory).Concat(Parked?.Invoke(player, items) ?? [])
            .Where(i => i.IsIdentified && i.TypeCode is { } type && _data.IsItemType(type, "char")).ToList();
        // (What a piece asks is met by the charms in the bag now, not by a parked one.)
        int Own(StatId stat) => (player.BaseStats.GetValue(stat) ?? 0) + (held ?? charms.Where(c => c.Location == ItemLocation.Inventory)).Sum(c => c.GetStat(stat) ?? 0);
        var needs = _gear.Needs(player);
        var wanted = WeaponSkills.Shootable(_data, _gear.WeaponsWanted(player), items);
        // (No points for a weapon their attack cannot be cast with: one the character can hold as they are at the most.)
        bool WorthPoints(Item i) => toSpend <= 0 || wanted.Count == 0 || _gear.SlotOf(i) != GearSlot.Weapon
            || (i.TypeCode is { } type && wanted.Any(t => _data.IsItemType(type, t)))
            || (GearEvaluator.RequiredStrength(i) <= Own(StatId.Strength) && GearEvaluator.RequiredDexterity(i) <= Own(StatId.Dexterity));
        return new Wearer(CharacterKey, player.Name ?? "", player.Level + levelsAhead, Own(StatId.Strength), Own(StatId.Dexterity), needs,
            [.. items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.Cube
                || (i.Location == ItemLocation.Equipped && !WeaponSkills.IsOnSwap(i))).Where(WorthPoints)])
        {
            Points = toSpend, SlotOf = _gear.SlotOf, More = i => _gear.Extra(i, needs), Allowed = i => _gear.IsForClass(i, player.Class), Class = player.Class, Hands = hands, Charms = charms,
            WeaponsWanted = wanted,
            TwoHandersInOneHand = hands.TwoHandersBy is not { } skill || (player.Skills.TryGetValue(skill, out var points) && points.Learned > 0),
        };
    }

    private Wearer MercenaryWearer(Monster mercenary, MainPlayer player, IReadOnlyList<Item> items) => MercenaryWearer(mercenary, player, items, _gear.MercenaryNeeds(mercenary));

    private Wearer MercenaryWearer(Monster mercenary, MainPlayer player, IReadOnlyList<Item> items, GearNeeds needs) =>
        new(MercenaryKey(mercenary), player.Name ?? "", mercenary.GetStat(StatId.Level) ?? int.MaxValue, mercenary.GetStat(StatId.Strength) ?? int.MaxValue,
            mercenary.GetStat(StatId.Dexterity) ?? int.MaxValue, needs,
            [.. items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.Mercenary)])
        {
            SlotOf = i => _gear.MercenarySlotOf(i, mercenary.Class), More = i => _gear.Extra(i, needs) + _gear.MercenaryExtra(i, needs), Allowed = _ => true,
        };

    private const string CharacterKey = "them";

    private static string MercenaryKey(Monster mercenary) => $"them-{mercenary.Class}";

    private Outfit Solve(Wearer wearer)
    {
        HashSet<UnitId> refused;
        lock (_lock)
            refused = [.. _refused];
        var pieces = wearer.Items.Where(i => Wearable(wearer, i) && !refused.Contains(i.Id) && !Refusals.Holds(wearer.Character, wearer.Key, wearer.Level, i)).ToList();
        var key = KeyOf(wearer, pieces);
        lock (_lock)
        {
            if (_known.TryGetValue(key, out var known))
                return WhereTheyAre(known, wearer.Items);
        }

        var solved = new Wardrobe(this, wearer, pieces).Solve();
        lock (_lock)
        {
            if (_known.Count >= MostKept)
                _known.Clear();
            _known[key] = solved;
        }

        return solved;
    }

    // The same outfit, its pieces as they lie now. (Answered from before, they lay where they had been then: three just taken into the bag were "in the stash" still, looked for
    // there, and a potion picked up in their stead; run4660 09:10:32-09:10:48, 2 January 2027.)
    private static Outfit WhereTheyAre(Outfit known, IReadOnlyList<Item> items)
    {
        var now = items.ToLookup(i => i.Id);
        Item Now(Item piece) => now[piece.Id].FirstOrDefault() ?? piece;
        return known with { Pieces = [.. known.Pieces.Select(Now)], OffHandWeapon = known.OffHandWeapon is { } claw ? Now(claw) : null };
    }

    private bool Wearable(Wearer wearer, Item item) => wearer.SlotOf(item) != GearSlot.None && !item.IsQuestItem && !KeepPolicy.IsBroken(item) && wearer.Allowed(item)
        && (item.IsIdentified || item.Quality is ItemQuality.Normal or ItemQuality.Superior or ItemQuality.LowQuality) && _gear.RequiredLevel(item, wearer.Class) <= wearer.Level;

    // (The needs are the same object while the character has the same points, life and difficulty.)
    private static string KeyOf(Wearer wearer, List<Item> pieces) =>
        string.Create(CultureInfo.InvariantCulture, $"{wearer.Key} {wearer.Level} {wearer.Strength} {wearer.Dexterity} {wearer.Points} {wearer.TwoHandersInOneHand} "
            + $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(wearer.Needs)} ")
        + string.Join(' ', pieces.Concat(wearer.Charms).OrderBy(i => i.Id.Value).Select(i => $"{i.Id.Value:X}.{(int)i.Class}.{(IsWorn(i) ? "w" : "")}{i.Stats.Count}.{StampOf(i.Stats):X}"));

    // (Not the plain sum of the stats: two rolls weighed under the same made-up id can have the same, and the one was answered
    // with the other's outfit: a craft 57% or 56% better by what was asked before it.)
    private static long StampOf(IEnumerable<Stat> stats) =>
        stats.Aggregate(17L, (all, s) => unchecked((all * 1_000_003) ^ ((long)s.Id << 48) ^ ((long)s.Layer << 32) ^ (uint)s.Value));

    private static bool IsWorn(Item item) => item.Location is ItemLocation.Equipped or ItemLocation.Mercenary;

    /// <summary>The pieces of one question, as the solver's choices.</summary>
    private sealed class Wardrobe
    {
        private readonly OutfitPlanner _planner;
        private readonly GearEvaluator _gear;
        private readonly Wearer _wearer;
        private readonly Dictionary<GearSlot, List<Item>> _by;
        private readonly Dictionary<UnitId, ulong> _setBits = [];
        private readonly List<Item> _setItems = [];

        public Wardrobe(OutfitPlanner planner, Wearer wearer, List<Item> pieces)
        {
            (_planner, _gear, _wearer) = (planner, planner._gear, wearer);
            _by = pieces.GroupBy(wearer.SlotOf).ToDictionary(g => g.Key, g => g.ToList());
            // (Set items count beside another of their set only; sixty-four of them are more than any stash holds.)
            foreach (var set in pieces.GroupBy(planner.SetOf).Where(s => s.Key is not null && s.DistinctBy(i => i.FileIndex).Count() > 1))
            {
                foreach (var piece in set.Take(64 - _setItems.Count))
                {
                    _setBits[piece.Id] = 1UL << _setItems.Count;
                    _setItems.Add(piece);
                }
            }
        }

        public Outfit Solve()
        {
            var places = new List<IReadOnlyList<OutfitChoice>> { Hands(), Rings() };
            foreach (var slot in OnePiece)
                places.Add([Nothing, .. Of(slot).Select(i => Choice([i]))]);
            var needs = _wearer.Needs;
            var (choices, _, _) = OutfitSolver.Solve(new OutfitProblem
            {
                Places = places,
                Always = _wearer.Charms.Aggregate(default(GearTotals), (all, c) => all + GearTotals.Of(c)),
                Whole = t => GearValue.Whole(t, needs),
                Smooth = t => GearValue.Smooth(t, needs),
                AtMost = t => GearValue.AtMost(t, needs),
                DefensePoint = needs.Defense.Steepest,
                Points = _wearer.Points,
                SetBonus = bits => Bonus(Sets(bits)),
                CanWear = chosen => chosen.All(c => c.NeedsStrength == 0 && c.NeedsDexterity == 0) || InOrder(chosen.SelectMany(c => c.Items)) is not null,
            });
            var (ordered, put) = InOrder(choices.SelectMany(c => c.Items)) ?? ([], []);
            var off = ordered.Where(i => _wearer.SlotOf(i) == GearSlot.Weapon).Skip(1).FirstOrDefault();
            return new Outfit(ordered, Worth(choices)) { OffHandWeapon = off, Lacks = put };
        }

        // What the outfit is worth by itself, without what keeps them from swapping for nothing.
        private double Worth(IReadOnlyList<OutfitChoice> choices)
        {
            var items = choices.SelectMany(c => c.Items).ToList();
            var bits = choices.Aggregate(0UL, (all, c) => all | c.Sets);
            var bonus = bits == 0 ? default : Bonus(Sets(bits));
            var totals = choices.Aggregate(_wearer.Charms.Aggregate(bonus.Totals, (all, c) => all + GearTotals.Of(c)), (all, c) => all + c.Totals);
            return choices.Sum(c => c.Own) - items.Sum(Inertia) + bonus.Own + GearValue.Whole(totals, _wearer.Needs);
        }

        private static OutfitChoice Nothing { get; } = new([], 0, default);

        private static double Inertia(Item item) => Filled + (IsWorn(item) ? Worn : 0);

        private List<Item> Of(GearSlot slot) => _by.GetValueOrDefault(slot) ?? [];

        private OutfitChoice Choice(IReadOnlyList<Item> items, double more = 0) => new(items,
            items.Sum(i => GearValue.WithoutTotals(i, _wearer.Needs) + _wearer.More(i) + Inertia(i)) + more,
            items.Aggregate(default(GearTotals), (all, i) => all + GearTotals.Of(i)))
        {
            NeedsStrength = items.Max(i => Math.Max(0, GearEvaluator.RequiredStrength(i) - _wearer.Strength)),
            NeedsDexterity = items.Max(i => Math.Max(0, GearEvaluator.RequiredDexterity(i) - _wearer.Dexterity)),
            GivesStrength = items.Sum(i => i.GetStat(StatId.Strength) ?? 0),
            GivesDexterity = items.Sum(i => i.GetStat(StatId.Dexterity) ?? 0),
            Sets = items.Aggregate(0UL, (bits, i) => bits | _setBits.GetValueOrDefault(i.Id)),
        };

        // The pieces worth pairing: those fewer than `most` others of their kind beat in everything.
        private List<Item> Best(IEnumerable<Item> items, int most)
        {
            var all = items.Select(i => Choice([i])).OrderByDescending(c => c.Own).ToList();
            return [.. all.Where((c, n) => all.Where((other, m) => m < n && c.BeatenBy(other, _wearer.Needs.Defense.Steepest)).Take(most).Count() < most).Select(c => c.Items[0])];
        }

        private List<OutfitChoice> Rings()
        {
            var rings = Best(Of(GearSlot.Ring), 2);
            var choices = new List<OutfitChoice> { Nothing };
            for (var a = 0; a < rings.Count; a++)
            {
                choices.Add(Choice([rings[a]]));
                for (var b = a + 1; b < rings.Count; b++)
                    choices.Add(Choice([rings[a], rings[b]]));
            }

            return choices;
        }

        // Every way of filling the two hands: a weapon, a shield, the two, two weapons for a class that fights with two, a
        // two-handed weapon by itself, or in one hand for a class that can.
        private List<OutfitChoice> Hands()
        {
            var weapons = Of(GearSlot.Weapon);
            // (A weapon their attack cannot be cast with does not take the place of one it can.)
            var wanted = _wearer.WeaponsWanted;
            bool Fits(Item weapon) => wanted.Count > 0 && weapon.TypeCode is { } type && wanted.Any(t => _planner._data.IsItemType(type, t));
            var only = weapons.Exists(w => IsWorn(w) && Fits(w));
            if (only)
                weapons = [.. weapons.Where(Fits)];
            double More(Item weapon) => Fits(weapon) ? GearEvaluator.WeaponFitWorth : 0;
            bool Takes(Item weapon, IReadOnlyList<string> types) => weapon.TypeCode is { } type && types.Any(t => _planner._data.IsItemType(type, t));

            var shields = Best(Of(GearSlot.Shield), 1);
            var choices = only ? [] : new List<OutfitChoice> { Nothing };
            choices.AddRange(shields.Where(_ => !only).Select(s => Choice([s])));
            foreach (var kind in weapons.GroupBy(w => (Both: w.Info?.IsTwoHanded == true, InOne: OneHanded(w), Second: Takes(w, _wearer.Hands.SecondWeapons), Fit: Fits(w))))
            {
                foreach (var weapon in Best(kind, kind.Key.Second ? 2 : 1))
                {
                    choices.Add(Choice([weapon], More(weapon)));
                    if (!kind.Key.InOne)
                        continue;
                    var inOne = InOneHand(weapon);
                    foreach (var shield in shields.Where(s => !kind.Key.Both || _wearer.Hands.BesideTwoHanders.Count == 0 || Takes(s, _wearer.Hands.BesideTwoHanders)))
                        choices.Add(Choice([weapon, shield], More(weapon) + inOne));
                    if (kind.Key.Second)
                        foreach (var second in weapons.Where(w => w.Id != weapon.Id && OneHanded(w) && Takes(w, _wearer.Hands.SecondWeapons)))
                            choices.Add(Choice([weapon, second], More(weapon) + inOne + InOneHand(second) - OffHandShare * GearValue.WeaponDamage(second, _wearer.Needs, oneHand: true)));
                }
            }

            return choices;
        }

        // Half the swings are the other hand's (Double Swing, Frenzy), and most attacks use the first weapon only.
        private const double OffHandShare = 0.5;

        private bool OneHanded(Item weapon) => weapon.Info?.IsTwoHanded != true
            || (_wearer.TwoHandersInOneHand && weapon.TypeCode is { } type && _wearer.Hands.TwoHandersInOneHand.Any(t => _planner._data.IsItemType(type, t)));

        // (A two-handed sword swung with one hand does its one-handed damage.)
        private double InOneHand(Item weapon) => weapon.Info?.IsTwoHanded != true ? 0
            : GearValue.WeaponDamage(weapon, _wearer.Needs, oneHand: true) - GearValue.WeaponDamage(weapon, _wearer.Needs, oneHand: false);

        private List<Item> Sets(ulong bits) => [.. _setItems.Where((_, n) => (bits & (1UL << n)) != 0)];

        private (double Own, GearTotals Totals) Bonus(IEnumerable<Item> items) =>
            _gear.SetBonus(items) is { } bonus ? (GearValue.WithoutTotals(bonus, _wearer.Needs), GearTotals.Of(bonus)) : default;

        // The pieces in an order each can be put on in, with what those before it give; null when there is none. What an item
        // gives does not help itself; the weapon goes before what is beside it (a two-handed one must be out of the hands).
        // Where none can be put on, the points the character may still spend go to the one that lacks the fewest.
        private (List<Item> On, List<(Item For, PointsShort Short)> Put)? InOrder(IEnumerable<Item> items)
        {
            var left = items.OrderBy(i => _wearer.SlotOf(i) switch { GearSlot.Weapon => 1, GearSlot.Shield => 2, _ => 0 }).ToList();
            var (on, put, points) = (new List<Item>(), new List<(Item For, PointsShort Short)>(), _wearer.Points);
            var (strength, dexterity) = ((long)_wearer.Strength, (long)_wearer.Dexterity);
            while (left.Count > 0)
            {
                var next = left.FindIndex(i => GearEvaluator.RequiredStrength(i) <= strength && GearEvaluator.RequiredDexterity(i) <= dexterity);
                if (next < 0)
                {
                    PointsShort Lacks(Item i) => new((int)Math.Max(0, GearEvaluator.RequiredStrength(i) - strength), (int)Math.Max(0, GearEvaluator.RequiredDexterity(i) - dexterity));
                    if (points <= 0 || left.MinBy(i => Lacks(i).Total) is not { } nearest || Lacks(nearest) is var lacks && lacks.Total > points)
                        return null;
                    put.Add((nearest, lacks));
                    (points, strength, dexterity) = (points - lacks.Total, strength + lacks.Strength, dexterity + lacks.Dexterity);
                    continue;
                }

                var item = left[next];
                left.RemoveAt(next);
                on.Add(item);
                strength += item.GetStat(StatId.Strength) ?? 0;
                dexterity += item.GetStat(StatId.Dexterity) ?? 0;
            }

            return (on, put);
        }
    }
}
