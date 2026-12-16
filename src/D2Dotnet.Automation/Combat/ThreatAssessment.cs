using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>The numbers of <see cref="ThreatAssessment"/>.</summary>
public sealed record ThreatOptions
{
    /// <summary>The share of her life from which monsters are no longer harmless.</summary>
    public double Nuisance { get; init; } = 0.06;

    /// <summary>
    /// The share of her life from which they are a danger. (A quarter: her potions are drunk at 75%, so what costs less is
    /// made up by one, and the walk goes on.)
    /// </summary>
    public double Danger { get; init; } = 0.25;

    /// <summary>The share of her life from which they are deadly: what is left after it is one bad second.</summary>
    public double Deadly { get; init; } = 0.6;

    /// <summary>
    /// How long a landing on the way has her, in seconds: a cast (0.3 s), the next one begun and one more for a click that
    /// was refused. (The hops of run 2697: 0.27 to 0.34 s a cast, 0.11 to 0.13 between two.)
    /// </summary>
    public double PassingSeconds { get; init; } = 1.5;

    /// <summary>How long an item, a chest or a portal has her. (Run 2697: an item 1 to 1.5 s, a chest 2 to 3, a portal 2.5.)</summary>
    public double WorkingSeconds { get; init; } = 2.5;

    /// <summary>How long a rest has her (the belt filled 1.5 s, mana waited for 5 to 20).</summary>
    public double RestingSeconds { get; init; } = 6;

    /// <summary>The longest fight looked ahead to, in seconds.</summary>
    public double LongestFight { get; init; } = 15;

    /// <summary>
    /// What a kill takes beside the casts, in seconds: turning to it, the shot's flight. (The logs: 2.6 s a normal monster in
    /// the Sewers at one to two casts, 1.3 s the median in the Tower.)
    /// </summary>
    public double PerKillSeconds { get; init; } = 0.7;

    /// <summary>A swing or a cast, in seconds (13 to 16 frames of 25).</summary>
    public double AttackSeconds { get; init; } = 0.6;

    /// <summary>
    /// The share of the shots of one who fights from afar that hit: they run on while it flies. (180 of 260 in the logs of 14
    /// December 2026. A swing's chance is in its damage already.)
    /// </summary>
    public double ShotsLanding { get; init; } = 0.69;

    /// <summary>How many swing at her at once: the spots round one subtile.</summary>
    public int RoundHer { get; init; } = 8;

    /// <summary>
    /// The share of her whole life a blow has to take to stop her cast (the game's twelfth), and the seconds it costs: hit
    /// recovery of 9 to 15 frames. Enough of them and she is held where she stands.
    /// </summary>
    public (double Share, double Seconds) Flinch { get; init; } = (1 / 12.0, 0.45);

    /// <summary>
    /// What each unique modifier (monumod.txt) makes of the blows of the pack round it. Cursed: its Amplify Damage doubles
    /// what is physical, three hits in four; Extra Strong: 150% more; an aura (Might, Fanaticism, Conviction) half again; an
    /// enchantment adds its element to each blow; Multiple Shots: more of the bolts meet her.
    /// </summary>
    public IReadOnlyDictionary<MonsterMod, double> Mods { get; init; } = new Dictionary<MonsterMod, double>
    {
        [MonsterMod.Cursed] = 1.75, [MonsterMod.ExtraStrong] = 1.8, [MonsterMod.AuraEnchanted] = 1.5, [MonsterMod.ExtraFast] = 1.2,
        [MonsterMod.FireEnchanted] = 1.3, [MonsterMod.ColdEnchanted] = 1.3, [MonsterMod.SpectralHit] = 1.3, [MonsterMod.MultipleShots] = 1.8,
        [MonsterMod.Fanatic] = 1.5, [MonsterMod.Possessed] = 1.3, [MonsterMod.Berserk] = 1.8,
    }.ToFrozenDictionary();

    /// <summary>
    /// How many an area's pack is taken to be: what is at her at once where packs stand close. (Run 2697 at the packs where
    /// she landed: 4 to 14, 5 to 8 the most often.)
    /// </summary>
    public int AreaPack { get; init; } = 8;

