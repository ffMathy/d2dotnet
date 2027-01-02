using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>How much of a threat monsters are to them, as the character is now: the same pack is one thing at level 12 and another at 65.</summary>
public enum ThreatGrade
{
    /// <summary>They take next to nothing of their life.</summary>
    Harmless,

    /// <summary>They cost some life, less than it takes to think about: passed by, worked beside.</summary>
    Nuisance,

    /// <summary>They cost a good share of their life: avoided, or fought with care.</summary>
    Danger,

    /// <summary>They can kill them before the character is done there.</summary>
    Deadly,
}

/// <summary>What the character means to do beside them: how long they have them.</summary>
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

    /// <summary>A teleport's landing among them, and on with the next one.</summary>
    Hopping,
}

/// <summary>What monsters are to them.</summary>
/// <param name="Grade">The answer.</param>
/// <param name="LifeShare">The share of the life the character has now that they take meanwhile (1 and over: all of it).</param>
/// <param name="LifePerSecond">What they take a second once at them, in points.</param>
/// <param name="Seconds">How long the character is there, the time their blows hold them up counted.</param>
/// <param name="Reason">Why, in a player's words.</param>
public sealed record ThreatReport(ThreatGrade Grade, double LifeShare, double LifePerSecond, double Seconds, string Reason)
{
    /// <summary>True when they are to be avoided or fought, not passed by: <see cref="ThreatGrade.Danger"/> or worse.</summary>
    public bool IsDanger => Grade >= ThreatGrade.Danger;

    /// <summary>
    /// The share of the life the character has now that they would take were all of them at them at once from the first moment to the last,
    /// none dead before the others and nothing drunk: what a pack waiting where the character appears can do. 0 where it was not worked out.
    /// </summary>
    public double MetAtOnce { get; init; }

    /// <summary>
    /// What the tables' answer was scaled by, by what each kind among them took in the fights before (1: the tables alone).
    /// </summary>
    public double Measured { get; init; } = 1;

    /// <summary>How much of what they take is each kind's, together 1; empty where it was not worked out or they take nothing.</summary>
    public IReadOnlyDictionary<MonsterId, double> ByKind { get; init; } = System.Collections.Frozen.FrozenDictionary<MonsterId, double>.Empty;

    /// <summary>One blow, or a burst of them together, takes all their life: deadly whatever <see cref="LifeShare"/> says.</summary>
    public bool OneBlowKills { get; init; }

    /// <summary>What the answer is made of, to be held against what a fight really took; null where it was not worked out.</summary>
    public ThreatParts? Parts { get; init; }

    /// <summary>Nothing there.</summary>
    public static ThreatReport None { get; } = new(ThreatGrade.Harmless, 0, 0, 0, "no monster near");
}

/// <summary>The parts of a <see cref="ThreatReport"/>.</summary>
/// <param name="AtOnce">How many are taken to strike at them.</param>
/// <param name="HitsPerSecond">How many of their blows hit them a second, all of them at them.</param>
/// <param name="KillSeconds">How long the character is taken to need for all of them, one after the other (0 when the character does not fight them).</param>
/// <param name="Held">The share of the time their blows hold them where the character stands.</param>
/// <param name="Striking">The share of their stay each is taken to strike for: they die one by one.</param>
/// <param name="Blasts">What those that blow up as they die take, in points.</param>
/// <param name="Healed">What their potions give back meanwhile, in points.</param>
/// <param name="PerSecond">What they take a second by what it is made of ("Physical" and the elements), in points; what misses them is not in it.</param>
public sealed record ThreatParts(int AtOnce, double HitsPerSecond, double KillSeconds, double Held, double Striking, double Blasts, double Healed, IReadOnlyDictionary<string, double> PerSecond);

/// <summary>What an area is to them.</summary>
/// <param name="Packs">Its ordinary packs, the worst kind of them: what travelling through it has to do with.</param>
/// <param name="Encounter">
/// The worst of those who stand there for certain, with their guards and curses (<see cref="ThreatReport.None"/> where nobody
/// does): what a quest there has to do with.
/// </param>
public sealed record AreaThreat(ThreatReport Packs, ThreatReport Encounter)
{
    /// <summary>A pack of each kind that stands there: what the area does to them on the whole, where <see cref="Packs"/> is the worst of it. That one alone unless told otherwise.</summary>
    public IReadOnlyList<ThreatReport> Kinds { get; init; } = [Packs];

