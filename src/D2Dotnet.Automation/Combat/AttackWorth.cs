using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>What a cast of theirs does to one target, for choosing between two elements.</summary>
public static class AttackWorth
{
    /// <summary>
    /// The damage of a cast of <paramref name="skill"/> at one that resists <paramref name="resistance"/> percent of its
    /// element: by their points in it, its synergies and the masteries that add to its element's damage.
    /// </summary>
    /// <param name="damage">What skills.txt says a level is worth.</param>
    /// <param name="player">Them, with their points.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="hits">How many times a cast hits one target.</param>
    /// <param name="resistance">What is left of the target's resistance to it for them, in percent (<see cref="MonsterQueries.Resistance(MainPlayer, Monster, StatId)"/>).</param>
    public static double Of(SkillDamage damage, MainPlayer player, SkillId skill, double hits, int resistance)
    {
        ArgumentNullException.ThrowIfNull(damage);
        ArgumentNullException.ThrowIfNull(player);
        if (resistance >= ResistancePierce.Immune)
            return 0;
        int Points(SkillId of) => player.Skills.TryGetValue(of, out var points) ? points.Learned : 0;
        var more = 0;
        foreach (var mastery in player.Skills.Keys)
        {
            if (damage.MasteryOf(mastery) is { Pierces: false } of && ElementOf(skill) == of.Element)
                more += damage.Mastery(mastery, Points(mastery));
        }

        return damage.At(skill, Points(skill), Points) * hits * (1 + more / 100.0) * (1 - resistance / 100.0);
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
