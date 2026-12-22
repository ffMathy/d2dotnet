using System.Collections.Frozen;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Activities;

// Stage 52 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's QuestRunner.GuideAreas, BestLevellingAreas, EasierElsewhere
// and PalaceOpen (Quests.cs), moved verbatim. The act the character is in, their waypoints and the quest list's checks are read
// through the act's map, the WaypointRegistry and the ILevellingQuests (stage 69, step 17: was the ILegacyLevelling seam);
// the guide's places are the ILevellingPlan's; the areas too hard to level in are the
// AreaDifficultyMemory's.

/// <summary>Where to level for a level.</summary>
/// <remarks>
/// Default <see cref="LevellingAreaSelector"/>: the guides' places (the <see cref="ILevellingPlan"/>'s), else the
/// act's areas with the highest monster level the character can take, else another act's by waypoint. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="ILevellingAreaSelector"/></example>
public interface ILevellingAreaSelector
{
    /// <summary>Where the guides send a character of <paramref name="characterLevel"/>, best last.</summary>
    IReadOnlyList<AreaId> Choose(ActivityContext context, int characterLevel);

    /// <summary>
    /// Waypoint areas of the acts the character has reached with monsters below those of <paramref name="tooHard"/> (every one of
    /// which drove them out), not too hard themselves: the two with the highest monster level, best last.
    /// </summary>
    IReadOnlyList<AreaId> EasierThan(IReadOnlyList<AreaId> tooHard, int characterLevel);
}

/// <summary>
/// The default <see cref="ILevellingAreaSelector"/>: the levelling guides' places (Act 1 Normal's Den of Evil, Tristram or
/// the Countess's tower; then the <see cref="ILevellingPlan"/>'s), else the act's areas with the highest monster level
/// the character can take, else another act's waypoint areas nearer their level.
/// </summary>
public sealed class LevellingAreaSelector : ILevellingAreaSelector
{
    private readonly IActMap _act;
    private readonly ITraveler _traveler;
    private readonly HeartbeatPlayer _player;
    private readonly IWaypointRegistry _waypoints;
    private readonly ILevellingQuests _quests;
    private readonly GameDatabase _data;
    private readonly ILevellingPlan _plan;
    private readonly AreaDifficultyMemory _memory;

    /// <summary>A selector over <paramref name="plan"/>, reading where the character can level.</summary>
    /// <param name="act">The act's map: its difficulty, its levels and routes.</param>
    /// <param name="traveler">The act's town.</param>
    /// <param name="player">Them, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="waypoints">The waypoints the character has and the acts the character has been in.</param>
    /// <param name="quests">Which quests are done.</param>
    /// <param name="data">The levels' acts and monster levels.</param>
    /// <param name="plan">The guide's places.</param>
    /// <param name="memory">The areas too hard to level in.</param>
    public LevellingAreaSelector(IActMap act, ITraveler traveler, HeartbeatPlayer player, IWaypointRegistry waypoints, ILevellingQuests quests,
        GameDatabase data, ILevellingPlan plan, AreaDifficultyMemory memory)
    {
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(memory);
        (_act, _traveler, _player, _waypoints, _quests) = (act, traveler, player, waypoints, quests);
        (_data, _plan, _memory) = (data, plan, memory);
    }

    /// <summary>Whether an area is safe enough for them as the character is (null: not known, and then only the act the character is in is levelled in).</summary>
    public Func<AreaId, bool>? Safe { get; init; }

    /// <summary>What a kill gives them (null: the areas are told apart by their monsters' level alone).</summary>
    public MonsterExperience? Experience { get; init; }

    /// <summary>The kinds of monsters an area is filled with on a difficulty.</summary>
    public Func<AreaId, Difficulty, IEnumerable<MonsterId>>? KindsOf { get; init; }

    /// <summary>The quests' states on the difficulty played (null: not known, and no area is held back by them).</summary>
    public Func<IReadOnlyDictionary<QuestId, QuestStatus>>? QuestStates { get; init; }

