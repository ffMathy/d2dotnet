using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>Which of gems.txt's three columns a gem or rune in an item's socket gives (by where the item is worn).</summary>
public enum GemSlot
{
    /// <summary>A weapon: <see cref="GemInfo.Weapon"/>.</summary>
    Weapon,

    /// <summary>A shield: <see cref="GemInfo.Shield"/>.</summary>
    Shield,

    /// <summary>A helm, a body armour or anything else: <see cref="GemInfo.Helm"/>.</summary>
    Helm,
}

/// <summary>
/// The runewords of runes.txt as runes and bases take them: which runes are owned, which runewords they make, which
/// item can take a runeword, and the item a runeword makes in a base (moved from the SampleBot's <c>Runewords</c>).
/// </summary>
public sealed class RunewordCatalog(GameDatabase data)
{
    /// <summary>True for a rune (El to Zod).</summary>
    public static bool IsRune(Item item) => item.Class is >= ItemId.ElRune and <= ItemId.ZodRune;

    /// <summary>The runes the character owns and can use: carried, stashed or in the cube (not those in sockets), by kind.</summary>
    public static Dictionary<ItemId, int> OwnedRunes(IEnumerable<Item> items) =>
        items
        .Where(i => IsRune(i) && i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.StackedStash or ItemLocation.Cube)
        .GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The enabled runewords whose runes the character owns, every one as many times as the runes allow at least once.</summary>
    public IReadOnlyList<RunewordInfo> Makeable(IReadOnlyDictionary<ItemId, int> owned) =>
        data.Runewords.Where(r => r.Enabled && r.Runes.Count > 0
                                  && r.Runes.GroupBy(x => x).All(g => owned.GetValueOrDefault(g.Key) >= g.Count())).ToList();

    /// <summary>
    /// True when the item can take the runeword: a normal or superior item (not a runeword, not magic) of its types, with
    /// as many sockets as it has runes. <paramref name="sockets"/> tells the item's socket count (null when it does not
    /// read); it is asked only once the item's quality and type allow a runeword.
    /// </summary>
    public bool Fits(RunewordInfo runeword, Item item, Func<Item, int?> sockets) =>
        item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword && item.TypeCode is { } type
        && sockets(item) == runeword.Runes.Count
        && IsOneOf(type, runeword.Types) && !IsOneOf(type, runeword.ExcludedTypes);

