using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>What a skill would do to a target (<see cref="SkillEconomy.Weigh"/>).</summary>
/// <param name="Skill">The skill.</param>
/// <param name="Damage">What a cast takes off the target, its resistance, defence and block counted, in points.</param>
/// <param name="Casts">The casts until it is dead.</param>
/// <param name="Seconds">How long those take, until the last has hit.</param>
/// <param name="Mana">What they cost.</param>
/// <param name="Worth">The life taken off the target and those beside it.</param>
/// <param name="Rate">The life taken for each second spent, the mana's worth counted as time: the higher the better.</param>
public sealed record SkillWeight(SkillId Skill, double Damage, int Casts, double Seconds, double Mana, double Worth, double Rate);

/// <summary>
/// Which of several skills of one family does best against this very target: the life it has left against what a cast of
/// each takes off it, how long the casts it needs take and what mana they cost. Every number is the game's own
/// (skills.txt, missiles.txt, monstats.txt, monlvl.txt) or theirs, so it holds for every class and build.
/// </summary>
public sealed class SkillEconomy
{
    // What mana costs them is a trip to town for a belt of potions: some 30 s for eight, each about half of their mana.
    private const double SecondsForABelt = 30, ManaOfABelt = 8 * 0.5;

    private readonly SkillOnTarget _on;
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;

    /// <summary>The weighing by what each cast takes off a target.</summary>
    /// <param name="onTarget">What a skill of theirs takes off a monster, and the life that has left.</param>
    /// <param name="monsters">The monsters about.</param>
    /// <param name="mana">What a cast costs.</param>
    public SkillEconomy(SkillOnTarget onTarget, MonsterQueries monsters, SkillMana mana)
    {
        ArgumentNullException.ThrowIfNull(onTarget);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(mana);
        (_on, _monsters, _mana) = (onTarget, monsters, mana);
    }

    /// <summary>What the shots on their way take off a monster already, in points: only the life left after them is weighed (null: nothing is known of any).</summary>
    public Func<MainPlayer, Monster, double>? OnItsWay { get; init; }

    // The life a cast now would still find.
    private double? Life(MainPlayer player, Monster monster) => _on.LifeLeft(player, monster) is { } life ? Math.Max(1, life - (OnItsWay?.Invoke(player, monster) ?? 0)) : null;

    /// <summary>What <paramref name="skill"/> would do to <paramref name="target"/> and those beside it; null when it cannot be told.</summary>
    /// <param name="player">Them.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="target">Whom it is cast at.</param>
    /// <param name="about">Those that may stand in its blast.</param>
    public SkillWeight? Weigh(MainPlayer player, SkillId skill, Monster target, IReadOnlyCollection<Monster> about)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(about);
        if (Life(player, target) is not { } life || _on.DamageTo(player, skill, target) is not (> 0 and var damage))
            return null;
        var casts = (int)Math.Min(1000, Math.Ceiling(life / damage));
        var cast = player.CastingFrames / 25.0;
        var radius = _on.RadiusOf(skill);
        var seconds = cast + (casts - 1) * Math.Max(cast, _on.CooldownOf(skill).TotalSeconds)
                      + (_on.FamilyOf(skill) == SkillFamily.AtItsSpot ? SkillCooldowns.FallOf(skill).TotalSeconds : 0);
        var mana = casts * _mana.ManaCostOf(player, skill);
        var worth = life + about.Where(m => m.Id != target.Id && radius > 0 && m.Position.DistanceTo(target.Position) <= radius)
            .Sum(m => Math.Min(Life(player, m) ?? 0, casts * _on.DamageTo(player, skill, m)));
        return new SkillWeight(skill, damage, casts, seconds, mana, worth, worth / (seconds + mana * SecondsPerMana(player)));
    }

    /// <summary>
    /// The best of <paramref name="candidates"/> that are of the family of <paramref name="chosen"/>, or it when it cannot be
    /// weighed or no other does better. Of two that do the same, the one that costs less mana.
    /// </summary>
    public SkillId Best(MainPlayer player, SkillId chosen, Monster target, IEnumerable<SkillId> candidates)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(candidates);
        if (_on.FamilyOf(chosen) is not { } family)
            return chosen;
        var about = _monsters.Enemies(target.Position, 10).ToList();
        if (Weigh(player, chosen, target, about) is not { } best)
            return chosen;
        foreach (var other in candidates.Where(s => s != chosen && _on.FamilyOf(s) == family))
        {
            if (Weigh(player, other, target, about) is { } weight && (weight.Rate > best.Rate * 1.001 || weight.Rate > best.Rate * 0.999 && weight.Mana < best.Mana))
                best = weight;
        }

        Last = best;
        return best.Skill;
    }

    /// <summary>What <see cref="Best"/> found last, for the log.</summary>
    public SkillWeight? Last { get; private set; }

    /// <summary>
    /// What a point of mana is worth in seconds: its share of a trip to town for a belt of potions, the more the emptier
    /// the character is. With a full orb it costs nothing to spend: it comes back by itself.
    /// </summary>
    public static double SecondsPerMana(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var most = player.GetStat(StatId.MaxMana) ?? 0;
        if (most <= 0)
            return 0;
        var empty = 1 - Math.Clamp((player.GetStat(StatId.Mana) ?? 0) / (double)most, 0, 1);
        return SecondsForABelt / (ManaOfABelt * most) * empty * empty;
    }
}