    /// <summary>
    /// The place of the latest quest in progress (started and not completed), else of the first not completed; the levelling
    /// goes nowhere past it (see <see cref="NotPast"/>). Null when none is known.
    /// </summary>
    public AreaId? Furthest()
    {
        if (QuestStates?.Invoke() is not { } states)
            return null;
        var hard = Enum.GetValues<QuestId>().Where(q => QuestPlaces.Of(q) is not null).Order().ToList();
        var open = hard.Where(q => !states.GetValueOrDefault(q).IsCompleted()).ToList();
        var going = open.LastOrDefault(q => states.GetValueOrDefault(q) != QuestStatus.None);
        return going != default || open.Count > 0 ? QuestPlaces.Of(going != default ? going : open[0])?.Place : null;
    }

    /// <summary>
    /// Whether <paramref name="area"/> is no later than <paramref name="furthest"/>: of an earlier act, or of its act and numbered
    /// no higher (levels.txt numbers each act's areas in the order they are reached). (The user, 15 December 2026: never level
    /// in a region later than the latest quest in progress; the character had walked all Act 5 to the Worldstone Keep for its experience
    /// while the rescue on Mount Arreat was open.)
    /// </summary>
    public bool NotPast(AreaId area, AreaId? furthest)
    {
        if (furthest is not { } last || _data.Levels.Find(last)?.Act is not { } lastAct || _data.Levels.Find(area)?.Act is not { } act)
            return true;
        return act < lastAct || (act == lastAct && (int)area <= (int)last);
    }

    // The wilderness each act levels in, nearest the town first.
    /// <summary>
    /// Where the levelling guides send a character of the level (Maxroll, d2db: Normal), best last: the Den of Evil to
    /// about 5; Tristram runs (once Cain is free) or the Countess's tower to 15; then the Act 2 tombs, Travincal,
    /// Baal runs, which the bot cannot reach yet: there, and in Nightmare and Hell, the act's areas with the highest
    /// monster level for now (see <see cref="BestLevellingAreas"/>).
    /// </summary>
    public IReadOnlyList<AreaId> Choose(ActivityContext context, int characterLevel) => GuideAreas(characterLevel);

    /// <summary>The guide's areas for <paramref name="characterLevel"/> (see <see cref="Choose"/>).</summary>
    public List<AreaId> GuideAreas(int characterLevel)
    {
        if (_act.Act.Difficulty == Difficulty.Normal && _act.Act.Act == ActId.Act1)
        {
            if (characterLevel < 6)
                return [AreaId.DenOfEvil];
            if (characterLevel < 15)
            {
                return _quests.QuestDone(QuestId.Act1TheSearchForCain)
                    ? [AreaId.Tristram]
                    : [AreaId.TowerCellarLevel1, AreaId.TowerCellarLevel2, AreaId.TowerCellarLevel3, AreaId.TowerCellarLevel4, AreaId.TowerCellarLevel5];
            }
        }

        // The guides' places for the level (the Act 2 tombs, Travincal, Baal's throne, the Chaos Sanctuary, the Pit),
        // when the character can get there (on foot from town, or from a waypoint it has).
        var player = _player.Player();
        var furthest = Furthest();
        var guided = _plan.Areas(_act.Act.Difficulty, _act.Act.Act, characterLevel)
            .Where(a => _act.Act.FindRoute(_traveler.Town, a) is not null
                        || _act.Act.Levels.Any(l => _waypoints.Has(player, l.Id) && _act.Act.FindRoute(l.Id, a) is not null))
            // (Baal's throne also while their quest is open: levelling there is their waves only, never their portal.)
            .Where(PalaceOpen)
            .Where(a => NotPast(a, furthest))
            .ToList();
        var here = guided.Count > 0 ? guided : [.. WavesForTheKeep(BestLevellingAreas(characterLevel), player)];
        // Baal's waves where they can be reached: straight to them, not weighed against clearing other areas (their worth is
        // reckoned from an area cleared, which the waves are not: Worldstone Keep 2 won each time. The user, 15 December 2026:
        // "It should teleport directly to baal and wait for the waves.")
        if (here.Contains(AreaId.ThroneOfDestruction))
            return [AreaId.ThroneOfDestruction];
        return Safe is null || Experience is null ? here : MostExperience(here, characterLevel) is { Count: > 0 } better ? better : here;
    }