    /// <summary>The worse of the two.</summary>
    public ThreatReport Worst => Encounter.LifeShare > Packs.LifeShare ? Encounter : Packs;
}

/// <summary>Short questions over an <see cref="IThreatAssessment"/>.</summary>
internal static class ThreatQuestions
{
    /// <summary>
    /// True when monsters within <paramref name="range"/> of them are more than harmless to their standing still (any at all
    /// without an assessment).
    /// </summary>
    public static bool Disturbed(this IThreatAssessment? threats, MonsterQueries monsters, MainPlayer character, int range)
    {
        var near = monsters.Enemies(character.Position, range);
        return threats is null ? near.Any() : threats.Assess(character, character.Position, [.. near], ThreatStay.Resting).Grade > ThreatGrade.Harmless;
    }
}

/// <summary>
/// Tells whether monsters are a threat to them: by what their blows take of their life at their level, defence, block and
/// resistances, how many they are, how soon they are at them and how long the character means to stay. Everything that asks "is there
/// an enemy near?" in order to fight, flee, wait or leave something lying asks this.
/// </summary>
/// <remarks>Default <see cref="D2Dotnet.Automation.Combat.ThreatAssessment"/>, from the game's tables, for every class and build.</remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IThreatAssessment"/></example>
public interface IThreatAssessment
{
    /// <summary>What <paramref name="monsters"/> are to them when the character stands at <paramref name="spot"/>.</summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="spot">Where the character is, or where the character means to be.</param>
    /// <param name="monsters">The monsters that count there, all of them one group.</param>
    /// <param name="stay">What the character means to do there.</param>
    ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay);

    /// <summary>
    /// What <paramref name="area"/>'s monsters are to them on this difficulty, before the character is there, each fought to the end: a pack
    /// of each kind it has, the worst of them; and apart from it the worst of its super uniques and bosses with their guards
    /// (<see cref="ThreatReport.LifePerSecond"/>: what they take of them a second, at their resistances less their curses).
    /// </summary>
    /// <param name="character">Them, as the character is or would be there (a full life asks whether the character could ever stand it).</param>
    /// <param name="area">Where the character means to go.</param>
    AreaThreat AssessArea(MainPlayer character, AreaId area);

    /// <summary>
    /// The kinds of monsters that stand in <paramref name="area"/> in every game (no more kinds than a game draws for it) and that the
    /// character cannot kill as they are now, by no attack of theirs: immune to it, or as good as. Empty when the character can empty the area,
    /// or another game may bring others.
    /// </summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="area">The area to be emptied.</param>
    IReadOnlyList<MonsterId> CannotKillIn(MainPlayer character, AreaId area) => [];

    /// <summary>
    /// True when the super unique of that name, which <paramref name="area"/> holds in every game, is one the character cannot kill as they are now, by
    /// no attack of theirs: immune to it, or as good as. False for one the area does not place.
    /// </summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="area">Its lair.</param>
    /// <param name="superUnique">Its name in superuniques.txt, with or without its spaces.</param>
    bool CannotKillBoss(MainPlayer character, AreaId area, string superUnique) => false;

    /// <summary>
    /// True when <paramref name="monster"/>, one of the many and no boss, would take the character far too long with every attack they have, or more than all
    /// their mana: immune to them, or as good as. It is fought after all others, and not cleared away before a boss.
    /// </summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="monster">The monster, with the life it has left.</param>
    bool IsBeyond(MainPlayer character, Monster monster) => false;

    /// <summary>
    /// True when a super unique would take the character far too long as this game rolled its modifiers, and not without them: another game may roll others.
    /// </summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="boss">The super unique, with the life it has left.</param>
    bool IsBeyondThisGame(MainPlayer character, Monster boss) => false;
}
