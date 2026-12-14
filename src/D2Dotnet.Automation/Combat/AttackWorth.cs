using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>What a cast of hers does to one target, for choosing between two elements.</summary>
public static class AttackWorth
{
    // The game's limits: a resistance is brought no lower than this, and an immune one is not brought down by a mastery.
    private const int Lowest = -100, Immune = 100;

    /// <summary>
    /// The damage of a cast of <paramref name="skill"/> at one that resists <paramref name="resistance"/> percent of its
    /// element: by her points in it, its synergies and her masteries of its element.
    /// </summary>
    /// <param name="damage">What skills.txt says a level is worth.</param>
    /// <param name="player">Her, with her points.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="hits">How many times a cast hits one target.</param>
    /// <param name="resistance">What the target resists of it, in percent.</param>
    public static double Of(SkillDamage damage, MainPlayer player, SkillId skill, double hits, int resistance)
    {
        ArgumentNullException.ThrowIfNull(damage);
        ArgumentNullException.ThrowIfNull(player);
        if (resistance >= Immune)
            return 0;
        int Points(SkillId of) => player.Skills.TryGetValue(of, out var points) ? points.Level : 0;
        var (more, pierced) = (0, 0);
        foreach (var mastery in player.Skills.Keys)
        {
            if (damage.MasteryOf(mastery) is not { } of || ElementOf(skill) != of.Element)
                continue;
            if (of.Pierces)
                pierced += damage.Mastery(mastery, Points(mastery));
            else
                more += damage.Mastery(mastery, Points(mastery));
        }

        return damage.At(skill, Points(skill), Points) * hits * (1 + more / 100.0) * (1 - Math.Max(Lowest, resistance - pierced) / 100.0);
    }

    private static Element? ElementOf(SkillId skill) => SkillTableAttack.ResistanceOf(skill) switch
    {
        StatId.FireResist => Element.Fire,
        StatId.ColdResist => Element.Cold,
        StatId.LightningResist => Element.Lightning,
        StatId.PoisonResist => Element.Poison,
        StatId.MagicResist => Element.Magic,
        _ => null,
    };
}
