using System.Collections.Frozen;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Activities;

// Stage 52 of docs/architecture.md, section 5.6: the SampleBot's QuestRunner.GuideAreas, BestLevellingAreas, EasierElsewhere
// and PalaceOpen (Quests.cs), moved verbatim. The act she is in, her waypoints and the quest list's checks are read
// through the ILegacyLevelling seam; the guide's places are the ILevellingPlan's; the areas too hard to level in are the
// AreaDifficultyMemory's.

/// <summary>Where to level for a level.</summary>
public interface ILevellingAreaSelector
{
    /// <summary>Where the guides send a character of <paramref name="characterLevel"/>, best last.</summary>
    IReadOnlyList<AreaId> Choose(ActivityContext context, int characterLevel);

    /// <summary>
    /// Waypoint areas of the acts she has reached with monsters below those of <paramref name="tooHard"/> (every one of
    /// which drove her out), not too hard themselves: the two with the highest monster level, best last.
    /// </summary>
    IReadOnlyList<AreaId> EasierThan(IReadOnlyList<AreaId> tooHard, int characterLevel);
}

/// <summary>
/// The default <see cref="ILevellingAreaSelector"/>: the levelling guides' places (Act 1 Normal's Den of Evil, Tristram or
/// the Countess's tower; then the <see cref="ILevellingPlan"/>'s), else the act's areas with the highest monster level
/// she can take, else another act's waypoint areas nearer her level.
/// </summary>
public sealed class LevellingAreaSelector : ILevellingAreaSelector
{
    private readonly ILegacyLevelling _bot;
    private readonly GameDatabase _data;
    private readonly ILevellingPlan _plan;
    private readonly AreaDifficultyMemory _memory;

    /// <summary>A selector reading the world through <paramref name="bot"/> and <paramref name="data"/>.</summary>
    public LevellingAreaSelector(ILegacyLevelling bot, GameDatabase data, ILevellingPlan plan, AreaDifficultyMemory memory)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(memory);
        (_bot, _data, _plan, _memory) = (bot, data, plan, memory);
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
        if (_bot.Act.Difficulty == Difficulty.Normal && _bot.Act.Act == ActId.Act1)
        {
            if (characterLevel < 6)
                return [AreaId.DenOfEvil];
            if (characterLevel < 15)
            {
                return _bot.QuestDone(QuestId.Act1TheSearchForCain)
                    ? [AreaId.Tristram]
                    : [AreaId.TowerCellarLevel1, AreaId.TowerCellarLevel2, AreaId.TowerCellarLevel3, AreaId.TowerCellarLevel4, AreaId.TowerCellarLevel5];
            }
        }