    /// <summary>How many of those that blow up as they die do so beside someone who fights from afar.</summary>
    // (21 of the 56 undead Stygian Dolls that died within 20 of her, Durance of Hate, 14 December 2026, never more than two at once.)
    public double BlastsTaken { get; init; } = 0.38;

    /// <summary>
    /// How many of those that blow up as they die do so at the same moment. (Durance of Hate, 14 December 2026, her life and each
    /// doll read every 30 ms, 33 times that bursts hit her: one alone took 123 to 204, two together 204 to 385 in eleven of
    /// them, three 433 and 510 in two, never more. At 18:28:49 three or four were at her at 62 % of 771 life, and a second later
    /// she was dead.)
    /// </summary>
    public int BurstTogether { get; init; } = 3;

    /// <summary>
    /// The share of the blows aimed round her that she takes herself: her mercenary has some, she moves, they wait for each
    /// other. (Measured: three to eight in the Nightmare tombs took 11 to 93 life a second of her in run 2697 where every blow
    /// would be 60 to 170; the packs of the Chaos Sanctuary 125 to 270 in run 2699, where it would be 323.)
    /// </summary>
    public double TakesHerself { get; init; } = 0.6;

    /// <summary>
    /// The share of a fight that those who swing are at one who fights from afar: she steps away from them as they come. None of
    /// it keeps her from those who shoot or curse.
    /// </summary>
    public double CaughtByMelee { get; init; } = 0.5;

    /// <summary>How far off a fight begins for one who fights from afar, when her attack reaches that far, in subtiles.</summary>
    public int OpensAt { get; init; } = 14;

    /// <summary>The bolts of a lightning-enchanted one that meet her at each of her attacks on it.</summary>
    public double ShockBolts { get; init; } = 2;
}

/// <summary>
/// The threat of monsters from the game's tables (<see cref="MonsterStrength"/>) and her own stats: what each blow takes of
/// her, how often it hits, how soon each is at her and how many can be, for as long as she means to stay.
/// </summary>
/// <remarks>
/// The rules of a blow are the game's as Maxroll's "Hit Chance Mechanics" has them: the chance to hit is 200% of
/// rating / (rating + defence) times level / (level + level), 5 to 95%; a shield's block, at most 75%, is its chance times
/// (Dexterity - 15) / (2 x level). Resistances are the character screen's, the difficulty's penalty off them
/// (<see cref="GearValue.ShownResist"/>). Her mercenary and summons, who take some of the blows, are not counted.
/// </remarks>
public sealed partial class ThreatAssessment : IThreatAssessment
{
    private readonly GameDatabase _data;
    private readonly MonsterStrength _strength;
    private readonly IActMap _acts;
    private readonly MonsterQueries _monsters;
    private readonly ICharacterProfileProvider _profiles;
    private readonly Func<MainPlayer, double> _healing;
    private readonly ThreatOptions _options;
    private readonly SkillOnTarget _onTarget;

    /// <summary>
    /// The share of the time near her that a kind strikes, in a fight she fights out (null: all the time). Walking past and the
    /// portal's round take all of them at once.
    /// </summary>
    public Func<MonsterId, double>? StrikeShare { get; init; }

    /// <summary>
    /// What the packs of a level took of her beside what was said of them, over her tries there (null, or null for a level: the
    /// tables alone). It scales what is said of every pack there, a hop's landing as much as a fight.
    /// </summary>
    public Func<AreaId, double?>? Measured { get; init; }

    /// <summary>The threat by the tables of <paramref name="data"/>.</summary>
    /// <param name="data">The game's tables.</param>
    /// <param name="strength">What each monster does and stands.</param>
    /// <param name="acts">The difficulty.</param>
    /// <param name="monsters">The monsters' resistances, and which drain mana or shock.</param>
    /// <param name="profiles">Her attacks, and whether she lives on mana.</param>
    /// <param name="healing">What the potions in her belt give her a second (null: not counted).</param>
    /// <param name="options">The numbers.</param>
    public ThreatAssessment(GameDatabase data, MonsterStrength strength, IActMap acts, MonsterQueries monsters, ICharacterProfileProvider profiles,
        Func<MainPlayer, double>? healing = null, ThreatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(strength);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(profiles);
        (_data, _strength, _acts, _monsters, _profiles) = (data, strength, acts, monsters, profiles);
        _healing = healing ?? (static _ => 0);
        _options = options ?? new ThreatOptions();
        _onTarget = new SkillOnTarget(data, monsters, () => acts.KnownAct?.Difficulty ?? Difficulty.Normal);
    }

