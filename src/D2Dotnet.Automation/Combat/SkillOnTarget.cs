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

    /// <summary>It flies by and sends out others all round it, which do the harm: a Frozen Orb.</summary>
    Spraying,
}

/// <summary>
/// What a skill of theirs takes off a monster: the one calculation of it, for the choice of a skill (<see cref="SkillEconomy"/>),
/// the shots still needed (<see cref="ShotsInFlight"/>) and how long a fight takes (<see cref="ThreatAssessment"/>). The
/// skill's damage at their level with its synergies and masteries, the monster's resistance, defence and block, and the life it
/// has left, all from the game's own tables and their own stats, so it holds for every class and build.
/// </summary>
public sealed class SkillOnTarget
{
    // A cast's missiles that hit one that stands in it: a Blizzard's some 25 shards over a radius of 7, each hitting round
    // itself (the tables' numbers; an estimate by the area they cover, no guide gives a measured one).
    private static readonly FrozenDictionary<SkillId, double> HitsPerCast = new Dictionary<SkillId, double> { [SkillId.Blizzard] = 3 }.ToFrozenDictionary();

    private readonly GameDatabase _data;
    private readonly MonsterQueries _monsters;
    private readonly Func<Difficulty> _difficulty;
    private readonly Lazy<SkillDamage> _damage;
    private readonly Lazy<MonsterPowers> _powers;
    private readonly Lazy<Dictionary<SkillId, Cells>> _cells;
    private readonly Dictionary<SkillId, ShareOfLife?> _shares = [];
    private readonly Dictionary<Difficulty, int> _floors = [];

    // The elements a blow carries beside the weapon's own damage, and what resists each. (Not poison, which works over time and does not add up.)
    private static readonly System.Collections.Immutable.ImmutableArray<(StatId Least, StatId Most, StatId Against)> Carried =
    [
        (StatId.FireMinDamage, StatId.FireMaxDamage, StatId.FireResist),
        (StatId.LightningMinDamage, StatId.LightningMaxDamage, StatId.LightningResist),
        (StatId.ColdMinDamage, StatId.ColdMaxDamage, StatId.ColdResist),
        (StatId.MagicMinDamage, StatId.MagicMaxDamage, StatId.MagicResist),
    ];

    private sealed record Cells(bool ByWeapon, int WeaponShare, int ToHit, int ToHitPerLevel, int Radius, double Blast);

    /// <summary>Whether <paramref name="monster"/> has its life back soon once it is let be (<see cref="MonsterQueries.HealsBack"/>).</summary>
    internal bool HealsBack(Monster monster) => _monsters.HealsBack(monster);

