using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>What the character is in the field for, as far as the monsters on their way are concerned.</summary>
public enum FieldPurpose
{
    /// <summary>The monsters themselves: levelling, a level a quest wants cleared, a fight the character was sent into.</summary>
    Monsters,

    /// <summary>Something else than the monsters on the way: a place, a boss, a quest's object.</summary>
    OnOwnWay,

    /// <summary>Some monsters alone, those worth it for gold or for experience (<see cref="FieldMode.OnlyWorth"/>), and chests.</summary>
    Prizes,
}

/// <summary>
/// Which monsters are worth stopping for, by what the character is in the field for and what they are to them
/// (<see cref="IThreatAssessment"/>): levelling fights what it meets; on their way to something, or after champions and
/// chests, what is no danger is passed by, and what is one is fought or gone round.
/// </summary>
/// <remarks>
/// (The Countess's Tower on 2026-12-14, level 65: 112 normal monsters fought for 159 of ten minutes, each pack for being
/// four where a hop landed, not for what it could do to them. At level 12 the same pack is fought as before.)
/// </remarks>
public sealed class Engagement
{
    private readonly IThreatAssessment _threats;
    private readonly MonsterQueries _monsters;
    private readonly FieldMode _field;
    private readonly IWalkState _walk;

    /// <summary>The choice by <paramref name="threats"/>.</summary>
    /// <param name="threats">What monsters are to them.</param>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="field">What the field is played for.</param>
    /// <param name="walk">Whether the character travels.</param>
    public Engagement(IThreatAssessment threats, MonsterQueries monsters, FieldMode field, IWalkState walk)
    {
        ArgumentNullException.ThrowIfNull(threats);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(walk);
        (_threats, _monsters, _field, _walk) = (threats, monsters, field, walk);
    }

    /// <summary>The life (percent) under which whatever hits them is fought, or hopped away from, by any purpose.</summary>
    public const int HurtBelow = 60;

    /// <summary>How many monsters of the character's own level make a pack that one on foot does not run through.</summary>
    public const int PackOnFoot = 3;

    /// <summary>
    /// Whether a hunt for gold is on, and the monster is one it may fight: then a pack that still gives experience at the character's level is fought where one on foot
    /// meets it (null: the hunt fights only what it came for).
    /// </summary>
    public Func<MainPlayer, Monster, bool>? HuntFights { get; init; }

    /// <summary>
    /// Whether the character, on foot, meets the monster: the ground between them is clear (null: never asked, as one who hops past).
    /// </summary>
    public Func<MainPlayer, Monster, bool>? MeetsOnFoot { get; init; }

    // Those of a pack on the way that one on foot is to fight: of the character's level or higher, and enough of them; none otherwise.
    // (What is passed on foot runs after them into the next pack. Kessra, level 51, ran on through five Spike Fiends into nine Dark Lancers of the
    // Ancients' Way, "no danger" by the forecast: 94 % of their life to 52 % in 4 s and out of the game, as from the keep's first level a minute
    // before; run4105 17:27:16-17:27:21, 25 December 2026.)
    private HashSet<UnitId> OnFoot(MainPlayer character, int range)
    {
        if (MeetsOnFoot is not { } meets)
            return [];
        Func<Monster, bool>? counts = Purpose switch
        {
            FieldPurpose.OnOwnWay => m => _monsters.OfTheirLevel(character, m),
            // (Hunting gold it is the same, and a chest is opened with them behind the character. Three chests in a row with three Bone Archers and three Death Clans following, a third
            // of their life lost to them and no trap laid, until nine stood round the character: out of the game with 726 gold; Hell's Jail, level 71, at level 74,
            // run4465 22:15:53-22:16:19, 29 December 2026.)
            FieldPurpose.Prizes when HuntFights is { } fights => m => fights(character, m) && _monsters.GivesExperience(character, m),
            _ => null,
        };
        if (counts is null)
            return [];
        var pack = _monsters.Enemies(character.Position, range).Where(m => counts(m) && meets(character, m)).Select(m => m.Id).ToHashSet();
        return pack.Count >= PackOnFoot ? pack : [];
    }

