using System.Collections.Frozen;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>How a skill reaches what it hits: skills of one family can stand in for each other (<see cref="SkillEconomy"/>).</summary>
public enum SkillFamily
{
    /// <summary>It flies at the target: a Fire Bolt, a Fire Ball, an arrow.</summary>
    Flying,

    /// <summary>It comes down on a spot and hits all round it: a Meteor, a Blizzard.</summary>
    AtItsSpot,

    /// <summary>A blow with the weapon.</summary>
    Blow,
}

/// <summary>What a skill would do to a target (<see cref="SkillEconomy.Weigh"/>).</summary>
/// <param name="Skill">The skill.</param>
/// <param name="Damage">What a cast takes off the target, its resistance, defence and block counted, in points.</param>
/// <param name="Casts">The casts until it is dead.</param>
/// <param name="Seconds">How long those take, until the last has hit.</param>
/// <param name="Mana">What they cost.</param>
/// <param name="Worth">The life taken off the target and those beside it.</param>
/// <param name="Rate">The life taken for each second spent, the mana's worth counted as time: the higher the better.</param>
public sealed record SkillWeight(SkillId Skill, double Damage, int Casts, double Seconds, double Mana, double Worth, double Rate);

/// <summary>
/// Which of several skills of one family does best against this very target: the life it has left against what a cast of
/// each takes off it, how long the casts it needs take and what mana they cost. Every number is the game's own
/// (skills.txt, missiles.txt, monstats.txt, monlvl.txt) or hers, so it holds for every class and build.
/// </summary>
public sealed class SkillEconomy
{
    // A cast's missiles that hit one that stands in it: a Blizzard's some 25 shards over a radius of 7, each hitting round
    // itself (the tables' numbers; an estimate by the area they cover, no guide gives a measured one).
    private static readonly FrozenDictionary<SkillId, double> HitsPerCast = new Dictionary<SkillId, double> { [SkillId.Blizzard] = 3 }.ToFrozenDictionary();

    // What mana costs her is a trip to town for a belt of potions: some 30 s for eight, each about half of her mana.
    private const double SecondsForABelt = 30, ManaOfABelt = 8 * 0.5;

    private readonly GameDatabase _data;
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;
    private readonly Func<Difficulty> _difficulty;
    private readonly Lazy<SkillDamage> _damage;
    private readonly Lazy<MonsterPowers> _powers;
    private readonly Lazy<Dictionary<SkillId, Cells>> _cells;

    private sealed record Cells(bool ByWeapon, int WeaponShare, int ToHit, int ToHitPerLevel, int Cooldown, int Radius);