    /// <inheritdoc/>
    public ThreatReport Assess(MainPlayer her, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay)
    {
        ArgumentNullException.ThrowIfNull(her);
        ArgumentNullException.ThrowIfNull(monsters);
        if (monsters.Count == 0)
            return ThreatReport.None;
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        var areaLevel = _data.Levels.Find(her.Area)?.MonsterLevelIn(difficulty) ?? 0;
        // (Those who curse curse first: what they leave of her resistances is what all the others hit.)
        var cursers = monsters.Where(m => spot.DistanceTo(m.Position) <= MonsterStrength.ShotReach).Select(m => _strength.Of(m.Class, difficulty, areaLevel, m.Type)).OfType<MonsterMight>().ToList();
        var target = new Target(her, difficulty, cursers.Select(c => c.LowersResistances).DefaultIfEmpty(0).Max(), cursers.Select(c => c.LowersPhysical).DefaultIfEmpty(0).Max());
        // (A leader's curse, aura or strength is its pack's: the strongest of them counts for all.)
        var mods = monsters.SelectMany(m => m.Mods).Distinct().Select(m => (Mod: (MonsterMod)m, Factor: _options.Mods.GetValueOrDefault((MonsterMod)m, 1))).ToList();
        var pack = mods.Count == 0 ? 1 : mods.Aggregate(1.0, (all, m) => all * m.Factor);
        var fast = mods.Any(m => m.Mod == MonsterMod.ExtraFast) ? 1.5 : 1;
        var foes = monsters.Select(m => FoeOf(m, target, spot, difficulty, areaLevel, pack, fast, stay == ThreatStay.Fighting ? her : null)).ToList();

        var seconds = stay switch
        {
            ThreatStay.Passing => _options.PassingSeconds,
            ThreatStay.Working => _options.WorkingSeconds,
            ThreatStay.Resting => _options.RestingSeconds,
            _ => Math.Min(_options.LongestFight, foes.Sum(f => f.KillSeconds)),
        };
        // Held where she stands by the blows that stop a cast: the more of them, the longer what she came for takes.
        var held = Math.Min(0.8, AtHer(foes, seconds).Sum(f => f.Flinches) * _options.Flinch.Seconds);
        // (In a fight they die one after the other, and those round each with it.)
        var fought = stay == ThreatStay.Fighting
            ? FightForecast.Follow(FightersOf(her, foes), _options.PerKillSeconds, _options.AttackSeconds / (FromAfar(her) ? _options.ShotsLanding : 1), _options.Flinch.Seconds, _options.RoundHer, _options.LongestFight) : null;
        (seconds, held) = fought is null ? (seconds / (1 - held), held) : (fought.Seconds, fought.Held);
        var near = AtHer(foes, seconds);
        var shocks = fought is null || seconds <= 0 ? 0 : fought.Shocked / seconds;
        var all = near.Sum(f => f.PerSecond * Math.Max(0, seconds - f.Arrives));
        var lost = fought is null ? all : fought.Lost + fought.Shocked;
        var share = fought is null || all <= 0 ? 1 : Math.Min(1, fought.Lost / all);
        // (Each of those that blow up does so once; in a fight from afar most are shot before they are at her, and the others
        // come one after the other.)
        var blasts = near.Sum(f => f.Blast) * (stay == ThreatStay.Fighting && FromAfar(her) ? _options.BlastsTaken : 1);
        var healed = 0.0;
        // A long stay is eased by what she drinks meanwhile; a short one is over before a potion works.
        if (stay is ThreatStay.Fighting or ThreatStay.Resting)
        {
            var eased = Math.Max(lost * 0.3, lost - _healing(her) * seconds);
            (healed, lost) = (lost - eased, eased);
        }

        // Held against what her fights here took: worked out from the tables alone it is a guess, and the tries tell how good.
        var measured = Measured?.Invoke(her.Area) ?? 1;
        lost *= measured;

        // (No potion eases what bursts: it is all of it there in one moment. 14 December 2026, 23:54:40: two dolls said to cost
        // 62, their 127 eased by 81, took 300 in one blow.)
        lost += blasts;
        var life = Math.Max(1, target.Life);
        // (Those that blow up do so together, killed by one shot of hers or each other's neighbours: their bursts are one blow.)
        var most = near.Count > 0 ? Math.Max(near.Max(f => f.HardestBlow), near.Select(f => f.Blast).OrderDescending().Take(_options.BurstTogether).Sum()) : 0;
        var taken = lost / life;
        var grade = taken >= _options.Deadly || most >= life ? ThreatGrade.Deadly
            : taken >= _options.Danger || most >= life * _options.Danger * 2 ? ThreatGrade.Danger
            : taken >= _options.Nuisance ? ThreatGrade.Nuisance
            : ThreatGrade.Harmless;
        // Burned out of her mana she can neither hop on nor fight: worse than the life it costs, for who lives on it.
        // (The mana burned goes with the life taken: what barely scratches her burns next to nothing.)
        var drained = taken >= _options.Nuisance / 2 && _profiles.For(her).UsesMana && near.Any(f => f.DrainsMana && f.Arrives < seconds);
        if (drained && grade is ThreatGrade.Harmless or ThreatGrade.Nuisance && stay != ThreatStay.Passing)
            grade++;

        var worst = near.MaxBy(f => f.PerSecond);
        var perSecond = near.Sum(f => f.PerSecond) + shocks;
        return new ThreatReport(grade, taken, perSecond, seconds,
            $"{(monsters.Count == 1 ? "one" : monsters.Count)} near, {Math.Min(999, taken * 100):F0}% of her life in {seconds:F1} s"
            + (worst is null ? "" : $", most of it from {worst.Monster.Class}{(worst.Monster.Type is MonsterType.Normal or MonsterType.Minion ? "" : $", a {worst.Monster.Type.ToString().ToLowerInvariant()}")}")
            + (held > 0.2 ? ", their blows holding her there" : "") + (drained ? ", her mana burned" : "")
            + (target.Cursed ? ", cursed" : "")
            + (measured == 1 ? "" : $", {measured * 100:F0}% of what the tables say, by what packs here took")
            + string.Concat(mods.Where(m => m.Factor > 1.2).Select(m => $", {m.Mod}")))
        {
            MetAtOnce = near.Sum(f => (f.PerSecond * seconds * measured) + f.Blast) / life,
            Measured = measured,
            OneBlowKills = most >= life,
            Parts = new ThreatParts(near.Count, near.Sum(f => f.Hits), stay == ThreatStay.Fighting ? foes.Sum(f => f.KillSeconds) : 0, held, share, blasts, healed,
                near.SelectMany(f => f.Made).Concat(shocks > 0 ? [(Of: nameof(Element.Lightning), PerSecond: shocks)] : []).GroupBy(m => m.Of).ToDictionary(g => g.Key, g => g.Sum(m => m.PerSecond))),
        };
    }