    /// <summary>What the character is in the field for now.</summary>
    public FieldPurpose Purpose =>
        _walk.Travelling ? FieldPurpose.OnOwnWay
        : _field.OnlyWorth is not null ? FieldPurpose.Prizes
        : _field.Clearing ? FieldPurpose.Monsters
        : _field.Searching ? FieldPurpose.OnOwnWay
        : FieldPurpose.Monsters;

    // True while the level is only crossed for something in it (the seals of the Chaos Sanctuary).
    internal bool LevelCrossed => _field.Passing;

    // True while the character is at an object or a drop, which alone is wanted.
    internal bool AtAnObject => _field.AtAnObject;

    /// <summary>
    /// True for a monster the character came for: all of them when they are what the field is for, those that are worth it
    /// (<see cref="FieldMode.OnlyWorth"/>) when only some are, none on their way to something.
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
    /// and whatever still gives experience at their level (<see cref="MonsterQueries.GivesExperience"/>: where the ordinary
    /// ones do, that is all of them).
    /// </summary>
    /// <param name="character">Them, read afresh.</param>
    public Func<Monster, bool> WorthExperience(Func<MainPlayer> character)
    {
        ArgumentNullException.ThrowIfNull(character);
        // (Read once for the moment, not for each monster: a reading is a whole beat with its guards.)
        MainPlayer? read = null;
        var at = 0L;
        return monster =>
        {
            if (IsPrize(monster))
                return true;
            if (read is null || TimeProvider.System.GetElapsedTime(at) >= ReadFor)
                (read, at) = (character(), TimeProvider.System.GetTimestamp());
            return _monsters.GivesExperience(read, monster);
        };
    }

    /// <summary>What the enemies within <paramref name="range"/> of <paramref name="spot"/> that the character could fight are to them there.</summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="spot">Where the character is, or means to be.</param>
    /// <param name="range">How far off they count.</param>
    /// <param name="stay">What the character means to do there.</param>
    public ThreatReport At(MainPlayer character, Point spot, int range, ThreatStay stay)
    {
        ArgumentNullException.ThrowIfNull(character);
        // (And whatever is on the run to blow up at them, from farther off: it is there before the character is done.)
        return _threats.Assess(character, spot, [.. _monsters.Enemies(spot, range).Concat(_monsters.ComingToBurst(spot)).DistinctBy(m => m.Id)], stay);
    }

    /// <summary>What <paramref name="monsters"/> are to them at <paramref name="spot"/>.</summary>
    public ThreatReport Of(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) => _threats.Assess(character, spot, monsters, stay);

    /// <summary>How far round a landing monsters count: what shoots, and what is at them within the moment the character is there.</summary>
    public const int LandingWithin = 16;

    /// <summary>
    /// What a hop would land them among, on their way to something: those round the landings, passed through, or stood among where
    /// the trip <paramref name="ends"/>. By what they can do to them, not by their number: fourteen Devilkin and Dark Archers
    /// took 24 s of a level 65 Sorceress's Countess run, who lost none of their life to them.
    /// </summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="landings">Where the next hops land, the one that counts last.</param>
    /// <param name="monsters">The monsters in sight.</param>
    /// <param name="ends">True where the trip ends there.</param>
    public ThreatReport Landing(MainPlayer character, IReadOnlyList<Point> landings, IEnumerable<Monster> monsters, bool ends)
    {
        ArgumentNullException.ThrowIfNull(landings);
        ArgumentNullException.ThrowIfNull(monsters);
        return Of(character, landings[^1], [.. monsters.Where(m => landings.Any(p => p.DistanceTo(m.Position) <= LandingWithin))], ends ? ThreatStay.Working : ThreatStay.Hopping);
    }