    // The Worldstone Keep's levels before the third are not levelled in: Baal's waves are, at the end of the way through
    // them, where they can be reached. (The user, 15 December 2026: "it should skip levels before 3 and only do Baal
    // waves. It's the fastest way.")
    private IReadOnlyList<AreaId> WavesForTheKeep(IReadOnlyList<AreaId> areas, MainPlayer player)
    {
        if (!areas.Any(a => a is AreaId.WorldstoneKeepLevel1 or AreaId.WorldstoneKeepLevel2 or AreaId.WorldstoneKeepLevel3)
            || !(_act.Act.FindRoute(_traveler.Town, AreaId.ThroneOfDestruction) is not null
                 || _act.Act.Levels.Any(l => _waypoints.Has(player, l.Id) && _act.Act.FindRoute(l.Id, AreaId.ThroneOfDestruction) is not null)))
            return areas;
        return [.. areas.Where(a => a is not (AreaId.WorldstoneKeepLevel1 or AreaId.WorldstoneKeepLevel2 or AreaId.WorldstoneKeepLevel3))
            .Prepend(AreaId.ThroneOfDestruction).Distinct()];
    }

    /// <summary>
    /// What <paramref name="area"/> gives them when the character has been all through it (<see cref="MonsterExperience"/>): its packs with a
    /// leader (levels.txt, <see cref="LevelInfo.LeaderPacksIn"/>), and its ordinary monsters where those are fought at all
    /// (<see cref="TooLowIn"/>); 0 without the tables.
    /// </summary>
    public double ExperienceOf(AreaId area, int characterLevel)
    {
        if (Experience is not { } tables || _data.Levels.Find(area) is not { } level)
            return 0;
        var difficulty = _act.Act.Difficulty;
        double Average(MonsterType type) => KindsOf?.Invoke(area, difficulty)
            .Select(kind => tables.Of(kind, type, difficulty, level.MonsterLevelIn(difficulty), characterLevel)).DefaultIfEmpty(0).Average() ?? 0;
        return (level.LeaderPacksIn(difficulty) * PackOfALeader * Average(MonsterType.Unique))
            + (TooLowIn(area, characterLevel).Count > 0 ? 0 : OrdinaryOnes * Average(MonsterType.Normal));
    }

    /// <summary>
    /// The experience a minute <paramref name="area"/> gives them, the trip there and back with it: what it gave at this level
    /// (<see cref="AreaDifficultyMemory.RateOf"/>), else <see cref="ExperienceOf"/> over the time a trip there takes.
    /// </summary>
    // (By what a whole area holds, a big one the character clears in four minutes went before two small ones of a minute each. 15 December 2026.)
    public double PerMinute(AreaId area, int characterLevel) =>
        _memory.RateOf(area) ?? (ExperienceOf(area, characterLevel) / (_memory.TripTo(area) is { } trip && trip > TimeSpan.Zero ? trip : UsualTrip).TotalMinutes);

    // A trip where none was made yet: the middle of those of 14 December 2026.
    private static readonly TimeSpan UsualTrip = TimeSpan.FromMinutes(3);

    // A leader and those by it, five kills alike; and the ordinary ones the character fights in an area, about (22 to 110 a trip in run 2702
    // and 2705). By the ordinary ones alone the Great Marsh passed for two thirds of the Durance of Hate at level 66; measured at
    // each kill there, 14 December 2026: an ordinary one 252 to 874 against 454 to 590, one of a leader's 2,184 against 19,211.
    private const double PackOfALeader = 5, OrdinaryOnes = 60;

    /// <summary>
    /// The ordinary monsters of <paramref name="area"/> when none of them gives their experience worth fighting for
    /// (<see cref="World.MonsterQueries.WorthFightingFor"/>): there only its champions, uniques and bosses are. Empty where one does,
    /// and without the tables.
    /// </summary>
    public IReadOnlyList<MonsterId> TooLowIn(AreaId area, int characterLevel)
    {
        if (Experience is not { } tables || _data.Levels.Find(area) is not { } level)
            return [];
        var difficulty = _act.Act.Difficulty;
        var kinds = KindsOf?.Invoke(area, difficulty).Distinct().ToList() ?? [];
        return kinds.Any(kind => MonsterExperience.Worth(MonsterType.Normal, tables.LevelOf(kind, MonsterType.Normal, difficulty, level.MonsterLevelIn(difficulty)), characterLevel)
            >= World.MonsterQueries.WorthFightingFor) ? [] : kinds;
    }

