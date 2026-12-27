using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>How a missile makes the ground dangerous.</summary>
public enum MissileHazardKind
{
    /// <summary>It lies where it was made and hurts whoever stands in it: a fire wall, a meteor's flames, a poison cloud.</summary>
    Lingering,

    /// <summary>It moves slowly and goes through what it hits: a shaman's inferno, a mummy's poison breath.</summary>
    Sweeping,

    /// <summary>It hurts nobody itself yet, but what it marks is about to: where a Meteor comes down, a Blizzard falls.</summary>
    Falling,
}

/// <summary>A missile class that makes the ground it is on dangerous, as missiles.txt and skills.txt have it.</summary>
/// <param name="Name">The missiles.txt name.</param>
/// <param name="Kind">How it does.</param>
/// <param name="Element">The element of its damage; null for a physical one.</param>
/// <param name="Reach">How far from it (subtiles) one is hurt.</param>
/// <param name="Damage">What it does to someone in it.</param>
public sealed record MissileHazard(string Name, MissileHazardKind Kind, Element? Element, int Reach, MissileDamage Damage)
{
    /// <summary>How long one is poisoned once out of it, in seconds (missiles.txt's or the skill's <c>ELen</c>); 0 for any other element.</summary>
    public double PoisonedFor { get; init; }

    /// <summary>The resistance stat that takes from its damage, or null for none.</summary>
    public StatId? Resistance => Element switch
    {
        Game.Element.Fire => StatId.FireResist,
        Game.Element.Cold => StatId.ColdResist,
        Game.Element.Lightning => StatId.LightningResist,
        Game.Element.Poison => StatId.PoisonResist,
        Game.Element.Magic => StatId.MagicResist,
        _ => null,
    };
}

/// <summary>A missile's damage by level: the <c>EMin</c>, <c>EMax</c>, <c>MinDamage</c>, <c>MaxDamage</c> columns and what each level adds.</summary>
public sealed class MissileDamage
{
    // The levels from which the next of the five per-level columns counts: levels 2 to 8, 9 to 16, 17 to 22, 23 to 28, 29 on.
    private static readonly ImmutableArray<int> Brackets = [2, 9, 17, 23, 29];

    private readonly double _base;
    private readonly ImmutableArray<double> _perLevel;
    private readonly double _scale, _hits;

    internal MissileDamage(double atFirst, ImmutableArray<double> perLevel, double scale, double hits) => (_base, _perLevel, _scale, _hits) = (atFirst, perLevel, scale, hits);

    /// <summary>The average damage a second standing in it (a hit every frame, 25 a second, unless the missile waits between hits), before resistance.</summary>
    /// <param name="level">The level it is cast at.</param>
    public double PerSecond(int level) => PerHit(level) * _hits;

    /// <summary>The average damage of one hit of it, before resistance.</summary>
    /// <param name="level">The level it is cast at.</param>
    public double PerHit(int level)
    {
        var sum = _base;
        for (var i = 0; i < Brackets.Length; i++)
        {
            var end = i + 1 < Brackets.Length ? Brackets[i + 1] - 1 : int.MaxValue;
            sum += Math.Max(0, Math.Min(level, end) - Brackets[i] + 1) * _perLevel[i];
        }

        return sum * _scale;
    }

    internal bool IsAny => _base > 0 || _perLevel.Any(p => p > 0);
}

/// <summary>
/// The missiles that make the ground dangerous (a fire, a poison cloud, a storm, where a meteor comes down), and who makes
/// each: the skills of a character class, or the monsters.
/// </summary>
/// <remarks>
/// Only what the server makes hurts: a missile named in the tables' client columns alone (<c>firesmall</c>, the little
/// flames round every Meteor's impact, whoever cast it) is for the look, and no hazard.
/// </remarks>
public sealed class MissileHazards
{
    // Frames (25 a second) below which a missile is gone before anyone could step out of it: 0.8 s.
    private const int LastsAtLeast = 20;

