using D2Dotnet.Files;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

// Sources (2026-12-14): The Phrozen Keep's guide to monstats.txt (https://d2mods.info/forum/kb/viewarticle?a=360: life is
// minHP to maxHP times monlvl.txt's HP of the monster's level, in percent; from Nightmare on the level is the area's, but a
// boss's own), and the game's own monumod.txt, whose "constants" name what champions, uniques and their minions get.

/// <summary>What it takes to kill a monster: the life of one like it, and what keeps an attack from hitting it.</summary>
/// <param name="Level">Its level.</param>
/// <param name="Life">The middle life of one of its kind at full health, in points.</param>
/// <param name="Defense">Its defence (armour class).</param>
/// <param name="Block">How often it blocks an attack, in percent.</param>
public sealed record MonsterPower(int Level, double Life, int Defense, int Block);

/// <summary>
/// The <see cref="MonsterPower"/> of every monster by difficulty and area level, from monstats.txt, monlvl.txt and
/// monumod.txt: the game tells a client only the share of its life a monster has left.
/// </summary>
public sealed class MonsterPowers
{
    private sealed record Row(int Level, int Minimum, int Maximum, int Defense, int Block);

    private sealed record Kind(bool NoRatio, bool Boss, Row[] In);

    private readonly Dictionary<string, Kind> _kinds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(int Life, int Defense)[]> _byLevel = [];
    private readonly Dictionary<string, int> _constants = new(StringComparer.OrdinalIgnoreCase);
    private readonly GameDatabase _data;

    /// <summary>Reads <paramref name="data"/>'s tables (no monster is known without them).</summary>
    public MonsterPowers(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        string[] suffixes = ["", "(N)", "(H)"];
        if (data.GetTable("monstats") is { } stats && data.GetTable("monlvl") is { } levels)
        {
            int Cell(ExcelTable table, int row, params string[] names) => table.FindColumn(names) is var c and >= 0 ? table.GetInt32(row, c) : 0;
            var id = stats.GetRequiredColumnIndex("Id");
            for (var row = 0; row < stats.RowCount; row++)
            {
                if (!stats.IsEmpty(row, id))
                    _kinds.TryAdd(stats.GetString(row, id), new Kind(Cell(stats, row, "noRatio", "NoRatio") != 0, Cell(stats, row, "boss") != 0,
                        [.. suffixes.Select(s => new Row(Cell(stats, row, "Level" + s), Cell(stats, row, "minHP" + s, "MinHP" + s), Cell(stats, row, "maxHP" + s, "MaxHP" + s), Cell(stats, row, "AC" + s), Cell(stats, row, "ToBlock" + s)))]));
            }

            // (The expansion's columns, "L-", when there are any: in Hell they give a third more life than the others.)
            for (var row = 0; row < levels.RowCount; row++)
                _byLevel.Add([.. suffixes.Select(s => (Cell(levels, row, "L-HP" + s, "HP" + s), Cell(levels, row, "L-AC" + s, "AC" + s)))]);
        }

        if (data.GetTable("monumod") is { } mods && mods.FindColumn("constants") is var value and >= 0 && mods.FindColumn("*constant desc") is var described and >= 0)
        {
            for (var row = 0; row < mods.RowCount; row++)
            {
                if (!mods.IsEmpty(row, described))
                    _constants.TryAdd(mods.GetString(row, described).Trim(), mods.GetInt32(row, value));
            }
        }
    }

    /// <summary>What monumod.txt gives a kind of monster ("HP", "Damage"...) in the difficulty, in percent; 0 when it does not say.</summary>
    /// <param name="type">Champion, minion or unique.</param>
    /// <param name="what">The bonus as the table names it, such as <c>HP</c>.</param>
    /// <param name="difficulty">The difficulty.</param>
    public int Bonus(MonsterType type, string what, Difficulty difficulty)
    {
        var who = type switch { MonsterType.Champion => "Champion", MonsterType.Minion => "Minion of Unique", MonsterType.Unique or MonsterType.SuperUnique => "Unique", _ => null };
        if (who is null)
            return 0;
        var name = $"{who} {what} % Bonus";
        return difficulty != Difficulty.Normal && _constants.TryGetValue($"{name} ({difficulty})", out var own) ? own : _constants.GetValueOrDefault(name);
    }

    /// <summary>The power of one of a kind, or null when the tables do not know it.</summary>
    /// <param name="monster">Its class.</param>
    /// <param name="type">What it is among its kind.</param>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="areaLevel">The area's monster level in the difficulty (<see cref="LevelInfo.MonsterLevelIn"/>; 0 when unknown).</param>
    public MonsterPower? Of(MonsterId monster, MonsterType type, Difficulty difficulty, int areaLevel)
    {
        if (_data.Monsters.Find(monster) is not { } info || !_kinds.TryGetValue(info.Code, out var kind))
            return null;
        var own = kind.In[(int)difficulty];
        var level = difficulty == Difficulty.Normal || kind.Boss || areaLevel <= 0 ? own.Level : areaLevel;
        level += type switch { MonsterType.Champion => 2, MonsterType.Minion => kind.Boss ? 0 : 3, MonsterType.Unique or MonsterType.SuperUnique => kind.Boss ? 0 : 3, _ => 0 };
        if (_byLevel.Count == 0)
            return null;
        var at = kind.NoRatio ? (Life: 100, Defense: 100) : _byLevel[Math.Clamp(level, 0, _byLevel.Count - 1)][(int)difficulty];
        var life = (own.Minimum + own.Maximum) / 2.0 * at.Life / 100 * (1 + (kind.Boss ? 0 : Bonus(type, "HP", difficulty)) / 100.0);
        return new MonsterPower(level, life, own.Defense * at.Defense / 100, own.Block);
    }
}