    // (Asked for every runeword and base: no closure made for it.)
    private bool IsOneOf(string type, IReadOnlyList<string> types)
    {
        for (var at = 0; at < types.Count; at++)
        {
            if (data.IsItemType(type, types[at]))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when the item can take the runeword, its socket count read from its stats (see
    /// <see cref="Fits(RunewordInfo, Item, Func{Item, int?})"/>).
    /// </summary>
    public bool Fits(RunewordInfo runeword, Item item) => Fits(runeword, item, i => i.GetStat(StatId.NumSockets));

    /// <summary>
    /// The level the runeword in the base asks for: the highest of the base's and its runes' (misc.txt's <c>levelreq</c>: an
    /// Amn 25, a Sol 27).
    /// </summary>
    public int RequiredLevel(RunewordInfo runeword, Item @base)
    {
        var level = @base.Info?.RequiredLevel ?? 0;
        for (var rune = 0; rune < runeword.Runes.Count; rune++)
            level = Math.Max(level, data.Items.Find(runeword.Runes[rune])?.RequiredLevel ?? 0);
        return level;
    }

    /// <summary>
    /// The runeword an item is, told by what it gives (<see cref="ItemNames.Runeword"/>); null for an item that is none.
    /// </summary>
    public RunewordInfo? MadeIn(Item item) => _names.Runeword(item);

    private readonly ItemNames _names = new(data);

    /// <summary>
    /// The item the runeword makes in the base: the base's own stats (defense, damage), the runeword's properties and
    /// the runes' bonuses for its kind (<paramref name="slot"/>: weapon, shield, else helm and armour), each at the middle
    /// of its range.
    /// </summary>
    public Item Simulate(RunewordInfo runeword, Item @base, GemSlot slot)
    {
        // (The same in every base: worked out once.)
        var added = _added.GetOrAdd((runeword, slot), _ => [.. data.StatsOf(runeword.Properties.Concat(runeword.Runes.SelectMany(r => data.Gems.TryGetValue(r, out var gem)
            ? slot == GemSlot.Weapon ? gem.Weapon : slot == GemSlot.Shield ? gem.Shield : gem.Helm
            : []))),
            // (The chances to cast and the charges too, as the game has them on the one made: Delirium was planned with no word of the shape it takes, and is
            // told from another word by them.)
            .. runeword.Properties.SelectMany(p => PropertyStats.Of(data, p)).Where(s => s.Id is >= StatId.SkillOnAttack and <= StatId.SkillOnGetHit or StatId.ItemChargedSkill)]);
        var stats = @base.Stats.Where(s => s.Id != StatId.NumSockets).Concat(added)
            .GroupBy(s => (s.Id, s.Layer)).Select(g => new Stat(g.Key.Id, g.Sum(s => s.Value), g.Key.Layer)).ToList();
        // Enhanced defense on the base's defense (ac%: Stealth has none, Ancients' Pledge 50).
        // (None on a base whose defense is not read yet, one that has just dropped: an exception out of a gold hunt, run4298 02:24:02, 28 December 2026.)
        if (stats.FirstOrDefault(s => s.Id == StatId.EnhancedDefense) is { Value: > 0 } more && stats.FindIndex(s => s.Id == StatId.Defense) is >= 0 and var at)
            stats[at] = stats[at] with { Value = stats[at].Value * (100 + more.Value) / 100 };
        if (slot == GemSlot.Weapon)
            FoldDamage(stats, added, @base);
        return @base with { IsRuneword = true, IsIdentified = true, Stats = new StatList(stats) };
    }

    // Enhanced damage raises the weapon's own damage and is no stat of its own in the game's memory: made up the same way, what is foreseen and what is made are weighed alike.
    // (Counted as a stat beside the damage, an Insight in a Bill was foreseen 139 points better than the one the mercenary held, and once made and read from the game it was not: sold for
    // 7,016 gold with its runes; run4279 21:16:52, 27 December 2026.)
    private static void FoldDamage(List<Stat> stats, IReadOnlyList<Stat> added, Item @base)
    {
        if (@base.Info is not { } info)
            return;
        var percent = added.Where(s => s.Id == StatId.EnhancedDamage).Sum(s => s.Value);
        Raise(StatId.MinDamage, info.MinDamage, StatId.MinDamage);
        Raise(StatId.MaxDamage, info.MaxDamage, StatId.MaxDamage);
        Raise(StatId.TwoHandedMinDamage, info.TwoHandedMinDamage, StatId.MinDamage);
        Raise(StatId.TwoHandedMaxDamage, info.TwoHandedMaxDamage, StatId.MaxDamage);
        stats.RemoveAll(s => s.Id is StatId.EnhancedDamage or StatId.EnhancedDamageMax);

        void Raise(StatId damage, int plain, StatId flat)
        {
            if (plain <= 0)
                return;
            var own = @base.Stats.GetValue(damage) ?? plain;
            stats.RemoveAll(s => s.Id == damage);
            stats.Add(new Stat(damage, own * (100 + percent) / 100 + added.Where(s => s.Id == flat).Sum(s => s.Value)));
        }
    }

    private readonly ConcurrentDictionary<(RunewordInfo, GemSlot), IReadOnlyList<Stat>> _added = new(OfRunewords.Same);

    // (By the very runeword of the tables: comparing records compares all they hold.)
    private sealed class OfRunewords : IEqualityComparer<(RunewordInfo Runeword, GemSlot Slot)>
    {
        public static OfRunewords Same => new();

        public bool Equals((RunewordInfo Runeword, GemSlot Slot) x, (RunewordInfo Runeword, GemSlot Slot) y) => ReferenceEquals(x.Runeword, y.Runeword) && x.Slot == y.Slot;

        public int GetHashCode((RunewordInfo Runeword, GemSlot Slot) of) => HashCode.Combine(RuntimeHelpers.GetHashCode(of.Runeword), of.Slot);
    }
}