    // The fastest one that can be stepped out of the way of; a nova (24) or a bolt (30) is past them first.
    private const int SweepsAtMost = 20;

    // The character is hurt when the missile touches them: its size and theirs, 2 subtiles, and one to spare.
    private const int FlameReach = 3;
    private const int MostReach = 8;

    private static readonly ImmutableArray<string> ServerColumns =
        ["SubMissile1", "SubMissile2", "SubMissile3", "HitSubMissile1", "HitSubMissile2", "HitSubMissile3", "HitSubMissile4"];

    private static readonly ImmutableArray<string> ClientColumns =
    [
        "CltSubMissile1", "CltSubMissile2", "CltSubMissile3", "CltHitSubMissile1", "CltHitSubMissile2", "CltHitSubMissile3", "CltHitSubMissile4",
    ];

    private static readonly ImmutableArray<string> SkillServerColumns = ["srvmissile", "srvmissilea", "srvmissileb", "srvmissilec"];

    private static readonly ImmutableArray<string> SkillClientColumns = ["cltmissile", "cltmissilea", "cltmissileb", "cltmissilec", "cltmissiled"];

    private static readonly ImmutableArray<string> MonsterMissileColumns = ["MissA1", "MissA2", "MissS1", "MissS2", "MissS3", "MissS4", "MissC", "MissSQ"];