    /// <summary>The damage by <paramref name="data"/>'s tables.</summary>
    /// <param name="data">The skills and the monsters.</param>
    /// <param name="monsters">What the monsters resist.</param>
    /// <param name="difficulty">The difficulty played.</param>
    public SkillOnTarget(GameDatabase data, MonsterQueries monsters, Func<Difficulty> difficulty)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(difficulty);
        (_data, _monsters, _difficulty) = (data, monsters, difficulty);
        _damage = new(() => new SkillDamage(data));
        _powers = new(() => new MonsterPowers(data));
        _cells = new(ReadCells);
    }

    /// <summary>The family of <paramref name="skill"/>; null for one that is not weighed (many missiles a cast, round them, no damage known).</summary>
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
        if (trait.Spray is not null)
            return SkillFamily.Spraying;
        // (One missile at the target, whose hit is the damage of the table: not a Charged Bolt's many, which wander.)
        return trait.MissileVelocity > 0 && Single.Contains(skill) ? SkillFamily.Flying : null;
    }

    // Those that send one missile with the table's damage at the target (skills.txt's srvmissile, no sub-missiles that do the harm).
    private static readonly FrozenSet<SkillId> Single = new[]
    {
        SkillId.FireBolt, SkillId.FireBall, SkillId.IceBolt, SkillId.IceBlast, SkillId.GlacialSpike, SkillId.Lightning, SkillId.ChainLightning,
        SkillId.BoneSpear, SkillId.BoneSpirit, SkillId.FireArrow, SkillId.ExplodingArrow, SkillId.ColdArrow, SkillId.IceArrow, SkillId.MagicArrow, SkillId.MiasmaBolt,
    }.ToFrozenSet();

    /// <summary>Whether <paramref name="skill"/> strikes with the weapon's own damage (a blow, an arrow), not as a spell.</summary>
    internal bool StrikesWithTheWeapon(SkillId skill) => _cells.Value.TryGetValue(skill, out var cells) && cells.ByWeapon;

    /// <summary>What one full cast of <paramref name="skill"/> takes off <paramref name="monster"/> on average, in points; 0 when it cannot hurt it.</summary>
    public double DamageTo(MainPlayer player, SkillId skill, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var hits = _data.SkillTraits.Find(skill)?.Spray is { } spray
            ? SprayForecast.Hits(spray, player.Position, monster.Position, monster.Position, TimeSpan.Zero)
            : HitsPerCast.GetValueOrDefault(skill, _damage.Value.Strikes(skill, SkillLevels.Total(_data, player, skill)));
        return hits * DamageOfAHit(player, skill, monster);
    }

    /// <summary>Whether what <paramref name="skill"/> takes is known from the game's tables, before any resistance: with it, nothing taken is an answer and not a gap.</summary>
    internal bool IsKnown(MainPlayer player, SkillId skill)
    {
        var level = SkillLevels.Total(_data, player, skill);
        return level > 0 && _cells.Value.TryGetValue(skill, out var cells)
            && (cells.ByWeapon || ShareOf(skill) is not null || _damage.Value.At(skill, level, s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0) > 0);
    }

    /// <summary>What one hit of <paramref name="skill"/> takes off <paramref name="monster"/> on average, in points: one bolt of a Frozen Orb, one shard of a Blizzard.</summary>
    /// <param name="player">Them.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="monster">The monster.</param>
    public double DamageOfAHit(MainPlayer player, SkillId skill, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var level = SkillLevels.Total(_data, player, skill);
        if (level <= 0 || !_cells.Value.TryGetValue(skill, out var cells))
            return 0;
        if (ShareOf(skill) is { } share)
            return ShareTaken(player, share, monster);
        int Points(SkillId s) => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0;
        var own = _damage.Value.At(skill, level, Points);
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
        // (With what the skill adds to it, and the elements every blow carries, their aura's Holy Fire among them: Aldren, with Zeal's two
        // swings from level 12, went on with Sacrifice, both weighed as one plain blow and Sacrifice free; run3949 20:28-20:31, 23 December 2026.)
        weapon *= 1 + _damage.Value.WeaponPercent(skill, level, Points) / 100.0;
        foreach (var (least, most, against) in Carried)
        {
            if ((player.GetStat(least) ?? 0) + (player.GetStat(most) ?? 0) is > 0 and var carried)
                damage += carried / 2.0 * (100 - Math.Clamp(_monsters.Resistance(player, monster, against), -100, 100)) / 100.0;
        }

        damage += weapon * cells.WeaponShare / 128 * (100 - Math.Clamp(_monsters.Resistance(player, monster, StatId.DamageReduced), -100, 100)) / 100.0;
        return damage * ChanceToHit(player, monster, cells.ToHit + cells.ToHitPerLevel * (level - 1));
    }

    /// <summary>
    /// What a skill that takes a share of the life left (Static Field) is, as skills.txt has it; null for any other.
    /// </summary>
    public ShareOfLife? ShareOf(SkillId skill) => _shares.TryGetValue(skill, out var share) ? share : _shares[skill] = ShareOfLife.Of(_data, skill);

    // A share of the life it has left, lowered by its resistance to the share's element, never below the difficulty's floor
    // (difficultylevels.txt's StaticFieldMin: 33% of its life in Nightmare, 50% in Hell; no other rule for bosses: the Arreat
    // Summit's and purediablo's Static Field pages, https://www.purediablo.com/d2wiki/Static_Field,
    // https://diablo2.diablowiki.net/Static_Field).
    private double ShareTaken(MainPlayer player, ShareOfLife share, Monster monster)
    {
        if (PowerOf(player, monster) is not { Life: > 0 } power || LifeLeft(player, monster) is not { } life)
            return 0;
        var difficulty = _difficulty();
        var floor = (_floors.TryGetValue(difficulty, out var f) ? f : _floors[difficulty] = ShareOfLife.Floor(_data, difficulty)) * power.Life / 100;
        var resistance = Math.Clamp(_monsters.Resistance(player, monster, LifeShare.ResistanceTo(share.Element)), -100, 100);
        return Math.Clamp(life * share.Percent / 100.0 * (100 - resistance) / 100.0, 0, Math.Max(0, life - floor));
    }

    /// <summary>
    /// What a cast of <paramref name="skill"/> at <paramref name="target"/> takes each second from it and those of
    /// <paramref name="about"/> its blast reaches (for a skill round them, every one of them), in points; the cast's time is
    /// their casting frames, or the skill's own wait when that is longer.
    /// </summary>
    public double PerSecond(MainPlayer player, SkillId skill, Monster target, IReadOnlyCollection<Monster> about)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(about);
        var radius = RadiusOf(skill);
        var hit = ShareOf(skill) is not null
            ? about
            : about.Where(m => m.Id != target.Id && radius > 0 && m.Position.DistanceTo(target.Position) <= radius).Append(target);
        var seconds = Math.Max(player.CastingFrames / 25.0, CooldownOf(skill).TotalSeconds);
        return hit.Sum(m => DamageTo(player, skill, m)) / Math.Max(0.04, seconds);
    }

    /// <summary>
    /// Whether <paramref name="monster"/>, of a kind that heals faster than most, heals back a third or more of what the best of <paramref name="attacks"/> takes off it a second, those left out that come down
    /// where it stood a while ago (a Meteor): it is worn down only by a long fight with it alone. False where what they take is not known.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="monster">The monster.</param>
    /// <param name="attacks">The attacks the character fights with.</param>
    // (Four Dark Lords, immune to cold, for a Sorceress of cold with Fire Ball at 490 a second to the 300 they heal: none dead in five minutes and two trips to town;
    // run4282 22:58:55-23:03:44, 27 December 2026. A third, as between dodges and potions the character casts about half as often as they could: at 238 a second to
    // 490, just under the half first asked for, four more of them took eight minutes and 35,000 gold, one left alive; run4283 23:14:47-23:23:13.)
    public bool HealsItBack(MainPlayer player, Monster monster, IEnumerable<SkillId> attacks)
    {
        ArgumentNullException.ThrowIfNull(monster);
        ArgumentNullException.ThrowIfNull(attacks);
        // (Only such a kind: every other game's monsters heal as the ordinary ones do.)
        if (!_monsters.HealsFast(monster))
            return false;
        var best = attacks.Where(a => SkillCooldowns.FallOf(a) == TimeSpan.Zero).Select(a => PerSecond(player, a, monster, [monster])).DefaultIfEmpty(0).Max();
        return best > 0 && PowerOf(player, monster) is { } power && _data.Monsters.Find(monster.Class) is { } kind && HealsMuch * kind.HealsPerSecond * power.Life >= best;
    }

    /// <summary>What <paramref name="monster"/> heals by itself a second, in points; 0 where the tables do not know it.</summary>
    internal double HealsPerSecond(MainPlayer player, Monster monster) =>
        PowerOf(player, monster) is { } power && _data.Monsters.Find(monster.Class) is { } kind ? kind.HealsPerSecond * power.Life : 0;

    // One part in so many of what is taken off it a second, healed back.
    private const int HealsMuch = 3;

    /// <summary>How far one hit of <paramref name="skill"/> strays from its middle damage either way, as a share of it.</summary>
    /// <param name="player">Them.</param>
    /// <param name="skill">The skill.</param>
    public double SwingOf(MainPlayer player, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(player);
        var own = _damage.Value.SwingOf(skill, SkillLevels.Total(_data, player, skill));
        if (!_cells.Value.TryGetValue(skill, out var cells) || !cells.ByWeapon)
            return own;
        double least = player.GetStat(StatId.MinDamage) ?? 0, most = player.GetStat(StatId.MaxDamage) ?? 0;
        return Math.Max(own, least + most <= 0 ? 0 : Math.Clamp((most - least) / (most + least), 0, 1));
    }

    /// <summary>
    /// Their whole attack rating, as the character screen has it: dexterity times 5 less 35, their class's bonus (charstats.txt's
    /// ToHitFactor), their items' rating, raised by their items' and the skill's percent.
    /// </summary>
    public double AttackRating(MainPlayer player, int skillPercent = 0)
    {
        ArgumentNullException.ThrowIfNull(player);
        return ((player.GetStat(StatId.Dexterity) ?? 0) * 5 - 35 + _data.AttackRatingBonus.GetValueOrDefault(player.Class) + (player.GetStat(StatId.AttackRating) ?? 0))
               * (1 + (skillPercent + (player.GetStat(StatId.AttackRatingPercent) ?? 0)) / 100.0);
    }

    /// <summary>How often an attack of theirs hits the monster (0 to 1): their attack rating against its defence, the levels of both, and its block.</summary>
    // (Their rating: Dexterity times 5, less 35, and their class's ToHitFactor of charstats.txt (the Arreat Summit's class bonus).)
    // (The Arreat Summit's: 100 * AR / (AR + DR) * 2 * attacker's level / (attacker's + defender's level), from 5 to 95 percent.)
    public double ChanceToHit(MainPlayer player, Monster monster, int skillPercent = 0)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        if (PowerOf(player, monster) is not { } power)
            return 1;
        var rating = AttackRating(player, skillPercent);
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

    /// <summary>
    /// What the blast of <paramref name="corpse"/>, blown up with <paramref name="skill"/>, takes off <paramref name="monster"/>, in points and never more than it has left; null when the tables do not
    /// know either's life. It is a share of the dead one's whole life (skills.txt's first two parameters, 70 to 120 % for Corpse Explosion), half fire and half plain force.
    /// </summary>
    internal double? BlastOf(MainPlayer player, SkillId skill, Monster corpse, Monster monster)
    {
        if (!_cells.Value.TryGetValue(skill, out var cells) || PowerOf(player, corpse) is not { Life: > 0 } dead || LifeLeft(player, monster) is not { } left)
            return null;
        var share = BlastBossFight.Share(_monsters.Resistance(player, monster, StatId.FireResist), _monsters.Resistance(player, monster, StatId.DamageReduced));
        return Math.Min(left, dead.Life * cells.Blast * share / 100);
    }

    /// <summary>How far from where it lands the skill hits others too, in subtiles; 0 for one that hits its target alone.</summary>
    public int RadiusOf(SkillId skill) => _cells.Value.TryGetValue(skill, out var cells) ? cells.Radius : 0;

    /// <summary>The game's wait after a cast before the skill can be cast again (<see cref="SkillTrait.Cooldown"/>).</summary>
    public TimeSpan CooldownOf(SkillId skill) => _data.SkillTraits.Find(skill)?.Cooldown ?? TimeSpan.Zero;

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
            cells.TryAdd((SkillId)skill, new Cells(Cell("SrcDam") > 0, Cell("SrcDam"), Cell("ToHit"), Cell("LevToHit"),
                // (The blast's radius is a Fire Ball's, a Meteor's and a Blizzard's first parameter: 4, 6 and 7.)
                traits is { Area: true } ? Math.Clamp(Cell("Param1"), 0, 12) : 0,
                (Cell("Param1") + Cell("Param2")) / 200.0));
        }

        return cells;
    }
}