    /// <summary>The weighing over <paramref name="data"/>'s tables.</summary>
    /// <param name="data">The skills and the monsters.</param>
    /// <param name="monsters">The monsters about and what they resist.</param>
    /// <param name="mana">What a cast costs.</param>
    /// <param name="difficulty">The difficulty played.</param>
    public SkillEconomy(GameDatabase data, MonsterQueries monsters, SkillMana mana, Func<Difficulty> difficulty)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(difficulty);
        (_data, _monsters, _mana, _difficulty) = (data, monsters, mana, difficulty);
        _damage = new(() => new SkillDamage(data));
        _powers = new(() => new MonsterPowers(data));
        _cells = new(ReadCells);
    }

    /// <summary>The family of <paramref name="skill"/>; null for one that is not weighed (many missiles a cast, round her, no damage known).</summary>
    public SkillFamily? FamilyOf(SkillId skill)
    {
        if (_data.SkillTraits.Find(skill) is not { } trait || !_cells.Value.TryGetValue(skill, out var cells))
            return null;
        if (cells.ByWeapon && trait.Missiles.Count == 0)
            return SkillFamily.Blow;
        if (!_damage.Value.Deals(skill) && !cells.ByWeapon)
            return null;
        if (trait.AtItsSpot > TimeSpan.Zero)
            return SkillFamily.AtItsSpot;
        // (One missile at the target, whose hit is the damage of the table: not a Charged Bolt's many, nor a Frozen Orb's.)
        return trait.MissileVelocity > 0 && Single.Contains(skill) ? SkillFamily.Flying : null;
    }

    // Those that send one missile with the table's damage at the target (skills.txt's srvmissile, no sub-missiles that do the harm).
    private static readonly FrozenSet<SkillId> Single = new[]
    {
        SkillId.FireBolt, SkillId.FireBall, SkillId.IceBolt, SkillId.IceBlast, SkillId.GlacialSpike, SkillId.Lightning, SkillId.ChainLightning,
        SkillId.BoneSpear, SkillId.BoneSpirit, SkillId.FireArrow, SkillId.ExplodingArrow, SkillId.ColdArrow, SkillId.IceArrow, SkillId.MagicArrow, SkillId.MiasmaBolt,
    }.ToFrozenSet();

    /// <summary>What one full cast of <paramref name="skill"/> takes off <paramref name="monster"/> on average, in points; 0 when it cannot hurt it.</summary>
    public double DamageTo(MainPlayer player, SkillId skill, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var level = SkillLevels.Total(_data, player, skill);
        if (level <= 0 || !_cells.Value.TryGetValue(skill, out var cells))
            return 0;
        int Points(SkillId s) => player.Skills.TryGetValue(s, out var points) ? points.Level : 0;
        var own = _damage.Value.At(skill, level, Points) * HitsPerCast.GetValueOrDefault(skill, 1);
        var resistance = SkillTableAttack.ResistanceOf(skill) is { } stat ? _monsters.Resistance(player, monster, stat) : 0;
        var element = _data.SkillTraits.Find(skill)?.Element;
        foreach (var mastery in player.Skills.Keys)
        {
            if (element is null || _damage.Value.MasteryOf(mastery) is not { } of || of.Element != element)
                continue;
            // (What pierces is counted in what is left of the resistance.)
            if (!of.Pierces)
                own *= 1 + _damage.Value.Mastery(mastery, SkillLevels.Total(_data, player, mastery)) / 100.0;
        }

        var damage = own * (100 - Math.Clamp(resistance, -100, 100)) / 100.0;
        if (!cells.ByWeapon)
            return damage;
        // By the weapon: its own damage against the physical resistance, and it has to hit (defence, levels) and not be blocked.
        double weapon = Math.Max((player.GetStat(StatId.MinDamage) ?? 0) + (player.GetStat(StatId.MaxDamage) ?? 0), (player.GetStat(StatId.TwoHandedMinDamage) ?? 0) + (player.GetStat(StatId.TwoHandedMaxDamage) ?? 0)) / 2.0;
        damage += weapon * cells.WeaponShare / 128 * (100 - Math.Clamp(_monsters.Resistance(player, monster, StatId.DamageReduced), -100, 100)) / 100.0;
        return damage * ChanceToHit(player, monster, cells.ToHit + cells.ToHitPerLevel * (level - 1));
    }

    /// <summary>How often an attack of hers hits the monster (0 to 1): her attack rating against its defence, the levels of both, and its block.</summary>
    // (The Arreat Summit's: 100 * AR / (AR + DR) * 2 * attacker's level / (attacker's + defender's level), from 5 to 95 percent.)
    public double ChanceToHit(MainPlayer player, Monster monster, int skillPercent = 0)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        if (PowerOf(player, monster) is not { } power)
            return 1;
        var rating = ((player.GetStat(StatId.Dexterity) ?? 0) * 5 - 35 + (player.GetStat(StatId.AttackRating) ?? 0)) * (1 + (skillPercent + (player.GetStat(StatId.AttackRatingPercent) ?? 0)) / 100.0);
        var hits = 2.0 * Math.Max(1, rating) / (Math.Max(1, rating) + Math.Max(0, power.Defense)) * player.Level / Math.Max(1, player.Level + power.Level);
        return Math.Clamp(hits, 0.05, 0.95) * (1 - Math.Clamp(power.Block, 0, 75) / 100.0);
    }

    /// <summary>The monster's power where it stands (its difficulty and area); null when the tables do not know it.</summary>
    public MonsterPower? PowerOf(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var difficulty = _difficulty();
        return _powers.Value.Of(monster.Class, monster.Type, difficulty, _data.Levels.Find(player.Area)?.MonsterLevelIn(difficulty) ?? 0);
    }

    /// <summary>The life the monster has left, in points; null when the tables do not know it.</summary>
    public double? LifeLeft(MainPlayer player, Monster monster) =>
        PowerOf(player, monster) is { Life: > 0 } power && monster.LifePercent is { } percent ? power.Life * Math.Max(1, percent) / 100 : null;

    /// <summary>What <paramref name="skill"/> would do to <paramref name="target"/> and those beside it; null when it cannot be told.</summary>
    /// <param name="player">Her.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="target">Whom it is cast at.</param>
    /// <param name="about">Those that may stand in its blast.</param>
    public SkillWeight? Weigh(MainPlayer player, SkillId skill, Monster target, IReadOnlyCollection<Monster> about)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(about);
        if (LifeLeft(player, target) is not { } life || DamageTo(player, skill, target) is not (> 0 and var damage) || !_cells.Value.TryGetValue(skill, out var cells))
            return null;
        var casts = (int)Math.Min(1000, Math.Ceiling(life / damage));
        var cast = player.CastingFrames / 25.0;
        var trait = _data.SkillTraits.Find(skill);
        var seconds = cast + (casts - 1) * Math.Max(cast, cells.Cooldown / 25.0)
                      + (trait?.AtItsSpot > TimeSpan.Zero ? SkillCooldowns.FallOf(skill).TotalSeconds : 0);
        var mana = casts * _mana.ManaCostOf(player, skill);
        var worth = life + about.Where(m => m.Id != target.Id && cells.Radius > 0 && m.Position.DistanceTo(target.Position) <= cells.Radius)
            .Sum(m => Math.Min(LifeLeft(player, m) ?? 0, casts * DamageTo(player, skill, m)));
        return new SkillWeight(skill, damage, casts, seconds, mana, worth, worth / (seconds + mana * SecondsPerMana(player)));
    }

    /// <summary>
    /// The best of <paramref name="candidates"/> that are of the family of <paramref name="chosen"/>, or it when it cannot be
    /// weighed or no other does better. Of two that do the same, the one that costs less mana.
    /// </summary>
    public SkillId Best(MainPlayer player, SkillId chosen, Monster target, IEnumerable<SkillId> candidates)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(candidates);
        if (FamilyOf(chosen) is not { } family)
            return chosen;
        var about = _monsters.Enemies(target.Position, 10).ToList();
        if (Weigh(player, chosen, target, about) is not { } best)
            return chosen;
        foreach (var other in candidates.Where(s => s != chosen && FamilyOf(s) == family))
        {
            if (Weigh(player, other, target, about) is { } weight && (weight.Rate > best.Rate * 1.001 || weight.Rate > best.Rate * 0.999 && weight.Mana < best.Mana))
                best = weight;
        }

        Last = best;
        return best.Skill;
    }

    /// <summary>What <see cref="Best"/> found last, for the log.</summary>
    public SkillWeight? Last { get; private set; }

    /// <summary>
    /// What a point of mana is worth in seconds: its share of a trip to town for a belt of potions, the more the emptier
    /// she is. With a full orb it costs nothing to spend: it comes back by itself.
    /// </summary>
    public static double SecondsPerMana(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var most = player.GetStat(StatId.MaxMana) ?? 0;
        if (most <= 0)
            return 0;
        var empty = 1 - Math.Clamp((player.GetStat(StatId.Mana) ?? 0) / (double)most, 0, 1);
        return SecondsForABelt / (ManaOfABelt * most) * empty * empty;
    }

    private Dictionary<SkillId, Cells> ReadCells()
    {
        var table = _data.GetRequiredTable("skills");
        var id = table.FindColumn("*Id", "Id");
        var cells = new Dictionary<SkillId, Cells>();
        for (var row = 0; row < table.RowCount; row++)
        {
            if (id < 0 || !table.TryGetInt64(row, id, out var skill))
                continue;
            int Cell(string name) => table.GetColumnIndex(name) is var c and >= 0 ? table.GetInt32(row, c) : 0;
            var traits = _data.SkillTraits.Find((SkillId)skill);
            cells.TryAdd((SkillId)skill, new Cells(Cell("SrcDam") > 0, Cell("SrcDam"), Cell("ToHit"), Cell("LevToHit"), Cell("localdelay"),
                // (The blast's radius is a Fire Ball's, a Meteor's and a Blizzard's first parameter: 4, 6 and 7.)
                traits is { Area: true } ? Math.Clamp(Cell("Param1"), 0, 12) : 0));
        }

        return cells;
    }
}
