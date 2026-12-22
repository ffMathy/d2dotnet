using D2Dotnet.Data;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// What a runeword's base may cost: what the runeword is worth to them, never a share of their purse; and about what a shop
/// asks for one, to know beforehand whether their gold reaches.
/// </summary>
// (Until 2026-12-14 a base had to fit in 15% of their gold like any other find, and a round of the shops asked for 5,000 of
// that: 33,334 gold, for a Broad Sword of about 1,000 that makes a Spirit. With 27,000 the character went without and said nothing.)
public static class BasePrices
{
    /// <summary>
    /// The gold a point of gain is worth. A point is about one of life: at 100 the best weapon (+325) may cost what one
    /// resurrection of the mercenary does, the least worth buying (+8) 800.
    /// </summary>
    public const int GoldPerPoint = 100;

    /// <summary>The gain from which a base is worth its own trip, and gold farmed for it: 30, some 5% of their life.</summary>
    public const double ClearlyBetter = 30;

    // The prices paid in runs 262 to 2687 (a Gnarled Staff of 766 in the tables for 689 to 1,762, a Spetum of 1,672 for 1,505
    // to 1,760, a Full Helm of 3,095 for 2,678 and 2,990, a Splint Mail of 15,489 for 16,253): nine tenths of the table's
    // cost plain, up to 2.3 times it with sockets or superior.
    private const int MostTimesItsCost = 3;

    // A staff, wand, sceptre or orb can have levels of skills on it: 3,900 to 5,000 was paid for such staves.
    private const int SkillsOnIt = 4_000;

    /// <summary>The most gold a base may cost whose runeword gains <paramref name="gain"/>.</summary>
    public static int Worth(double gain) => (int)Math.Min(gain * GoldPerPoint, 100_000);

    /// <summary>What a shop asks for one at least: a plain one.</summary>
    /// <param name="kind">The base item.</param>
    public static int AtLeast(ItemInfo kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return (int)(kind.Cost * 9L / 10);
    }

    /// <summary>What a shop asks for one at most, sockets and skills on it included.</summary>
    /// <param name="kind">The base item.</param>
    public static int AtMost(ItemInfo kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return kind.Cost * MostTimesItsCost + (kind.Type is "staf" or "wand" or "scep" or "orb" ? SkillsOnIt : 0);
    }
}