    // Those of the act's and of every waypoint area of the acts the character has reached that are safe for them, the four whose monsters
    // give them the most, best last; none that give less than half the best. (Level 65 cleared Act 3's temples, level 54, for
    // 50,000 to 100,000 experience a minute: eleven levels below them a monster gives a twentieth. Act 4's City of the Damned,
    // level 57, had given 190,000. 14 December 2026.)
    private List<AreaId> MostExperience(List<AreaId> here, int characterLevel)
    {
        var difficulty = _act.Act.Difficulty;
        var player = _player.Player();
        var furthest = Furthest();
        // (The best first, and whether one is safe asked only of those still in question: that is a fight worked out for each
        // kind of monster there, 14 s for all the waypoints' places. 14 December 2026.)
        var worth = new List<(AreaId Id, double Gives)>();
        foreach (var place in _data.Levels
            .Where(l => here.Contains(l.Id) || (_waypoints.HasBeenInAct(l.Act, _act.Act.Act) && _waypoints.Has(player, l.Id)))
            .Where(l => l.MonsterLevelIn(difficulty) > 0 && !l.Id.IsTown() && !NotForLevelling.Contains(l.Id) && !_memory.IsTooHard(l.Id, characterLevel) && PalaceOpen(l.Id)
                        && NotPast(l.Id, furthest))
            .Select(l => (l.Id, Gives: PerMinute(l.Id, characterLevel)))
            .Reverse().OrderByDescending(l => l.Gives))
        {
            if (worth.Count == 4 || (worth.Count > 0 && place.Gives < worth[0].Gives / 2))
                break;
            if (Safe!(place.Id))
                worth.Add(place);
        }

        // (Once an area is used up, the next is worth going on to only while it gives more than the best does over a whole
        // cycle, its new game and town in it: a City trip of 2 minutes at 500,000 and 45 s besides is 364,000 a minute, more
        // than the River's 212,000 to 284,000 that run2727 went on to. The coordinator's rule, 15 December 2026.)
        if (worth.Count > 1)
            worth = WorthGoingOn(worth, (_memory.TripTo(worth[0].Id) is { } t && t > TimeSpan.Zero ? t : UsualTrip).TotalMinutes, NewGameCost.TotalMinutes);
        return Enumerable.Reverse(worth).Select(l => l.Id).ToList();
    }

    /// <summary>The best (first) and those after it that give more a minute than it does over a cycle of its trip and the new game.</summary>
    internal static List<(AreaId Id, double Gives)> WorthGoingOn(List<(AreaId Id, double Gives)> best, double tripMinutes, double newGameMinutes)
    {
        var cycle = best[0].Gives * tripMinutes / (tripMinutes + newGameMinutes);
        return [best[0], .. best.Skip(1).Where(l => l.Gives > cycle)];
    }

    /// <summary>What a new game and the town after it take, beside a trip (run2727: 17.5 s for the game, about 25 s of town).</summary>
    public TimeSpan NewGameCost { get; init; } = TimeSpan.FromSeconds(45);

    // The palace (its harem and cellars) is kept shut by Jerhyn's guards until the Tainted Sun is done: chosen for
    // levelling before that, the character walked into the guards for a minute at a time, again and again (Nightmare, level 49).
    private static readonly FrozenSet<AreaId> Palace = new HashSet<AreaId>([AreaId.HaremLevel1, AreaId.HaremLevel2, AreaId.PalaceCellarLevel1, AreaId.PalaceCellarLevel2, AreaId.PalaceCellarLevel3]).ToFrozenSet();

    private bool PalaceOpen(AreaId area) =>
        !Palace.Contains(area) || _waypoints.Has(_player.Player(), AreaId.PalaceCellarLevel1)
        || _quests.QuestDone(QuestId.Act2TaintedSun);

