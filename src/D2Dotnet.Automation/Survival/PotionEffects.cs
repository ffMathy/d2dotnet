using System.Collections.Frozen;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>What a potion gives a character.</summary>
/// <param name="Amount">The life (or mana) it gives over its time, in points; 0 for one that works at once.</param>
/// <param name="Seconds">How long it takes to give it; 0 for one that works at once.</param>
/// <param name="AtOnce">The share of the whole life and mana it gives at once, percent; 0 for one over time.</param>
public readonly record struct PotionEffect(double Amount, double Seconds, int AtOnce)
{
    /// <summary>What it gives a second while it works.</summary>
    public double Rate => Seconds > 0 ? Amount / Seconds : 0;
}

/// <summary>
/// The potions drunk and still working: what they have left to give and over how long. The game does not add their rates up:
/// the amounts and the times are summed and the rate is their quotient. So one more of the same strength heals longer, not
/// faster; a stronger one raises the rate, and a weaker one lowers it.
/// </summary>
/// <param name="Amount">What is left to come, in points.</param>
/// <param name="Seconds">The time it takes.</param>
/// <remarks>
/// Maxroll, "Life &amp; Mana Mechanics": potions of different types combine their regeneration lengths, and the total is averaged
/// over the combined time.
/// </remarks>
public readonly record struct PotionsAtWork(double Amount, double Seconds)
{
    /// <summary>What they give a second.</summary>
    public double Rate => Seconds > 0.05 ? Amount / Seconds : 0;

    /// <summary>With <paramref name="potion"/> drunk too.</summary>
    public PotionsAtWork With(PotionEffect potion) => new(Amount + potion.Amount, Seconds + potion.Seconds);

    /// <summary>What is left <paramref name="seconds"/> later.</summary>
    public PotionsAtWork After(double seconds) => seconds <= 0 ? this : seconds >= Seconds ? default : new(Amount - Rate * seconds, Seconds - seconds);

    /// <summary>What they give in the next <paramref name="seconds"/>.</summary>
    public double In(double seconds) => Rate * Math.Clamp(seconds, 0, Seconds);
}

/// <summary>
/// What each potion gives each class, from the game's tables: misc.txt (<c>len</c> in frames, 25 a second; <c>stat1</c> and
/// <c>calc1</c>: the amount over that time, or the percent at once) and charstats.txt (the class's share of it, percent).
/// </summary>
/// <remarks>
/// A potion over time gives twice that by chance, more often with more Vitality (Energy for mana): 100 * (Vitality - 101) /
/// Vitality percent past 200 (Maxroll), 62% at their 265. It is not counted on before it shows: the recordings of 2026-12-10 and
/// 2026-12-11 have Greater Healing Potions giving a Sorceress 23.4 a second for 7.7 s (180, as the tables say) and others 46.9.
/// </remarks>
public sealed class PotionEffects
{
    private readonly Lazy<(IReadOnlyDictionary<ItemId, PotionInfo> Potions, IReadOnlyDictionary<CharacterClass, PotionShares> Shares)> _tables;

    /// <summary>The potions of the game's tables, read on first use; <see cref="BuiltIn"/>'s where the tables are not there.</summary>
    /// <param name="data">The game's tables.</param>
    public PotionEffects(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _tables = new(() => data.GetTable("misc") is not null && data.GetTable("charstats") is not null ? (data.Potions, data.PotionShares) : BuiltIn._tables.Value);
    }

    private PotionEffects(IReadOnlyDictionary<ItemId, PotionInfo> potions, IReadOnlyDictionary<CharacterClass, PotionShares> shares) =>
        _tables = new((potions, shares));

    /// <summary>
    /// The numbers of the tables of D2R 3.x (read on 2026-12-14), for where the game's files are not: <c>PotionEffectsTests</c>
    /// holds them to the tables.
    /// </summary>
    public static PotionEffects BuiltIn { get; } = new(
        new PotionInfo[]
        {
            new(ItemId.MinorHealingPotion, PotionType.Healing, 30, 192 / 25.0, 0), new(ItemId.LightHealingPotion, PotionType.Healing, 60, 160 / 25.0, 0),
            new(ItemId.HealingPotion, PotionType.Healing, 100, 171 / 25.0, 0), new(ItemId.GreaterHealingPotion, PotionType.Healing, 180, 192 / 25.0, 0),
            new(ItemId.SuperHealingPotion, PotionType.Healing, 320, 256 / 25.0, 0),
            new(ItemId.MinorManaPotion, PotionType.Mana, 20, 128 / 25.0, 0), new(ItemId.LightManaPotion, PotionType.Mana, 40, 128 / 25.0, 0),
            new(ItemId.ManaPotion, PotionType.Mana, 80, 128 / 25.0, 0), new(ItemId.GreaterManaPotion, PotionType.Mana, 150, 128 / 25.0, 0),
            new(ItemId.SuperManaPotion, PotionType.Mana, 250, 128 / 25.0, 0),
            new(ItemId.RejuvenationPotion, PotionType.Rejuvenation, 0, 0, 35), new(ItemId.FullRejuvenationPotion, PotionType.Rejuvenation, 0, 0, 100),
        }.ToFrozenDictionary(p => p.Item),
        new Dictionary<CharacterClass, PotionShares>
        {
            [CharacterClass.Amazon] = new(150, 150), [CharacterClass.Sorceress] = new(100, 200), [CharacterClass.Necromancer] = new(100, 200),
            [CharacterClass.Paladin] = new(150, 150), [CharacterClass.Barbarian] = new(200, 100), [CharacterClass.Druid] = new(100, 200),
            [CharacterClass.Assassin] = new(150, 150), [CharacterClass.Warlock] = new(150, 200),
        }.ToFrozenDictionary());

    /// <summary>What <paramref name="potion"/> gives <paramref name="class"/>; null for an item that is no such potion.</summary>
    public PotionEffect? Of(ItemId potion, CharacterClass @class) =>
        _tables.Value.Potions.GetValueOrDefault(potion) is { } p
            ? new PotionEffect(p.Amount * ShareOf(p.Kind, @class) / 100.0, p.Seconds, p.PercentAtOnce)
            : null;

    /// <summary>What <paramref name="potion"/> gives by the tables, before a class's share; null for an item that is no such potion.</summary>
    public double? AmountOf(ItemId potion) => _tables.Value.Potions.GetValueOrDefault(potion)?.Amount;

    /// <summary>The kind of <paramref name="potion"/>; null for an item that is no such potion.</summary>
    public PotionType? KindOf(ItemId potion) => _tables.Value.Potions.GetValueOrDefault(potion)?.Kind;

    /// <summary>The most any potion of <paramref name="kind"/> gives <paramref name="class"/> a second, doubled by chance.</summary>
    public double FastestFor(PotionType kind, CharacterClass @class) =>
        _tables.Value.Potions.Values.Where(p => p.Kind == kind && p.Seconds > 0).Select(p => p.Amount * ShareOf(kind, @class) / 100.0 / p.Seconds).DefaultIfEmpty(0).Max() * 2;

    private int ShareOf(PotionType kind, CharacterClass @class)
    {
        var shares = _tables.Value.Shares.GetValueOrDefault(@class) ?? new PotionShares(100, 100);
        return kind == PotionType.Mana ? shares.Mana : shares.Life;
    }
}
