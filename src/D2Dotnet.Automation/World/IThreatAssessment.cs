using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>How much of a threat monsters are to her, as she is now: the same pack is one thing at level 12 and another at 65.</summary>
public enum ThreatGrade
{
    /// <summary>They take next to nothing of her life.</summary>
    Harmless,

    /// <summary>They cost some life, less than it takes to think about: passed by, worked beside.</summary>
    Nuisance,

    /// <summary>They cost a good share of her life: avoided, or fought with care.</summary>
    Danger,

    /// <summary>They can kill her before she is done there.</summary>
    Deadly,
}

/// <summary>What she means to do beside them: how long they have her.</summary>
public enum ThreatStay
{
    /// <summary>Through and on: a hop's landing, a few steps.</summary>
    Passing,

    /// <summary>A moment's work standing there: an item picked up, a chest opened, a portal cast and taken.</summary>
    Working,

    /// <summary>Standing still for long: life or mana waited for, the belt filled.</summary>
    Resting,

    /// <summary>Until they are dead.</summary>
    Fighting,
}

/// <summary>What monsters are to her.</summary>
/// <param name="Grade">The answer.</param>
/// <param name="LifeShare">The share of the life she has now that they take meanwhile (1 and over: all of it).</param>
/// <param name="LifePerSecond">What they take a second once at her, in points.</param>
/// <param name="Seconds">How long she is there, the time their blows hold her up counted.</param>
/// <param name="Reason">Why, in a player's words.</param>
public sealed record ThreatReport(ThreatGrade Grade, double LifeShare, double LifePerSecond, double Seconds, string Reason)
{
    /// <summary>True when they are to be avoided or fought, not passed by: <see cref="ThreatGrade.Danger"/> or worse.</summary>
    public bool IsDanger => Grade >= ThreatGrade.Danger;

    /// <summary>
    /// The share of the life she has now that they would take were all of them at her at once from the first moment to the last,
    /// none dead before the others and nothing drunk: what a pack waiting where she appears can do. 0 where it was not worked out.
    /// </summary>
    public double MetAtOnce { get; init; }

    /// <summary>
    /// What the tables' answer was scaled by, by what packs where she is took of her on her tries there (1: the tables alone).
    /// </summary>
    public double Measured { get; init; } = 1;

    /// <summary>One blow, or a burst of them together, takes all her life: deadly whatever <see cref="LifeShare"/> says.</summary>
    public bool OneBlowKills { get; init; }

    /// <summary>What the answer is made of, to be held against what a fight really took; null where it was not worked out.</summary>
    public ThreatParts? Parts { get; init; }

    /// <summary>Nothing there.</summary>
    public static ThreatReport None { get; } = new(ThreatGrade.Harmless, 0, 0, 0, "no monster near");
}

/// <summary>The parts of a <see cref="ThreatReport"/>.</summary>
/// <param name="AtOnce">How many are taken to strike at her.</param>
/// <param name="HitsPerSecond">How many of their blows hit her a second, all of them at her.</param>
/// <param name="KillSeconds">How long she is taken to need for all of them, one after the other (0 when she does not fight them).</param>
/// <param name="Held">The share of the time their blows hold her where she stands.</param>
/// <param name="Striking">The share of her stay each is taken to strike for: they die one by one.</param>
/// <param name="Blasts">What those that blow up as they die take, in points.</param>
/// <param name="Healed">What her potions give back meanwhile, in points.</param>
/// <param name="PerSecond">What they take a second by what it is made of ("Physical" and the elements), in points; what misses her is not in it.</param>
public sealed record ThreatParts(int AtOnce, double HitsPerSecond, double KillSeconds, double Held, double Striking, double Blasts, double Healed, IReadOnlyDictionary<string, double> PerSecond);

/// <summary>What an area is to her.</summary>
/// <param name="Packs">Its ordinary packs, the worst kind of them: what travelling through it has to do with.</param>
/// <param name="Encounter">
/// The worst of those who stand there for certain, with their guards and curses (<see cref="ThreatReport.None"/> where nobody
/// does): what a quest there has to do with.
/// </param>
public sealed record AreaThreat(ThreatReport Packs, ThreatReport Encounter)
{
    /// <summary>The worse of the two.</summary>
    public ThreatReport Worst => Encounter.LifeShare > Packs.LifeShare ? Encounter : Packs;
}

/// <summary>Short questions over an <see cref="IThreatAssessment"/>.</summary>
internal static class ThreatQuestions
{
    /// <summary>
    /// True when monsters within <paramref name="range"/> of her are more than harmless to her standing still (any at all
    /// without an assessment).
    /// </summary>
    public static bool Disturbed(this IThreatAssessment? threats, MonsterQueries monsters, MainPlayer her, int range)
    {
        var near = monsters.Enemies(her.Position, range);
        return threats is null ? near.Any() : threats.Assess(her, her.Position, [.. near], ThreatStay.Resting).Grade > ThreatGrade.Harmless;
    }
}

/// <summary>
/// Tells whether monsters are a threat to her: by what their blows take of her life at her level, defence, block and
/// resistances, how many they are, how soon they are at her and how long she means to stay. Everything that asks "is there
/// an enemy near?" in order to fight, flee, wait or leave something lying asks this.
/// </summary>
/// <remarks>Default <see cref="D2Dotnet.Automation.Combat.ThreatAssessment"/>, from the game's tables, for every class and build.</remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IThreatAssessment"/></example>
public interface IThreatAssessment
{
    /// <summary>What <paramref name="monsters"/> are to her when she stands at <paramref name="spot"/>.</summary>
    /// <param name="her">Her, as just read.</param>
    /// <param name="spot">Where she is, or where she means to be.</param>
    /// <param name="monsters">The monsters that count there, all of them one group.</param>
    /// <param name="stay">What she means to do there.</param>
    ThreatReport Assess(MainPlayer her, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay);

    /// <summary>
    /// What <paramref name="area"/>'s monsters are to her on this difficulty, before she is there, each fought to the end: a pack
    /// of each kind it has, the worst of them; and apart from it the worst of its super uniques and bosses with their guards
    /// (<see cref="ThreatReport.LifePerSecond"/>: what they take of her a second, at her resistances less their curses).
    /// </summary>
    /// <param name="her">Her, as she is or would be there (a full life asks whether she could ever stand it).</param>
    /// <param name="area">Where she means to go.</param>
    AreaThreat AssessArea(MainPlayer her, AreaId area);
}