    private readonly Dictionary<string, MissileHazard> _hazards = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<SkillId>> _skills = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<MonsterId>> _monsters = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _looks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads them from <paramref name="data"/>'s missiles.txt, skills.txt and monstats.txt; empty without missiles.txt or skills.txt.</summary>
    public MissileHazards(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.GetTable("missiles") is not { } missiles || data.GetTable("skills") is not { } skills)
            return;
        var rows = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; row < missiles.RowCount; row++)
        {
            if (missiles.GetString(row, "Missile") is { Length: > 0 } name)
                rows.TryAdd(name, row);
        }

        _known.UnionWith(rows.Keys);
        var skillRows = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; row < skills.RowCount; row++)
        {
            if (skills.GetString(row, "skill") is { Length: > 0 } name)
                skillRows.TryAdd(name, row);
        }

        var tables = new Tables(missiles, skills, rows, skillRows);
        var monsters = data.GetTable("monstats");
        FindLooks(tables, monsters);
        FindMakers(tables, monsters);
        foreach (var (name, row) in rows)
        {
            if (!_looks.Contains(name) && Read(tables, name, row) is { } hazard)
                _hazards[name] = hazard;
        }
    }

    /// <summary>Every missile that makes the ground dangerous.</summary>
    public IReadOnlyCollection<MissileHazard> All => _hazards.Values;

    /// <summary>The danger of missile <paramref name="name"/>, or null when it is none (or not known).</summary>
    public MissileHazard? Find(string name) => _hazards.GetValueOrDefault(name);

    /// <summary>True when missiles.txt has the missile.</summary>
    public bool Knows(string name) => _known.Contains(name);

    /// <summary>The skills of the character classes that make it (with their sub-missiles and their look); empty when it is a monster's alone.</summary>
    public IReadOnlySet<SkillId> ClassSkillsOf(string name) => _skills.TryGetValue(name, out var skills) ? skills : FrozenSet<SkillId>.Empty;

    /// <summary>The monsters that make it, by their skills and missiles in monstats.txt.</summary>
    public IReadOnlySet<MonsterId> MonstersOf(string name) => _monsters.TryGetValue(name, out var monsters) ? monsters : FrozenSet<MonsterId>.Empty;

    private sealed record Tables(ExcelTable Missiles, ExcelTable Skills, Dictionary<string, int> MissileRows, Dictionary<string, int> SkillRows);

    private static IEnumerable<string> Named(ExcelTable table, int row, ImmutableArray<string> columns) =>
        columns.Select(c => table.GetString(row, c)).Where(n => n.Length > 0);

    // Those the client alone makes, for the look of something else.
    private void FindLooks(Tables tables, ExcelTable? monsters)
    {
        foreach (var row in tables.MissileRows.Values)
            _looks.UnionWith(Named(tables.Missiles, row, ClientColumns));
        foreach (var row in tables.SkillRows.Values)
            _looks.UnionWith(Named(tables.Skills, row, SkillClientColumns));
        foreach (var row in tables.MissileRows.Values)
            _looks.ExceptWith(Named(tables.Missiles, row, ServerColumns));
        foreach (var row in tables.SkillRows.Values)
            _looks.ExceptWith(Named(tables.Skills, row, SkillServerColumns));
        for (var row = 0; monsters is not null && row < monsters.RowCount; row++)
            _looks.ExceptWith(Named(monsters, row, MonsterMissileColumns));
        // (One whose damage is a skill's is the skill's doing, whatever column names it.)
        _looks.RemoveWhere(m => tables.MissileRows.TryGetValue(m, out var row) && !tables.Missiles.IsEmpty(row, tables.Missiles.GetColumnIndex("Skill")));
    }

    private static HashSet<string> Tree(Tables tables, IEnumerable<string> missiles)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new Queue<string>(missiles);
        while (next.TryDequeue(out var missile))
        {
            if (!seen.Add(missile) || !tables.MissileRows.TryGetValue(missile, out var row))
                continue;
            foreach (var made in Named(tables.Missiles, row, ServerColumns).Concat(Named(tables.Missiles, row, ClientColumns)))
                next.Enqueue(made);
        }

        return seen;
    }

    private void FindMakers(Tables tables, ExcelTable? monsters)
    {
        var id = tables.Skills.FindColumn("*Id", "Id");
        var made = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, row) in tables.SkillRows)
        {
            var missiles = Tree(tables, Named(tables.Skills, row, SkillServerColumns).Concat(Named(tables.Skills, row, SkillClientColumns)));
            made[name] = missiles;
            if (id >= 0 && tables.Skills.GetString(row, "charclass").Length > 0 && tables.Skills.TryGetInt64(row, id, out var value))
            {
                foreach (var missile in missiles)
                    Add(_skills, missile, (SkillId)value);
            }
        }

        // (missiles.txt's own word on whose damage it is.)
        foreach (var (name, row) in tables.MissileRows)
        {
            if (tables.SkillRows.TryGetValue(tables.Missiles.GetString(row, "Skill"), out var skill) && tables.Skills.GetString(skill, "charclass").Length > 0
                && id >= 0 && tables.Skills.TryGetInt64(skill, id, out var value))
                Add(_skills, name, (SkillId)value);
        }

        if (monsters is null)
            return;
        FindPets(tables, monsters, made, id);
        var monsterId = monsters.FindColumn("*hcIdx", "hcIdx");
        for (var row = 0; row < monsters.RowCount; row++)
        {
            if (monsterId < 0 || !monsters.TryGetInt64(row, monsterId, out var value))
                continue;
            foreach (var missile in Tree(tables, Named(monsters, row, MonsterMissileColumns)))
                Add(_monsters, missile, (MonsterId)value);
            for (var i = 1; i <= 8; i++)
            {
                if (made.TryGetValue(monsters.GetString(row, $"Skill{i}"), out var missiles))
                {
                    foreach (var missile in missiles)
                        Add(_monsters, missile, (MonsterId)value);
                }
            }
        }
    }

    // What a class's own pets and traps shoot is its skill's (skills.txt's summon column): a Necromancer's mages, an Assassin's
    // sentries. The tables name only the first of a numbered family (necromage1; the game takes the one of the mage's element),
    // so the others of it go with it.
    private void FindPets(Tables tables, ExcelTable monsters, Dictionary<string, HashSet<string>> made, int id)
    {
        var rows = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; row < monsters.RowCount; row++)
            rows.TryAdd(monsters.GetString(row, "Id"), row);
        foreach (var skill in tables.SkillRows.Values)
        {
            if (id < 0 || tables.Skills.GetString(skill, "charclass").Length == 0 || !tables.Skills.TryGetInt64(skill, id, out var value)
                || !rows.TryGetValue(tables.Skills.GetString(skill, "summon"), out var pet))
                continue;
            var skills = Enumerable.Range(1, 8).Select(i => monsters.GetString(pet, $"Skill{i}"))
                .Concat(Enumerable.Range(1, 5).Select(i => tables.Skills.GetString(skill, $"sumskill{i}")));
            foreach (var missile in Tree(tables, Named(monsters, pet, MonsterMissileColumns)).Concat(skills.SelectMany(s => made.GetValueOrDefault(s) ?? [])))
            {
                Add(_skills, missile, (SkillId)value);
                if (!char.IsAsciiDigit(missile[^1]))
                    continue;
                var family = missile.TrimEnd("0123456789".ToCharArray());
                foreach (var other in tables.MissileRows.Keys.Where(m => m.Length > family.Length && m.StartsWith(family, StringComparison.OrdinalIgnoreCase)
                             && m.AsSpan(family.Length).IndexOfAnyExceptInRange('0', '9') < 0))
                    Add(_skills, other, (SkillId)value);
            }
        }
    }

    private static void Add<T>(Dictionary<string, HashSet<T>> sets, string missile, T value)
    {
        if (!sets.TryGetValue(missile, out var set))
            sets[missile] = set = [];
        set.Add(value);
    }

    private static MissileHazard? Read(Tables tables, string name, int row)
    {
        var table = tables.Missiles;
        if (Read(tables, name, row, table) is not { Element: Element.Poison } poison)
            return Read(tables, name, row, table);
        var skilled = tables.SkillRows.TryGetValue(table.GetString(row, "Skill"), out var skill);
        return poison with { PoisonedFor = (skilled ? tables.Skills.GetInt32(skill, "ELen") : table.GetInt32(row, "ELen")) / 25.0 };
    }

    private static MissileHazard? Read(Tables tables, string name, int row, ExcelTable table)
    {
        var velocity = table.GetInt32(row, "Vel");
        var frames = Frames(table.GetString(row, "Range"));
        if (frames < LastsAtLeast || velocity is < 0 or > SweepsAtMost)
            return null;
        var (element, damage) = DamageOf(tables, row);
        var collides = table.GetInt32(row, "CollideType") != 0;
        if (velocity > 0)
            // (Lightning that moves is a bolt or a beam: dodged off its line, not stepped out of.)
            return collides && damage.IsAny && !table.GetBoolean(row, "CollideKill") && element is not (null or Element.Lightning)
                ? new MissileHazard(name, MissileHazardKind.Sweeping, element, FlameReach, damage) : null;

        // What is about to come down where it lies: it bursts there at its end, or makes others that hurt.
        // (2, 38 and 40: the siege's catapults, whose balls burst into a cloud, into charged bolts and into spikes. Three spikes of one took 58 % of a Sorceress's
        // life in Hell within a second, the ball seen lying there for the second before; run4247 11:28:53, 27 December 2026.)
        var falls = table.GetInt32(row, "pSrvHitFunc") is 1 or 2 or 13 or 14 or 38 or 40 or 56;
        var made = Named(table, row, ServerColumns).Where(tables.MissileRows.ContainsKey).Select(m => DamageOf(tables, tables.MissileRows[m])).FirstOrDefault(d => d.Damage.IsAny);
        // (The spikes' own damage is the monster's, in none of missiles.txt's columns: what they leave on the ground stands for it, and no resistance helps.)
        if (falls && !damage.IsAny && made.Damage is null && Later(tables, name) is { } later)
            return new MissileHazard(name, MissileHazardKind.Falling, null, MostReach, later);
        if (falls && (damage.IsAny || made.Damage is not null) || !collides && made.Damage is not null)
            return new MissileHazard(name, MissileHazardKind.Falling, element ?? made.Element, BurstReach(tables, name, row), damage.IsAny ? damage : made.Damage!);
        return collides && damage.IsAny
            ? new MissileHazard(name, MissileHazardKind.Lingering, element, FlameReach + (table.GetInt32(row, "Size") >= 3 ? 1 : 0), damage) : null;
    }

    // The damage of what the missiles it bursts into make in their turn; null: none.
    private static MissileDamage? Later(Tables tables, string name) =>
        Tree(tables, [name]).Where(m => tables.MissileRows.ContainsKey(m)).Select(m => DamageOf(tables, tables.MissileRows[m]).Damage).FirstOrDefault(d => d.IsAny);

    // The frames of a Range that may be a formula ("90 +  (lvl *  25)": 90); one that starts with none lasts.
    private static int Frames(string range)
    {
        var digits = range.TakeWhile(char.IsAsciiDigit).Count();
        return digits == 0 ? range.Length == 0 ? 0 : 100 : int.Parse(range.AsSpan(0, digits), CultureInfo.InvariantCulture);
    }

    // How far round it the burst or the storm reaches: the hit's own radius, the storm's, or that of the skill that casts it
    // (Meteor 6, Blizzard 7), and one to spare.
    private static int BurstReach(Tables tables, string name, int row)
    {
        var radius = Math.Max(tables.Missiles.GetInt32(row, "sHitPar1"), tables.Missiles.GetInt32(row, "Param1"));
        foreach (var skill in tables.SkillRows.Values)
        {
            if (Named(tables.Skills, skill, SkillServerColumns).Contains(name, StringComparer.OrdinalIgnoreCase))
                radius = Math.Max(radius, tables.Skills.GetInt32(skill, "Param1"));
        }

        // (Into missiles that fly off, all round: past the farthest a few of them would still hit together.)
        if (Named(tables.Missiles, row, ServerColumns).Any(m => tables.MissileRows.TryGetValue(m, out var made) && tables.Missiles.GetInt32(made, "Vel") > 0))
            return MostReach;
        return Math.Clamp(radius + 1, FlameReach, MostReach);
    }

    private static (Element? Element, MissileDamage Damage) DamageOf(Tables tables, int row)
    {
        var table = tables.Missiles;
        // (A hit every frame; every so many when the missile waits between them.)
        var hits = table.GetBoolean(row, "NextHit") && table.GetInt32(row, "NextDelay") is > 0 and var delay ? 25.0 / delay : 25.0;
        return tables.SkillRows.TryGetValue(table.GetString(row, "Skill"), out var skill)
            ? Columns(tables.Skills, skill, ("MinDam", "MaxDam"), ("EMinLev", "EMaxLev"), hits)
            : Columns(table, row, ("MinDamage", "MaxDamage"), ("MinELev", "MaxELev"), hits);
    }

    private static (Element? Element, MissileDamage Damage) Columns(ExcelTable table, int row, (string Least, string Most) physical, (string Least, string Most) elemental, double hits)
    {
        double Half(string a, string b) => (table.GetInt32(row, a) + table.GetInt32(row, b)) / 2.0;
        var perLevel = Enumerable.Range(1, 5).Select(i => Half($"{elemental.Least}{i}", $"{elemental.Most}{i}") + Half($"MinLevDam{i}", $"MaxLevDam{i}")).ToImmutableArray();
        return (SkillTraits.ElementOf(table.GetString(row, "EType")),
            new MissileDamage(Half("EMin", "EMax") + Half(physical.Least, physical.Most), perLevel, Math.Pow(2, table.GetInt32(row, "HitShift")) / 256, hits));
    }
}