    // Areas left out of levelling: a portal leads to Tristram and to the cows; Andariel's and Mephisto's lairs and the Den of Evil are quest
    // places. (At 60 the character levelled on the Council's side of Mephisto's: they are there again in every game.)
    private static readonly FrozenSet<AreaId> NotForLevelling = new HashSet<AreaId>([AreaId.Tristram, AreaId.MooMooFarm, AreaId.CatacombsLevel4, AreaId.DuranceOfHateLevel3, AreaId.DenOfEvil]).ToFrozenSet();

    /// <summary>
    /// The act's areas to level in, best last: reachable on foot from town, with monsters at most a level above the
    /// character (experience falls off for monsters far below it, and much higher ones kill), the four with the
    /// highest monster level (levels.txt MonLvlEx: the Act 1 Catacombs 11-12, the Tamoe Highland 8...).
    /// </summary>
    public List<AreaId> BestLevellingAreas(int characterLevel)
    {
        var difficulty = _act.Act.Difficulty;
        var furthest = Furthest();
        var here = _act.Act.Levels
            .Select(l => (l.Id, Monsters: _data.Levels.Find(l.Id)?.MonsterLevelIn(difficulty) ?? 0))
            .Where(l => l.Monsters > 0 && l.Monsters <= characterLevel + 1 && !NotForLevelling.Contains(l.Id)
                        && l.Id != _traveler.Town && _act.Act.FindRoute(_traveler.Town, l.Id) is not null && PalaceOpen(l.Id) && NotPast(l.Id, furthest))
            .OrderBy(l => l.Monsters)
            .TakeLast(4)
            .ToList();

        // Another act's waypoint areas with monsters nearer their level (an act left behind gives next to nothing: Act 2's
        // Maggot Lair at level 33 gave no level in an hour): the waypoint takes them there, and the act's own areas
        // follow once the character stands in it.
        var player = _player.Player();
        var elsewhere = _data.Levels
            .Where(l => l.Act != _act.Act.Act && l.Act is { } act && _waypoints.HasBeenInAct(act, _act.Act.Act) && _waypoints.Has(player, l.Id)
                        && !l.Id.IsTown() && !NotForLevelling.Contains(l.Id) && NotPast(l.Id, furthest))
            .Select(l => (l.Id, Monsters: l.MonsterLevelIn(difficulty)))
            .Where(l => l.Monsters > 0 && l.Monsters <= characterLevel + 1)
            .Reverse().OrderByDescending(l => l.Monsters).Where(l => Safe?.Invoke(l.Id) != false).Take(2)
            .Reverse().ToList();
        var best = here.Count > 0 ? here[^1].Monsters : 0;
        if (elsewhere.Count > 0 && elsewhere[^1].Monsters > best + 3 && best < characterLevel - MonsterQueries.LowExperienceGap)
            return elsewhere.Select(l => l.Id).ToList();
        return here.Select(l => l.Id).ToList();
    }

    // Waypoint areas (not towns) of the acts the character has reached, below the lowest monster level of the areas that drove them
    // out, not too hard themselves: the two with the highest monster level.
    /// <inheritdoc/>
    public IReadOnlyList<AreaId> EasierThan(IReadOnlyList<AreaId> tooHard, int characterLevel)
    {
        ArgumentNullException.ThrowIfNull(tooHard);
        var difficulty = _act.Act.Difficulty;
        int Monsters(AreaId a) => _data.Levels.Find(a)?.MonsterLevelIn(difficulty) ?? 0;
        var below = tooHard.Select(Monsters).Where(m => m > 0).DefaultIfEmpty(characterLevel).Min();
        var player = _player.Player();
        return _data.Levels
            .Where(l => _waypoints.HasBeenInAct(l.Act, _act.Act.Act) && _waypoints.Has(player, l.Id) && !l.Id.IsTown()
                        && !NotForLevelling.Contains(l.Id) && !_memory.IsTooHard(l.Id, characterLevel))
            .Select(l => (l.Id, Monsters: Monsters(l.Id)))
            .Where(l => l.Monsters > 0 && l.Monsters < below)
            .Reverse().OrderByDescending(l => l.Monsters).Where(l => Safe?.Invoke(l.Id) != false).Take(2)
            .Reverse().Select(l => l.Id)
            .ToList();
    }
}