    /// <inheritdoc/>
    public AreaThreat AssessArea(MainPlayer her, AreaId area)
    {
        ArgumentNullException.ThrowIfNull(her);
        var there = her with { Area = area };
        // (A pack of each kind, as the game places them: those that reach her first before the rest of them.)
        var packs = _strength.MonstersOf(area, _acts.KnownAct?.Difficulty ?? Difficulty.Normal)
            .Select(kind => Assess(there, her.Position, PackOf(her, kind), ThreatStay.Fighting)).MaxBy(r => r.LifeShare);
        var certain = _strength.CertainIn(_data, area);
        var fights = CertainMonsters.StandTogether(area)
            ? [[.. certain.Where(c => c.Type == MonsterType.SuperUnique)], .. certain.Where(c => c.Type != MonsterType.SuperUnique).Select(c => new[] { c })]
            : certain.Select(c => new[] { c }).ToList();
        var encounter = fights.Select(fight =>
        {
            // (An act boss alone is his own fight, skill by skill: AssessBoss.)
            if (fight is [{ Type: MonsterType.Normal, Guards: 0 } boss] && CertainMonsters.BossesOf(area).Contains(boss.Kind))
                return AssessBoss(there, boss.Kind);
            var all = new List<Monster>();
            foreach (var one in fight)
            {
                all.AddRange(Group(her, one.Kind, 1, one.Type, all.Count).Select(m => m with { Mods = one.Mods }));
                all.AddRange(Group(her, one.Guard, one.Guards, MonsterType.Minion, all.Count));
            }

            var report = Assess(there, her.Position, all, ThreatStay.Fighting);
            return report with { Reason = $"{string.Join(", ", fight.Select(c => c.Name))}: {report.Reason}" };
        }).MaxBy(r => r.LifeShare);
        return new AreaThreat(packs ?? ThreatReport.None, encounter ?? ThreatReport.None);
    }

