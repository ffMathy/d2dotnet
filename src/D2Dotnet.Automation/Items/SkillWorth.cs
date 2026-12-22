using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// 2026-12-14: a level of a main attack weighed a flat 12 and of a mastery 6, whatever it did. At level 63 a dagger and a
// Rhyme (50 fire and cold, 25 lightning and poison resistance over their Leaf's 33 cold) came out 81 better than the staff and
// replaced it; its +3 fire skills were 39% more damage, and from then on the same monsters took 1.42 times the casts and
// 1.36 times the seconds to die (11 kinds, 807 kills before and 234 after).

/// <summary>
/// What a level of each skill of a build is worth, by the damage it adds: a percent of damage is a percent of life, as a
/// monster dead that much sooner hurts them that much less. The damage is that of one cast of each of their main attacks
/// (<see cref="SkillDamage"/>: its level, its synergies, the mastery of its element).
/// </summary>
internal sealed class SkillWorth
{
    /// <summary>The life of a character of level 60 without gear, for a weighing with nobody to ask (a Sorceress's 625 there).</summary>
    public const double UsualLife = 600;

    // The levels gear adds that a level's worth is the middle of: one alone can fall on a step of the tables.
    private const int Levels = 3;

    private readonly SkillDamage _damage;
    private readonly SkillTraits _traits;
    private readonly IReadOnlyList<SkillId> _attacks;
    private readonly IReadOnlyList<SkillId> _masteries;
    private readonly Func<SkillId, int> _points;
    private readonly double _percent;
    private readonly double _now;

    /// <summary>The worth of levels for a build.</summary>
    /// <param name="damage">The skills' damage by level.</param>
    /// <param name="traits">The skills' elements.</param>
    /// <param name="attacks">Their main attacks.</param>
    /// <param name="skills">Every skill of the build (its masteries are found among them).</param>
    /// <param name="points">The points spent in each skill.</param>
    /// <param name="life">Their life without gear.</param>
    public SkillWorth(SkillDamage damage, SkillTraits traits, IEnumerable<SkillId> attacks, IEnumerable<SkillId> skills, Func<SkillId, int> points, double life)
    {
        (_damage, _traits, _points, _percent) = (damage, traits, points, life / 100);
        _attacks = attacks.Where(a => points(a) > 0 && damage.Deals(a)).Distinct().ToList();
        _masteries = skills.Where(s => points(s) > 0 && damage.MasteryOf(s) is not null).Distinct().ToList();
        _now = Total(null, 0);
    }

    /// <summary>True when the tables tell what their attacks do.</summary>
    public bool Known => _now > 0;

    /// <summary>The middle worth of a level of one of their main attacks.</summary>
    public double OfAttack => _attacks.Count == 0 ? 0 : _attacks.Average(a => Of(a)!.Value);

    /// <summary>What a level of the skill is worth, or null when its damage is not in the tables (no attack of theirs nor a mastery of one).</summary>
    public double? Of(SkillId skill) =>
        Known && (_attacks.Contains(skill) || _masteries.Contains(skill)) ? Worth(Total(skill, Levels)) / Levels : null;

    /// <summary>What a percent more damage of the element's skills (a facet's, beside the mastery's own percents) is worth.</summary>
    public double MorePercent(Element element) => Worth(Total(null, 0, element, more: 10)) / 10;

    /// <summary>What a percent less of the enemies' resistance to the element is worth.</summary>
    public double LessResistance(Element element) => Worth(Total(null, 0, element, pierced: 10)) / 10;

    // Percents that multiply (a level of an attack, the mastery beside it) are summed as their logarithms.
    private double Worth(double damage) => Known ? Math.Log(damage / _now) * 100 * _percent : 0;

    // One cast of each main attack, at a monster without resistance.
    private double Total(SkillId? raised, int levels, Element? element = null, int more = 0, int pierced = 0)
    {
        int Level(SkillId s) => _points(s) + (s == raised ? levels : 0);
        return _attacks.Sum(attack =>
        {
            var own = _traits.Find(attack)?.Element;
            var (bonus, pierce) = own == element && own is not null ? (more, pierced) : (0, 0);
            foreach (var mastery in _masteries)
            {
                if (_damage.MasteryOf(mastery) is not { } of || of.Element != own)
                    continue;
                var percent = _damage.Mastery(mastery, Level(mastery));
                (bonus, pierce) = of.Pierces ? (bonus, pierce + percent) : (bonus + percent, pierce);
            }

            return _damage.At(attack, Level(attack), _points) * (1 + bonus / 100.0) * (1 + pierce / 100.0);
        });
    }
}
