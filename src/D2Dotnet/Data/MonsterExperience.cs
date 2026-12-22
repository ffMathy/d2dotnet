using System.Collections.Immutable;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// What a kill gives a character in experience, worked out from the game's tables as the game does: monstats.txt's share of
/// monlvl.txt's experience for the monster's level, more for a champion and a unique with its minions, less the further the
/// monster is from the character's level, and less again from level 70 on (experience.txt's ExpRatio).
/// </summary>
/// <remarks>
/// The rules the tables do not hold (the gap's steps, the elite kinds' shares and levels) are of Maxroll's "Experience" page
/// (maxroll.gg/d2/resources/experience) and the D2R Experience Calculations reference (d2r-experience-calculator.pages.dev),
/// which agree, the gap's steps with classic.battle.net's experience page too; all read 14 December 2026. The two that the
/// tables do hold, monlvl.txt's numbers and the ratio from level 70, are read from them and are as those pages have them. Not in
/// it: terror zones, more players, and the bonuses of shrines and gear, which favour no monster over another.
/// </remarks>
public sealed class MonsterExperience
{
    // What is left of 256 for a monster 5 levels below them and less, 6, 7, 8, 9, and 10 and more.
    private static readonly ImmutableArray<int> Below = [256, 207, 159, 110, 61, 13];

    // The same above them, which counts under level 25 only.
    private static readonly ImmutableArray<int> Above = [256, 225, 174, 92, 38, 5];

    // The gap that costs nothing; the level from which a higher monster gives the share their level is of its.
    private const int FreeGap = 5, GrownUp = 25;

    private readonly GameDatabase _data;
    private readonly Lazy<(ExcelTable Monsters, ExcelTable Levels, ExcelTable Experience, Dictionary<string, int> Rows)> _tables;

    /// <summary>Reads <paramref name="data"/>'s tables on first use.</summary>
    public MonsterExperience(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _tables = new(() =>
        {
            var monsters = data.GetRequiredTable("monstats");
            var rows = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var row = 0; row < monsters.RowCount; row++)
                rows.TryAdd(monsters.GetString(row, "Id"), row);
            return (monsters, data.GetRequiredTable("monlvl"), data.GetRequiredTable("experience"), rows);
        });
    }

    /// <summary>The experience a kill gives; 0 for a monster that is not in the tables.</summary>
    /// <param name="monster">Its class.</param>
    /// <param name="type">Normal, or one of the elite kinds.</param>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="areaLevel">The level of the area's monsters in it (<see cref="LevelInfo.MonsterLevelIn"/>); 0: the monster's own.</param>
    /// <param name="level">Their level.</param>
    public double Of(MonsterId monster, MonsterType type, Difficulty difficulty, int areaLevel, int level)
    {
        if (_data.Monsters.Find(monster) is not { } info || !_tables.Value.Rows.TryGetValue(info.Code, out var row))
            return 0;
        var (monsters, levels, _, _) = _tables.Value;
        var suffix = difficulty switch { Difficulty.Nightmare => "(N)", Difficulty.Hell => "(H)", _ => "" };
        var own = LevelOf(monster, MonsterType.Normal, difficulty, areaLevel);
        double share = monsters.GetInt32(row, "Exp" + suffix);
        var plain = monsters.GetInt32(row, "noRatio") != 0
            ? share
            : share * levels.GetInt32(levels.FindRow("Level", own) ?? own, "L-XP" + suffix) / 100;
        return plain * Worth(type, own, level) * LateShare(level);
    }

    /// <summary>The level a monster stands at: its area's past Normal, its own in Normal and for the act bosses; 2 more for a champion, 3 for a unique and its minions.</summary>
    /// <param name="monster">Its class.</param>
    /// <param name="type">Normal, or one of the elite kinds.</param>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="areaLevel">The level of the area's monsters in it; 0: the monster's own.</param>
    public int LevelOf(MonsterId monster, MonsterType type, Difficulty difficulty, int areaLevel)
    {
        var level = areaLevel;
        if (_data.Monsters.Find(monster) is { } info && _tables.Value.Rows.TryGetValue(info.Code, out var row))
        {
            var monsters = _tables.Value.Monsters;
            if (difficulty == Difficulty.Normal || areaLevel <= 0 || monsters.GetInt32(row, "boss") != 0)
                level = monsters.GetInt32(row, "Level" + difficulty switch { Difficulty.Nightmare => "(N)", Difficulty.Hell => "(H)", _ => "" });
        }

        return Math.Min(99, level + More(type));
    }

    /// <summary>
    /// What a kill is worth beside that of an ordinary monster of their own level: 1 for that one, 0.05 for one ten levels below
    /// them, three times as much for a champion and five times for a unique or its minions, by the level each stands at.
    /// </summary>
    /// <param name="type">Normal, or one of the elite kinds.</param>
    /// <param name="monsterLevel">The level of the area's ordinary monsters, or a boss's own.</param>
    /// <param name="level">Their level.</param>
    public static double Worth(MonsterType type, int monsterLevel, int level) => Share(type) * GapShare(level, Math.Min(99, monsterLevel + More(type)));

    /// <summary>The share of a monster's experience that is left for the gap between the two levels.</summary>
    /// <param name="level">Their level.</param>
    /// <param name="monsterLevel">The monster's, with what its kind adds.</param>
    public static double GapShare(int level, int monsterLevel)
    {
        var gap = monsterLevel - level;
        if (gap > 0 && level >= GrownUp)
            return (double)level / monsterLevel;
        var steps = gap > 0 ? Above : Below;
        return steps[Math.Clamp(Math.Abs(gap) - FreeGap, 0, steps.Length - 1)] / 256.0;
    }

    /// <summary>The share that is left from level 70 on, whatever the monster (experience.txt's ExpRatio).</summary>
    /// <param name="level">Their level.</param>
    public double LateShare(int level)
    {
        var table = _tables.Value.Experience;
        var column = table.GetColumnIndex("ExpRatio");
        var label = table.GetColumnIndex("Level");
        for (var row = 0; row < table.RowCount; row++)
        {
            if (table.GetString(row, label) == level.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return table.GetInt32(row, column) / 1024.0;
        }

        return 1;
    }

    private static double Share(MonsterType type) => type switch
    {
        MonsterType.Champion => 3,
        MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Minion => 5,
        _ => 1,
    };

    private static int More(MonsterType type) => type switch
    {
        MonsterType.Champion => 2,
        MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Minion => 3,
        _ => 0,
    };
}