    // So many as stand close in an area (AreaPack), of packs of the kind with its followers.
    private Monster[] PackOf(MainPlayer her, MonsterId kind)
    {
        var pack = _strength.PackOf(kind);
        var one = Enumerable.Repeat(pack.Kind, pack.Count).Concat(Enumerable.Repeat(pack.Follower, pack.Followers)).ToArray();
        // (A kind the game places alone, a Siege Beast with the imps on its back, is one: packs of it are not filled up to an area's
        // pack. Two made up of each Siege Beast and four imps, the beasts' bursts as they die together killed her at once, and the
        // rescue on Mount Arreat waited for levels on it while she has met none. 15 December 2026.)
        var count = pack.Count == 1 ? Math.Min(one.Length, _options.AreaPack) : _options.AreaPack;
        return [.. Enumerable.Range(0, count).SelectMany(i => Group(her, one[i % one.Length], 1, MonsterType.Normal, i))];
    }

    private bool FromAfar(MainPlayer her) => _profiles.For(her).Style.FightsFromAfar;

    private Monster[] Group(MainPlayer her, MonsterId kind, int count, MonsterType type, int from) =>
    [
        .. Enumerable.Range(from, count).Select(i => new Monster { Id = new UnitId((uint)i + 1), Class = kind, Type = type, Position = new Point(her.Position.X + OpensAt(her) + i, her.Position.Y) }),
    ];

    private int OpensAt(MainPlayer her) => FromAfar(her) ? Math.Clamp(_profiles.For(her).Style.CastRange, 4, _options.OpensAt) : 4;

    // Who is at her within the time: everything that shoots, and as many of those that swing as find room round her.
    private List<Foe> AtHer(List<Foe> foes, double seconds) =>
        [.. foes.Where(f => f.Shoots && f.Arrives < seconds), .. foes.Where(f => !f.Shoots && f.Arrives < seconds).OrderByDescending(f => f.PerSecond * (seconds - f.Arrives)).Take(_options.RoundHer)];

    private Foe FoeOf(Monster monster, Target target, Point spot, Difficulty difficulty, int areaLevel, double pack, double fast, MainPlayer? fighter)
    {
        var distance = spot.DistanceTo(monster.Position);
        var drains = _monsters.DrainsMana(monster);
        if (_strength.Of(monster.Class, difficulty, areaLevel, monster.Type) is not { } powers)
            // (One the tables do not have, a mod's: a twentieth of her life a second once at her.)
            return new Foe(monster, distance / 6, false, target.MaxLife / 20.0, 0, target.MaxLife / 20.0, drains, 3);
        double perSecond = 0, flinches = 0, hardest = 0, blast = 0, hits = 0;
        var made = new List<(string Of, double PerSecond)>();
        foreach (var blow in powers.Blows)
        {
            var chance = blow.IsSpell ? 0.8 : target.HitChance(blow.AttackRating, powers.Level);
            var damage = target.Takes(blow) * pack;
            perSecond += chance * damage;
            hits += chance;
            foreach (var (of, points) in target.Parts(blow))
                made.Add((of, chance * points * pack));
            hardest = Math.Max(hardest, damage);
            if (damage >= target.MaxLife * _options.Flinch.Share)
                flinches += chance;
        }

        // (One that blows up as it dies gives a part of its life to whoever stands by, however it dies: monstats2.txt's deathDmg.)
        if (_monsters.ExplodesOnDeath(monster))
            blast = target.Takes(new MonsterBlow(powers.Life * MonsterStrength.BlastOfLife, 0, []));
        hardest = Math.Max(hardest, blast);

        var shoots = powers.Reach > MonsterStrength.SwingReach;
        var each = powers.BlowsPerSecond / Math.Max(1, powers.Blows.Length) * _options.TakesHerself
            * (fighter is not null && !shoots && FromAfar(fighter) ? _options.CaughtByMelee : 1);
        (perSecond, flinches, hits) = (perSecond * each, flinches * each, hits * each);
        made = [.. made.Select(m => (m.Of, m.PerSecond * each))];
        var speed = Math.Max(1, powers.PaceOf(monster, fast));
        var arrives = Math.Max(0, distance - powers.Reach) / speed + (shoots ? Math.Min(distance, powers.Reach) / ShotSpeed : 0);
        if (powers.Speed <= 0 && distance > powers.Reach)
            arrives = double.PositiveInfinity;
        var kill = fighter is null ? 0 : KillSeconds(fighter, monster, powers);
        // (Its bolts come each time it is hit, and by nothing else.)
        var shock = fighter is not null && _monsters.IsDeadly(monster) ? _options.ShockBolts * target.Takes(new MonsterBlow(0, 0, [(Element.Lightning, powers.LevelDamage)])) : 0;
        return new Foe(monster, arrives, shoots, perSecond, flinches, hardest, drains, kill) { Blast = blast, Hits = hits, Made = made, Shock = shock, Life = powers.Life * Math.Clamp(monster.LifePercent ?? 100, 1, 100) / 100.0 };
    }

