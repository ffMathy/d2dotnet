using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// (2026-12-14, https://maxroll.gg/d2/resources/immunities and https://maxroll.gg/d2/resources/sundered-charms, with
// itemstatcost.txt and properties.txt: a Sunder Charm makes an immunity 95 for its carrier, before the curses; curses and a
// mastery that pierces do a fifth of their work on what was immune, "-x% to enemy resistance" all of it; neither of the last
// two breaks an immunity; nothing goes under -100. Conviction is not counted: its level on a monster is not read.)

/// <summary>
/// How much of what a monster resists is left for a character, of any class and element: their items' Sunder Charms and "-x%
/// to enemy resistance", and their masteries that pierce (Cold Mastery), by the game's order.
/// </summary>
public sealed class ResistancePierce
{
    /// <summary>The resistance from which a monster is immune, what a Sunder Charm makes of one, and the lowest there is.</summary>
    public const int Immune = 100, Sundered = 95, Lowest = -100;

    private const int OnImmune = 5; // a curse and a mastery do one part in this of their work on one that was immune

    private readonly Lazy<SkillDamage>? _masteries;

    /// <summary>Counts the masteries of <paramref name="masteries"/> too (none: only the items).</summary>
    /// <param name="masteries">What skills.txt says a level of a mastery pierces.</param>
    public ResistancePierce(Lazy<SkillDamage>? masteries = null) => _masteries = masteries;

    /// <summary>What <paramref name="player"/> finds left of <paramref name="own"/>, the monster's own resistance.</summary>
    /// <param name="player">Them, with their items' stats and their points.</param>
    /// <param name="resistance">Which resistance.</param>
    /// <param name="own">The monster's own, before any curse.</param>
    /// <param name="cursed">What a curse on it takes off one that is not immune.</param>
    public int Left(MainPlayer player, StatId resistance, int own, int cursed = 0)
    {
        ArgumentNullException.ThrowIfNull(player);
        var (immunity, pierced, element) = StatsOf(resistance);
        var immune = own >= Immune;
        var left = immune && immunity is { } sunder && player.GetStat(sunder) > 0 ? Sundered : own;
        left -= immune ? cursed / OnImmune : cursed;
        if (left >= Immune)
            return left;
        var mastery = MasteryOf(player, element);
        // (Their total of the stat may hold the mastery's share beside the items': what is over the mastery's is theirs.)
        var total = pierced is { } stat ? Math.Abs(player.GetStat(stat) ?? 0) : 0;
        var items = total >= mastery ? total - mastery : total;
        return Math.Max(Lowest, left - items - (immune ? mastery / OnImmune : mastery));
    }

    private int MasteryOf(MainPlayer player, Element? element)
    {
        if (element is null || _masteries is null)
            return 0;
        var sum = 0;
        foreach (var (skill, points) in player.Skills)
        {
            if (_masteries.Value.MasteryOf(skill) is { Pierces: true } of && of.Element == element)
                sum += _masteries.Value.Mastery(skill, points.Level);
        }

        return sum;
    }

    // itemstatcost.txt's item_pierce_*_immunity and passive_*_pierce ("-x% to Enemy Fire Resistance").
    private static (StatId? Immunity, StatId? Pierced, Element? Element) StatsOf(StatId resistance) => resistance switch
    {
        StatId.ColdResist => (StatId.PierceColdImmunity, StatId.EnemyColdResist, Element.Cold),
        StatId.FireResist => (StatId.PierceFireImmunity, StatId.EnemyFireResist, Element.Fire),
        StatId.LightningResist => (StatId.PierceLightningImmunity, StatId.EnemyLightningResist, Element.Lightning),
        StatId.PoisonResist => (StatId.PiercePoisonImmunity, StatId.EnemyPoisonResist, Element.Poison),
        StatId.MagicResist => (StatId.PierceMagicImmunity, StatId.PassiveMagicPierce, Element.Magic),
        StatId.DamageReduced => (StatId.PierceDamageImmunity, StatId.PassiveDamagePierce, null),
        _ => (null, null, null),
    };
}