    // Whether a hop lands them among what is a danger to them, but costs less than standing here to fight it: on their way to something, where the fight with all within
    // range would be deadly and the landing is not, or takes a quarter of it at most: a hop is over in 0.6 s. (Hopping past eight and more took 1.2 % of the character's life on
    // average in 137 of them; stopping to fight where 400 % and more was foreseen took 31 %, half of it or more in 10 of 38, two of them deaths; runs 4200 to 4250, 27 December 2026.) (Three Abyss Knights at the next landing, 36 % of the character's life foreseen; the character stood 19 off for 10 s to
    // shoot at them with 25 about, 4,300 % foreseen, and their bolts took 61 % in 2 s; run4246 11:01:02-11:01:11, 27 December 2026.)
    internal bool HopsOnSooner(MainPlayer character, ThreatReport landing, int range) =>
        Purpose == FieldPurpose.OnOwnWay && !landing.OneBlowKills
        && At(character, character.Position, range, ThreatStay.Fighting) is { Grade: >= ThreatGrade.Deadly } fight
        && (landing.Grade < ThreatGrade.Deadly || landing.LifeShare * CheaperBy < fight.LifeShare);

    // So many times cheaper a deadly landing has to be than the fight.
    private const int CheaperBy = 4;

    /// <summary>
    /// The monsters to fight where the character is now: the wanted ones, a pack of the character's own level met on foot
    /// (<see cref="PackOnFoot"/>), and all of them when those within <paramref name="range"/> are a danger to them or the character is hurt. Worked out once for the moment; asked of each.
    /// </summary>
    /// <param name="character">Them, as just read.</param>
    /// <param name="range">How far off they count.</param>
    public Func<Monster, bool> Choice(MainPlayer character, int range)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (Purpose == FieldPurpose.Monsters)
            return static _ => true;
        if (character.LifePercent < HurtBelow || At(character, character.Position, range, ThreatStay.Working).IsDanger)
            return NotBeyond(character);
        var worth = NotBeyond(character);
        return OnFoot(character, range) is { Count: > 0 } pack ? m => pack.Contains(m.Id) && worth(m) || IsWanted(m) : IsWanted;
    }

    // On their way to something: all but those they cannot kill in good time (IThreatAssessment.IsBeyond), whom a fight only stands still before; asked once of each.
    // (On the way to the Hellforge a trapper stood 13 s before each of three Abyss Knights that shoot from 17 off, for 2 % of the life of each and half of their own, and went home by
    // portal seven times in seven minutes; run4483 02:21:51-02:28:06, 30 December 2026.)
    // (But for those upon them, who do not let them by: Kessra walked on through five Urdars and three Pit Lords as if none were there, no trap laid, 100 % to 44 % of their life
    // in 2 s and out of the game, or home at once, seven times in five minutes, though traps had killed twelve such Urdars; run4488 03:22:07-03:25:07, 30 December 2026.)
    private Func<Monster, bool> NotBeyond(MainPlayer character)
    {
        if (Purpose != FieldPurpose.OnOwnWay)
            return static _ => true;
        var beyond = new Dictionary<UnitId, bool>();
        return m => m.Position.DistanceTo(character.Position) <= UponThem || !(beyond.TryGetValue(m.Id, out var known) ? known : beyond[m.Id] = _threats.IsBeyond(character, m));
    }

    /// <summary>
    /// <see cref="Choice"/> as it is at each moment of a fight that goes on: looked at again every quarter of a second, so a
    /// pack thinned out until it is no danger any more is left for what the character came for.
    /// </summary>
    /// <param name="character">Them, read afresh.</param>
    /// <param name="range">How far off they count.</param>
    /// <param name="time">The clock's time.</param>
    public Func<Monster, bool> Choosing(Func<MainPlayer> character, int range, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(time);
        Func<Monster, bool>? choice = null;
        var at = default(DateTimeOffset);
        return monster =>
        {
            if (choice is null || time.GetUtcNow() - at >= LooksAgain)
                (choice, at) = (Choice(character(), range), time.GetUtcNow());
            return choice(monster);
        };
    }

    // How long a reading of the character counts for the monsters asked about one after another: one frame of the game (25 a second), before which nothing about them changes.
    private static readonly TimeSpan ReadFor = TimeSpan.FromMilliseconds(40);

    // So near, one is at arm's length within a second, and a walk does not shake it off.
    private const int UponThem = 10;

    private static readonly TimeSpan LooksAgain = TimeSpan.FromMilliseconds(250);
}
