using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>What she is in the field for, as far as the monsters on her way are concerned.</summary>
public enum FieldPurpose
{
    /// <summary>The monsters themselves: levelling, a level a quest wants cleared, a fight she was sent into.</summary>
    Monsters,

    /// <summary>Something else than the monsters on the way: a place, a boss, a quest's object.</summary>
    OnHerWay,

    /// <summary>Some monsters alone, those worth it for gold or for experience (<see cref="FieldMode.OnlyWorth"/>), and chests.</summary>
    Prizes,
}

/// <summary>
/// Which monsters are worth stopping for, by what she is in the field for and what they are to her
/// (<see cref="IThreatAssessment"/>): levelling fights what it meets; on her way to something, or after champions and
/// chests, what is no danger is passed by, and what is one is fought or gone round.
/// </summary>
/// <remarks>
/// (The Countess's Tower on 2026-12-14, level 65: 112 normal monsters fought for 159 of ten minutes, each pack for being
/// four where a hop landed, not for what it could do to her. At level 12 the same pack is fought as before.)
/// </remarks>
public sealed class Engagement
{
    private readonly IThreatAssessment _threats;
    private readonly MonsterQueries _monsters;
    private readonly FieldMode _field;
    private readonly IWalkState _walk;

    /// <summary>The choice by <paramref name="threats"/>.</summary>
    /// <param name="threats">What monsters are to her.</param>
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="field">What the field is played for.</param>
    /// <param name="walk">Whether she travels.</param>
    public Engagement(IThreatAssessment threats, MonsterQueries monsters, FieldMode field, IWalkState walk)
    {
        ArgumentNullException.ThrowIfNull(threats);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(walk);
        (_threats, _monsters, _field, _walk) = (threats, monsters, field, walk);
    }

    /// <summary>The life (percent) under which whatever hits her is fought, or hopped away from, by any purpose.</summary>
    public const int HurtBelow = 60;

    /// <summary>What she is in the field for now.</summary>
    public FieldPurpose Purpose =>
        _walk.Travelling ? FieldPurpose.OnHerWay
        : _field.OnlyWorth is not null ? FieldPurpose.Prizes
        : _field.Clearing ? FieldPurpose.Monsters
        : _field.Searching ? FieldPurpose.OnHerWay
        : FieldPurpose.Monsters;

    /// <summary>
    /// True for a monster she came for: all of them when they are what the field is for, those that are worth it
    /// (<see cref="FieldMode.OnlyWorth"/>) when only some are, none on her way to something.
    /// </summary>
    public bool IsWanted(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return Purpose switch
        {
            FieldPurpose.Monsters => true,
            FieldPurpose.Prizes => _field.OnlyWorth?.Invoke(monster) == true,
            _ => false,
        };
    }

    /// <summary>
    /// True for one whose death pays in gold: an act boss, a champion, a unique or a super unique, whose drop is always an item, magic or better,
    /// a rune, a gem or gold (treasureclassex.txt's "Act n Champ" and "Uitem" have no NoDrop).
    /// </summary>
    public static bool IsPrize(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return monster.Type is MonsterType.Champion or MonsterType.Unique or MonsterType.SuperUnique || DefaultSurvivalPolicy.ActBosses.Contains(monster.Class);
    }

    /// <summary>
    /// What is worth stopping for when levelling where the ordinary monsters are too low: the champions, uniques and bosses,
    /// and whatever still gives experience at her level (<see cref="MonsterQueries.GivesExperience"/>: where the ordinary
    /// ones do, that is all of them).
    /// </summary>
    /// <param name="her">Her, read afresh.</param>
    public Func<Monster, bool> WorthExperience(Func<MainPlayer> her)
    {
        ArgumentNullException.ThrowIfNull(her);
        return monster => IsPrize(monster) || _monsters.GivesExperience(her(), monster);
    }

    /// <summary>What the enemies within <paramref name="range"/> of <paramref name="spot"/> that she could fight are to her there.</summary>
    /// <param name="her">Her, as just read.</param>
    /// <param name="spot">Where she is, or means to be.</param>
    /// <param name="range">How far off they count.</param>
    /// <param name="stay">What she means to do there.</param>
    public ThreatReport At(MainPlayer her, Point spot, int range, ThreatStay stay)
    {
        ArgumentNullException.ThrowIfNull(her);
        // (And whatever is on the run to blow up at her, from farther off: it is there before she is done.)
        return _threats.Assess(her, spot, [.. _monsters.Enemies(spot, range).Concat(_monsters.ComingToBurst(spot)).DistinctBy(m => m.Id)], stay);
    }

    /// <summary>What <paramref name="monsters"/> are to her at <paramref name="spot"/>.</summary>
    public ThreatReport Of(MainPlayer her, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) => _threats.Assess(her, spot, monsters, stay);

    /// <summary>How far round a landing monsters count: what shoots, and what is at her within the moment she is there.</summary>
    public const int LandingWithin = 16;

    /// <summary>
    /// What a hop would land her among, on her way to something: those round the landings, passed through, or stood among where
    /// the trip <paramref name="ends"/>. By what they can do to her, not by their number: fourteen Devilkin and Dark Archers
    /// took 24 s of a level 65 Sorceress's Countess run, who lost none of her life to them.
    /// </summary>
    /// <param name="her">Her, as just read.</param>
    /// <param name="landings">Where the next hops land, the one that counts last.</param>
    /// <param name="monsters">The monsters in sight.</param>
    /// <param name="ends">True where the trip ends there.</param>
    public ThreatReport Landing(MainPlayer her, IReadOnlyList<Point> landings, IEnumerable<Monster> monsters, bool ends)
    {
        ArgumentNullException.ThrowIfNull(landings);
        ArgumentNullException.ThrowIfNull(monsters);
        return Of(her, landings[^1], [.. monsters.Where(m => landings.Any(p => p.DistanceTo(m.Position) <= LandingWithin))], ends ? ThreatStay.Working : ThreatStay.Passing);
    }

    /// <summary>
    /// The monsters to fight where she is now: the wanted ones, and all of them when those within <paramref name="range"/>
    /// are a danger to her or she is hurt. Worked out once for the moment; asked of each.
    /// </summary>
    /// <param name="her">Her, as just read.</param>
    /// <param name="range">How far off they count.</param>
    public Func<Monster, bool> Choice(MainPlayer her, int range)
    {
        ArgumentNullException.ThrowIfNull(her);
        if (Purpose == FieldPurpose.Monsters)
            return static _ => true;
        if (her.LifePercent < HurtBelow || At(her, her.Position, range, ThreatStay.Working).IsDanger)
            return static _ => true;
        return IsWanted;
    }

    /// <summary>
    /// <see cref="Choice"/> as it is at each moment of a fight that goes on: looked at again every quarter of a second, so a
    /// pack thinned out until it is no danger any more is left for what she came for.
    /// </summary>
    /// <param name="her">Her, read afresh.</param>
    /// <param name="range">How far off they count.</param>
    /// <param name="time">The clock's time.</param>
    public Func<Monster, bool> Choosing(Func<MainPlayer> her, int range, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(her);
        ArgumentNullException.ThrowIfNull(time);
        Func<Monster, bool>? choice = null;
        var at = default(DateTimeOffset);
        return monster =>
        {
            if (choice is null || time.GetUtcNow() - at >= LooksAgain)
                (choice, at) = (Choice(her(), range), time.GetUtcNow());
            return choice(monster);
        };
    }

    private static readonly TimeSpan LooksAgain = TimeSpan.FromMilliseconds(250);
}