    // A shot's flight, in subtiles a second.
    private const double ShotSpeed = 20;

    // What each cast takes of each of them, by the one it is aimed at: the best attack on that one, and what of it those round it get.
    private List<FightForecast.Fighter> FightersOf(MainPlayer her, List<Foe> foes)
    {
        var aims = foes.Select(f => BestOn(her, f.Monster)).ToList();
        double Share(Foe foe, int target)
        {
            var (skill, damage) = aims[target];
            if (!ReferenceEquals(foe, foes[target]))
                damage = skill is { } blast && _onTarget.RadiusOf(blast) is > 0 and var reach && foe.Monster.Position.DistanceTo(foes[target].Monster.Position) <= reach
                    ? _onTarget.DamageTo(her, blast, foe.Monster) : 0;
            return foe.Life <= 0 ? (ReferenceEquals(foe, foes[target]) ? 1 / Math.Max(1, (foe.KillSeconds - _options.PerKillSeconds) / _options.AttackSeconds) : 0) : damage / foe.Life;
        }

        return [.. foes.Select(f => new FightForecast.Fighter(her.Position.DistanceTo(f.Monster.Position), f.Arrives, f.Shoots, f.PerSecond * (StrikeShare?.Invoke(f.Monster.Class) ?? 1), f.Flinches, f.Shock, [.. foes.Select((_, i) => Share(f, i))]))];
    }

    // Her best attack on it (null: the weapon's swing) and what it takes off it.
    private (SkillId? Skill, double Damage) BestOn(MainPlayer her, Monster monster)
    {
        (SkillId? Skill, double Damage) best = (null, 0);
        foreach (var attack in _profiles.For(her).Skills.Attacks)
            if (_onTarget.DamageTo(her, attack, monster) is var damage && damage > best.Damage)
                best = (attack, damage);

        var swing = ((her.GetStat(StatId.MinDamage) ?? 1) + (her.GetStat(StatId.MaxDamage) ?? 2)) / 2.0 * (1 + (her.GetStat(StatId.Strength) ?? 0) / 100.0)
            * (1 - Math.Clamp(_monsters.Resistance(monster, StatId.DamageReduced), 0, 100) / 100.0);
        return Math.Max(1, swing) > best.Damage ? (null, Math.Max(1, swing)) : best;
    }

    /// <summary>How long she needs to kill the monster with her best attack, in seconds.</summary>
    private double KillSeconds(MainPlayer her, Monster monster, MonsterMight powers)
    {
        var best = BestOn(her, monster).Damage;
        var life = powers.Life * Math.Clamp(monster.LifePercent ?? 100, 1, 100) / 100.0;
        return Math.Min(_options.LongestFight, _options.PerKillSeconds + Math.Ceiling(life / best) * _options.AttackSeconds);
    }