        // The guides' places for the level (the Act 2 tombs, Travincal, Baal's throne, the Chaos Sanctuary, the Pit),
        // when the character can get there (on foot from town, or from a waypoint it has).
        var player = _bot.Player();
        var guided = _plan.Areas(_bot.Act.Difficulty, _bot.Act.Act, characterLevel)
            .Where(a => _bot.Act.FindRoute(_bot.Town, a) is not null
                        || _bot.Act.Levels.Any(l => _bot.HasWaypoint(player, l.Id) && _bot.Act.FindRoute(l.Id, a) is not null))
            // Not Baal's throne while his quest is open: levelling there is his waves, the fight it levels for (back
            // through the portal into wave 4 twice, driven out at 53% each time).
            .Where(a => a != AreaId.ThroneOfDestruction || _bot.QuestDone(QuestId.Act5EveOfDestruction))
            .Where(PalaceOpen)
            .ToList();
        return guided.Count > 0 ? guided : BestLevellingAreas(characterLevel);
    }

    // The palace (its harem and cellars) is kept shut by Jerhyn's guards until the Tainted Sun is done: chosen for
    // levelling before that, she walked into the guards for a minute at a time, again and again (Nightmare, level 49).
    private static readonly FrozenSet<AreaId> Palace = new HashSet<AreaId>([AreaId.HaremLevel1, AreaId.HaremLevel2, AreaId.PalaceCellarLevel1, AreaId.PalaceCellarLevel2, AreaId.PalaceCellarLevel3]).ToFrozenSet();

    private bool PalaceOpen(AreaId area) =>
        !Palace.Contains(area) || _bot.HasWaypoint(_bot.Player(), AreaId.PalaceCellarLevel1)
        || _bot.QuestDone(QuestId.Act2TaintedSun);

    // Areas left out of levelling: a portal leads to Tristram; Andariel's lair and the Den of Evil are quest places.
    private static readonly FrozenSet<AreaId> NotForLevelling = new HashSet<AreaId>([AreaId.Tristram, AreaId.CatacombsLevel4, AreaId.DenOfEvil]).ToFrozenSet();

    /// <summary>
    /// The act's areas to level in, best last: reachable on foot from town, with monsters at most a level above the
    /// character (experience falls off for monsters far below it, and much higher ones kill), the four with the
    /// highest monster level (levels.txt MonLvlEx: the Act 1 Catacombs 11-12, the Tamoe Highland 8...).
    /// </summary>
    public List<AreaId> BestLevellingAreas(int characterLevel)
    {
        var difficulty = _bot.Act.Difficulty;
        var here = _bot.Act.Levels
            .Select(l => (l.Id, Monsters: _data.Levels.Find(l.Id)?.MonsterLevelIn(difficulty) ?? 0))
            .Where(l => l.Monsters > 0 && l.Monsters <= characterLevel + 1 && !NotForLevelling.Contains(l.Id)
                        && l.Id != _bot.Town && _bot.Act.FindRoute(_bot.Town, l.Id) is not null && PalaceOpen(l.Id))
            .OrderBy(l => l.Monsters)
            .TakeLast(4)
            .ToList();

        // Another act's waypoint areas with monsters nearer her level (an act left behind gives next to nothing: Act 2's
        // Maggot Lair at level 33 gave no level in an hour): the waypoint takes her there, and the act's own areas
        // follow once she stands in it.
        var player = _bot.Player();
        var elsewhere = _data.Levels
            .Where(l => l.Act != _bot.Act.Act && l.Act is { } act && _bot.HasBeenInAct(act) && _bot.HasWaypoint(player, l.Id)
                        && !l.Id.IsTown() && !NotForLevelling.Contains(l.Id))
            .Select(l => (l.Id, Monsters: l.MonsterLevelIn(difficulty)))
            .Where(l => l.Monsters > 0 && l.Monsters <= characterLevel + 1)
            .OrderBy(l => l.Monsters)
            .TakeLast(2)
            .ToList();
        var best = here.Count > 0 ? here[^1].Monsters : 0;
        if (elsewhere.Count > 0 && elsewhere[^1].Monsters > best + 3 && best < characterLevel - MonsterQueries.LowExperienceGap)
            return elsewhere.Select(l => l.Id).ToList();
        return here.Select(l => l.Id).ToList();
    }

    // Waypoint areas (not towns) of the acts she has reached, below the lowest monster level of the areas that drove her
    // out, not too hard themselves: the two with the highest monster level.
    /// <inheritdoc/>
    public IReadOnlyList<AreaId> EasierThan(IReadOnlyList<AreaId> tooHard, int characterLevel)
    {
        ArgumentNullException.ThrowIfNull(tooHard);
        var difficulty = _bot.Act.Difficulty;
        int Monsters(AreaId a) => _data.Levels.Find(a)?.MonsterLevelIn(difficulty) ?? 0;
        var below = tooHard.Select(Monsters).Where(m => m > 0).DefaultIfEmpty(characterLevel).Min();
        var player = _bot.Player();
        return _data.Levels
            .Where(l => _bot.HasBeenInAct(l.Act) && _bot.HasWaypoint(player, l.Id) && !l.Id.IsTown()
                        && !NotForLevelling.Contains(l.Id) && !_memory.IsTooHard(l.Id, characterLevel))
            .Select(l => (l.Id, Monsters: Monsters(l.Id)))
            .Where(l => l.Monsters > 0 && l.Monsters < below)
            .OrderBy(l => l.Monsters)
            .TakeLast(2)
            .Select(l => l.Id)
            .ToList();
    }
}