    private sealed record Foe(Monster Monster, double Arrives, bool Shoots, double PerSecond, double Flinches, double HardestBlow, bool DrainsMana, double KillSeconds)
    {
        // What it gives back each time it is hit (lightning enchanted), and its life left, in points.
        public double Shock { get; init; }

        public double Life { get; init; }

        // What it takes off her as it blows up beside her.
        public double Blast { get; init; }

        // Its blows that hit her a second, and what it takes a second by what it is made of.
        public double Hits { get; init; }

        public IReadOnlyList<(string Of, double PerSecond)> Made { get; init; } = [];
    }

    // Her, as a blow meets her.
    private sealed class Target
    {
        private readonly MainPlayer _her;
        private readonly Difficulty _difficulty;
        private readonly double _defense, _block;

        private readonly int _cursed, _amplified;

        public Target(MainPlayer her, Difficulty difficulty, int cursed, int amplified)
        {
            (_her, _difficulty, _cursed, _amplified) = (her, difficulty, cursed, amplified);
            var dexterity = Stat(StatId.Dexterity);
            Level = Math.Max(1, her.Level);
            _defense = Math.Max(0, Stat(StatId.Defense) + dexterity / 4.0);
            _block = Stat(StatId.ChanceToBlock) is > 0 and var chance ? Math.Clamp(chance * (dexterity - 15) / (2.0 * Level), 0, 75) / 100 : 0;
            MaxLife = Math.Max(1, Stat(StatId.MaxLife) is > 0 and var most ? most : 40 + 2 * Level);
            Life = Stat(StatId.Life) is > 0 and var life ? life : MaxLife;
        }

        public int Level { get; }

        // What is taken off a physical blow, in percent. (One curse at a time: the one on her already, which her own number holds
        // as less than nothing, or the one that will be. A doll's burst, 23:57 on 14 December 2026: 171, and cursed 296.)
        private int Reduced => Stat(StatId.DamageReduced) is < 0 and var cursed ? Math.Max(-100, Math.Min(cursed, -_amplified)) : Math.Min(50, Stat(StatId.DamageReduced)) - _amplified;

        public bool Cursed => _cursed + _amplified > 0;

        public double MaxLife { get; }

        public double Life { get; }

        private int Stat(StatId stat) => _her.GetStat(stat) ?? 0;

        public double HitChance(double rating, int level) =>
            Data.HitChance.Of(rating, level, _defense, Level) * (1 - _block);

        public double Takes(MonsterBlow blow) => Parts(blow).Sum(p => p.Points);

        // What a blow takes of her by what it is made of.
        public IEnumerable<(string Of, double Points)> Parts(MonsterBlow blow)
        {
            yield return ("Physical", Math.Max(0, blow.Physical * (1 - Reduced / 100.0) - Stat(StatId.NormalDamageReduction)));
            foreach (var (element, damage) in blow.Elemental)
            {
                var (resist, raised, absorbed) = element switch
                {
                    Element.Fire => (StatId.FireResist, StatId.MaxFireResist, StatId.AbsorbFirePercent),
                    Element.Cold => (StatId.ColdResist, StatId.MaxColdResist, StatId.AbsorbColdPercent),
                    Element.Lightning => (StatId.LightningResist, StatId.MaxLightningResist, StatId.AbsorbLightningPercent),
                    Element.Poison => (StatId.PoisonResist, StatId.MaxPoisonResist, (StatId?)null),
                    _ => (StatId.MagicResist, StatId.MaxMagicResist, (StatId?)StatId.AbsorbMagicPercent),
                };
                var shown = element == Element.Magic ? Math.Min(75, Stat(resist)) : GearValue.ShownResist(Stat(resist), Stat(raised), _difficulty) - _cursed;
                var through = damage * (1 - Math.Clamp(shown, -100, 95) / 100.0);
                // (What is absorbed heals as much as it stops.)
                yield return (element.ToString(), Math.Max(0, through * (1 - 2 * (absorbed is { } a ? Math.Clamp(Stat(a), 0, 40) : 0) / 100.0)
                    - (element == Element.Poison ? 0 : Stat(StatId.MagicDamageReduction))));
            }
        }
    }
}
