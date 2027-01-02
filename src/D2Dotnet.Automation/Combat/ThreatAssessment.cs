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
    /// <summary>The share of their life from which monsters are no longer harmless.</summary>
    public double Nuisance { get; init; } = 0.06;

    /// <summary>
    /// The share of their life from which they are a danger. (A quarter: their potions are drunk at 75%, so what costs less is
    /// made up by one, and the walk goes on.)
    /// </summary>
    public double Danger { get; init; } = 0.25;

    /// <summary>The share of their life from which they are deadly: what is left after it is one bad second.</summary>
    public double Deadly { get; init; } = 0.6;

    /// <summary>
    /// How long a few steps through them take, in seconds: a cast (0.3 s), the next one begun and one more for a click that
    /// was refused. (The hops of run 2697: 0.27 to 0.34 s a cast, 0.11 to 0.13 between two.)
    /// </summary>
    public double PassingSeconds { get; init; } = 1.5;

    /// <summary>
    /// How long a landing on the way has them, in seconds: a cast (0.3 s), the looks before the next one, and that one begun.
    /// (1,886 packs hopped past in runs 4100 to 4249: 0.6 s a hop in the middle, 1.03 for nine of ten; a pack cost none of their life in 95 of 100.)
    /// </summary>
    // (1.5 made of three Claw Vipers by a landing in Hell's Crystalline Passage 67 % of the character's life, and they stood to fight all that came
    // instead: 100 % to 36 %, then 46 % and out; run4248 11:46:44-11:47:11, 27 December 2026.)
    public double HoppingSeconds { get; init; } = 1;

    /// <summary>How long an item, a chest or a portal has them. (Run 2697: an item 1 to 1.5 s, a chest 2 to 3, a portal 2.5.)</summary>
    public double WorkingSeconds { get; init; } = 2.5;

    /// <summary>How long a rest has them (the belt filled 1.5 s, mana waited for 5 to 20).</summary>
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

    /// <summary>How long the best attack may take for one ordinary monster of an area, in seconds, before the character is said not to be able to kill it.</summary>
    public double OneIsBeyond { get; init; } = 30;

    /// <summary>The same for a boss, whom the character fights alone for as long as it takes.</summary>
    public double BossIsBeyond { get; init; } = 180;

    /// <summary>
    /// The share of the shots of one who fights from afar that hit: they run on while it flies. (180 of 260 in the logs of 14
    /// December 2026. A swing's chance is in its damage already.)
    /// </summary>
    public double ShotsLanding { get; init; } = 0.69;

    /// <summary>How many swing at them at once: the spots round one subtile.</summary>
    public int RoundCharacter { get; init; } = 8;

    /// <summary>
    /// The share of their whole life a blow has to take to stop their cast (the game's twelfth), and the seconds it costs: hit
    /// recovery of 9 to 15 frames. Enough of them and the character is held where the character stands.
    /// </summary>
    public (double Share, double Seconds) Flinch { get; init; } = (1 / 12.0, 0.45);

    /// <summary>
    /// What each unique modifier (monumod.txt) makes of the blows of the pack round it. Cursed: its Amplify Damage doubles
    /// what is physical, three hits in four; Extra Strong: 150% more; an aura (Might, Fanaticism, Conviction) half again; an
    /// enchantment adds its element to each blow; Multiple Shots: more of the bolts meet them.
    /// </summary>
    public IReadOnlyDictionary<MonsterMod, double> Mods { get; init; } = new Dictionary<MonsterMod, double>
    {
        [MonsterMod.Cursed] = 1.75, [MonsterMod.ExtraStrong] = 1.8, [MonsterMod.AuraEnchanted] = 1.5, [MonsterMod.ExtraFast] = 1.2,
        [MonsterMod.FireEnchanted] = 1.3, [MonsterMod.ColdEnchanted] = 1.3, [MonsterMod.SpectralHit] = 1.3, [MonsterMod.MultipleShots] = 1.8,
        [MonsterMod.Fanatic] = 1.5, [MonsterMod.Possessed] = 1.3, [MonsterMod.Berserk] = 1.8,
    }.ToFrozenDictionary();

    /// <summary>
    /// How many an area's pack is taken to be: what is at them at once where packs stand close. (Run 2697 at the packs where
    /// the character landed: 4 to 14, 5 to 8 the most often.)
    /// </summary>
    public int AreaPack { get; init; } = 8;

    /// <summary>How many of those that blow up as they die do so beside someone who fights from afar.</summary>
    // (21 of the 56 undead Stygian Dolls that died within 20 of them, Durance of Hate, 14 December 2026, never more than two at once.)
    public double BlastsTaken { get; init; } = 0.38;

    /// <summary>
    /// How many of those that blow up as they die do so at the same moment. (Durance of Hate, 14 December 2026, their life and each
    /// doll read every 30 ms, 33 times that bursts hit them: one alone took 123 to 204, two together 204 to 385 in eleven of
    /// them, three 433 and 510 in two, never more. At 18:28:49 three or four were at them at 62 % of 771 life, and a second later
    /// the character was dead.)
    /// </summary>
    public int BurstTogether { get; init; } = 3;

    /// <summary>
    /// The share of the blows aimed round them that the character takes themselves: their mercenary has some, the character moves, they wait for each
    /// other. (Measured: three to eight in the Nightmare tombs took 11 to 93 life a second of them in run 2697 where every blow
    /// would be 60 to 170; the packs of the Chaos Sanctuary 125 to 270 in run 2699, where it would be 323.)
    /// </summary>
    public double TakesCharacter { get; init; } = 0.6;

    /// <summary>
    /// The share of a fight that those who swing are at one who fights from afar: the character steps away from them as they come. None of
    /// it keeps them from those who shoot or curse.
    /// </summary>
    public double CaughtByMelee { get; init; } = 0.5;

    /// <summary>How far off a fight begins for one who fights from afar, when their attack reaches that far, in subtiles.</summary>
    public int OpensAt { get; init; } = 14;

    /// <summary>The bolts of a lightning-enchanted one that meet them at each of their attacks on it.</summary>
    public double ShockBolts { get; init; } = 2;
}

/// <summary>
/// The threat of monsters from the game's tables (<see cref="MonsterStrength"/>) and their own stats: what each blow takes of
/// them, how often it hits, how soon each is at them and how many can be, for as long as the character means to stay.
/// </summary>
/// <remarks>
/// The rules of a blow are the game's as Maxroll's "Hit Chance Mechanics" has them: the chance to hit is 200% of
/// rating / (rating + defence) times level / (level + level), 5 to 95%; a shield's block, at most 75%, is its chance times
/// (Dexterity - 15) / (2 x level). Resistances are the character screen's, the difficulty's penalty off them
/// (<see cref="GearValue.ShownResist"/>). Their mercenary and summons, who take some of the blows, are not counted.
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
    /// The share of the time near them that a kind strikes, in a fight the character fights out (null: all the time). Walking past and the
    /// portal's round take all of them at once.
    /// </summary>
    public Func<MonsterId, double>? StrikeShare { get; init; }

    /// <summary>
    /// What the packs of a level took of them beside what was said of them, over their tries there (null, or null for a level: the
    /// tables alone). It raises what is said of a kind not fought yet (<see cref="MeasuredKind"/>), a hop's landing as much as a fight, and never lowers it.
    /// </summary>
    public Func<AreaId, double?>? Measured { get; init; }

    /// <summary>
    /// What a kind of monster took of them beside what was said of it, over their fights with it (null, or null for a kind: not fought enough to tell). It
    /// scales what is said of those of the kind.
    /// </summary>
    public Func<MonsterId, double?>? MeasuredKind { get; init; }

    // What the tables' number for those near them is scaled by: each kind's own measure, by how much of the harm is its. (A place's easy packs tell nothing of
    // another kind there: at a quarter of the tables' right number the character stood before the Jail's Bone Mages; run4238 09:12:47, 27 December 2026.)
    private double MeasureOf(AreaId area, Dictionary<MonsterId, double> shares) =>
        shares.Count == 0 ? 1 : shares.Sum(s => s.Value * (MeasuredKind?.Invoke(s.Key) ?? Math.Max(1, Measured?.Invoke(area) ?? 1)));

    /// <summary>The threat by the tables of <paramref name="data"/>.</summary>
    /// <param name="data">The game's tables.</param>
    /// <param name="strength">What each monster does and stands.</param>
    /// <param name="acts">The difficulty.</param>
    /// <param name="monsters">The monsters' resistances, and which drain mana or shock.</param>
    /// <param name="profiles">Their attacks, and whether the character lives on mana.</param>
    /// <param name="healing">What the potions in their belt give them a second (null: not counted).</param>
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
    public ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(monsters);
        if (monsters.Count == 0)
            return ThreatReport.None;
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        var areaLevel = _data.Levels.Find(character.Area)?.MonsterLevelIn(difficulty) ?? 0;
        // (Those who curse curse first: what they leave of their resistances is what all the others hit.)
        var cursers = monsters.Where(m => spot.DistanceTo(m.Position) <= MonsterStrength.ShotReach).Select(m => _strength.Of(m.Class, difficulty, areaLevel, m.Type)).OfType<MonsterMight>().ToList();
        var target = new Target(character, Blocking.ChanceOf(_data, character) / 100, difficulty, cursers.Select(c => c.LowersResistances).DefaultIfEmpty(0).Max(), cursers.Select(c => c.LowersPhysical).DefaultIfEmpty(0).Max());
        // (A leader's aura and its curse on the character count for all that strike; anything else is in the blows of who has it, and a minion has its leader's but the aura.
        // Each one's in everyone's blows, three packs of the Maggot Lair in one tunnel were said to take 64,839 life, and took 1,316: run4646 02:48:52, 2 January 2027.)
        var mods = monsters.SelectMany(m => m.Mods).Distinct().Select(m => (Mod: (MonsterMod)m, Factor: _options.Mods.GetValueOrDefault((MonsterMod)m, 1))).ToList();
        var shared = mods.Where(m => WorksForAll(m.Mod)).Aggregate(1.0, (all, m) => all * m.Factor);
        var foes = monsters.Select(m => FoeOf(m, target, spot, difficulty, areaLevel, shared, stay == ThreatStay.Fighting ? character : null)).ToList();

        var seconds = stay switch
        {
            ThreatStay.Passing => _options.PassingSeconds,
            ThreatStay.Hopping => _options.HoppingSeconds,
            ThreatStay.Working => _options.WorkingSeconds,
            ThreatStay.Resting => _options.RestingSeconds,
            _ => Math.Min(_options.LongestFight, foes.Sum(f => f.KillSeconds)),
        };
        // Held where the character stands by the blows that stop a cast: the more of them, the longer what the character came for takes.
        var held = Math.Min(0.8, AtCharacter(foes, seconds).Sum(f => f.Flinches) * _options.Flinch.Seconds);
        // (In a fight they die one after the other, and those round each with it.)
        var fought = stay == ThreatStay.Fighting
            ? FightForecast.Follow(FightersOf(character, foes), _options.PerKillSeconds, _options.AttackSeconds / (FromAfar(character) ? _options.ShotsLanding : 1), _options.Flinch.Seconds, _options.RoundCharacter, _options.LongestFight) : null;
        (seconds, held) = fought is null ? (seconds / (1 - held), held) : (fought.Seconds, fought.Held);
        var near = AtCharacter(foes, seconds);
        var shocks = fought is null || seconds <= 0 ? 0 : fought.Shocked / seconds;
        var all = near.Sum(f => f.PerSecond * Math.Max(0, seconds - f.Arrives));
        var lost = fought is null ? all : fought.Lost + fought.Shocked;
        var share = fought is null || all <= 0 ? 1 : Math.Min(1, fought.Lost / all);
        // (Each of those that blow up does so once; in a fight from afar most are shot before they are at them, and the others
        // come one after the other.)
        var blasts = near.Sum(f => f.Blast) * (stay == ThreatStay.Fighting && FromAfar(character) ? _options.BlastsTaken : 1);
        var healed = 0.0;
        // A long stay is eased by what the character drinks meanwhile; a short one is over before a potion works.
        if (stay is ThreatStay.Fighting or ThreatStay.Resting)
        {
            var eased = Math.Max(lost * 0.3, lost - _healing(character) * seconds);
            (healed, lost) = (lost - eased, eased);
        }

        // Held against what their fights here took: worked out from the tables alone it is a guess, and the tries tell how good.
        var shares = SharesOf(near, seconds);
        var measured = MeasureOf(character.Area, shares);
        lost *= measured;

        // (No potion eases what bursts: it is all of it there in one moment. 14 December 2026, 23:54:40: two dolls said to cost
        // 62, their 127 eased by 81, took 300 in one blow.)
        lost += blasts;
        var life = Math.Max(1, target.Life);
        // (Those that blow up do so together, killed by one shot of theirs or each other's neighbours: their bursts are one blow.)
        var most = near.Count > 0 ? Math.Max(near.Max(f => f.HardestBlow), near.Select(f => f.Blast).OrderDescending().Take(_options.BurstTogether).Sum()) : 0;
        var taken = lost / life;
        var grade = taken >= _options.Deadly || most >= life ? ThreatGrade.Deadly
            : taken >= _options.Danger || most >= life * _options.Danger * 2 ? ThreatGrade.Danger
            : taken >= _options.Nuisance ? ThreatGrade.Nuisance
            : ThreatGrade.Harmless;
        // Burned out of their mana the character can neither hop on nor fight: worse than the life it costs, for who lives on it.
        // (The mana burned goes with the life taken: what barely scratches their burns next to nothing.)
        var drained = taken >= _options.Nuisance / 2 && _profiles.For(character).UsesMana && near.Any(f => f.DrainsMana && f.Arrives < seconds);
        if (drained && grade is ThreatGrade.Harmless or ThreatGrade.Nuisance && stay is not (ThreatStay.Passing or ThreatStay.Hopping))
            grade++;

        var worst = near.MaxBy(f => f.PerSecond);
        var perSecond = near.Sum(f => f.PerSecond) + shocks;
        return new ThreatReport(grade, taken, perSecond, seconds,
            $"{(monsters.Count == 1 ? "one" : monsters.Count)} near, {Math.Min(999, taken * 100):F0}% of their life in {seconds:F1} s"
            + (worst is null ? "" : $", most of it from {worst.Monster.Class}{(worst.Monster.Type is MonsterType.Normal or MonsterType.Minion ? "" : $", a {worst.Monster.Type.ToString().ToLowerInvariant()}")}")
            + (held > 0.2 ? ", their blows holding them there" : "") + (drained ? ", their mana burned" : "")
            + (target.Cursed ? ", cursed" : "")
            + (measured == 1 ? "" : $", {measured * 100:F0}% of what the tables say, by what their kind took before")
            + string.Concat(mods.Where(m => m.Factor > 1.2).Select(m => $", {m.Mod}")))
        {
            MetAtOnce = near.Sum(f => (f.PerSecond * seconds * measured) + f.Blast) / life,
            Measured = measured,
            ByKind = shares,
            OneBlowKills = most >= life,
            Parts = new ThreatParts(near.Count, near.Sum(f => f.Hits), stay == ThreatStay.Fighting ? foes.Sum(f => f.KillSeconds) : 0, held, share, blasts, healed,
                near.SelectMany(f => f.Made).Concat(shocks > 0 ? [(Of: nameof(Element.Lightning), PerSecond: shocks)] : []).GroupBy(m => m.Of).ToDictionary(g => g.Key, g => g.Sum(m => m.PerSecond))),
        };
    }

    /// <inheritdoc/>
    public AreaThreat AssessArea(MainPlayer character, AreaId area)
    {
        ArgumentNullException.ThrowIfNull(character);
        var there = character with { Area = area };
        // (A pack of each kind, as the game places them: those that reach them first before the rest of them.)
        var packs = _strength.MonstersOf(area, _acts.KnownAct?.Difficulty ?? Difficulty.Normal)
            .Select(kind => Assess(there, character.Position, PackOf(character, kind), ThreatStay.Fighting)).ToList();
        var certain = _strength.CertainIn(_data, area);
        var fights = CertainMonsters.StandTogether(area)
            ? [[.. certain.Where(c => c.Type == MonsterType.SuperUnique)], .. certain.Where(c => c.Type != MonsterType.SuperUnique).Select(c => new[] { c })]
            : certain.Select(c => new[] { c }).ToList();
        var encounter = fights.Select(fight =>
        {
            // (An act boss alone is their own fight, skill by skill: AssessBoss.)
            if (fight is [{ Type: MonsterType.Normal, Guards: 0 } boss] && CertainMonsters.BossesOf(area).Contains(boss.Kind))
                return AssessBoss(there, boss.Kind);
            var all = new List<Monster>();
            foreach (var one in fight)
            {
                all.AddRange(Group(character, one.Kind, 1, one.Type, all.Count).Select(m => m with { Mods = one.Mods }));
                all.AddRange(Group(character, one.Guard, one.Guards, MonsterType.Minion, all.Count).Select(m => m with { Mods = [.. one.Mods.Where(mod => mod != (int)MonsterMod.AuraEnchanted)] }));
            }

            var report = Assess(there, character.Position, all, ThreatStay.Fighting);
            return report with { Reason = $"{string.Join(", ", fight.Select(c => c.Name))}: {report.Reason}" };
        }).MaxBy(r => r.LifeShare);
        return new AreaThreat(packs.MaxBy(r => r.LifeShare) ?? ThreatReport.None, encounter ?? ThreatReport.None) { Kinds = packs };
    }

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> CannotKillIn(MainPlayer character, AreaId area)
    {
        ArgumentNullException.ThrowIfNull(character);
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        var there = character with { Area = area };
        return
        [
            .. _strength.AlwaysIn(area, difficulty).Where(kind =>
                _strength.Of(kind, difficulty, _data.Levels.Find(area)?.MonsterLevelIn(difficulty) ?? 0, MonsterType.Normal) is { } powers
                && Group(there, kind, 1, MonsterType.Normal, 0)[0] is var one
                // (Nor one the fight passes by as not worth a skill of a few points: with five in Meteor Hell's den was said to be within them, and explored to its
                // end with no Meteor cast and forty left alive; run4200 00:41:29-00:44:02, 27 December 2026.)
                && (_monsters.IsImmuneAnywhere(there, one) || !CanKill(there, one, powers.Life))),
        ];
    }

    /// <inheritdoc/>
    public bool CannotKillBoss(MainPlayer character, AreaId area, string superUnique)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(superUnique);
        static string Plain(string name) => name.Replace(" ", "", StringComparison.Ordinal);
        if (_strength.CertainIn(_data, area).FirstOrDefault(c => c.Type == MonsterType.SuperUnique && string.Equals(Plain(c.Name), Plain(superUnique), StringComparison.OrdinalIgnoreCase)) is not { } boss)
            return false;
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        var there = character with { Area = area };
        if (_strength.Of(boss.Kind, difficulty, _data.Levels.Find(area)?.MonsterLevelIn(difficulty) ?? 0, boss.Type) is not { } powers)
            return false;
        var monster = Group(there, boss.Kind, 1, boss.Type, 0)[0] with { Mods = boss.Mods };
        return SecondsFor(there, monster, powers) > _options.BossIsBeyond;
    }

    /// <inheritdoc/>
    // (Hephasto lightning enchanted, so immune to a trapper's sentries, and Fire Blast took a quarter of a percent a throw off them: not immune by the word, and fought twice at the end of
    // fifteen minutes' way, 100 % to 99 %, before the game was left; run4489 03:53:28-03:54:12, 30 December 2026.)
    public bool IsBeyondThisGame(MainPlayer character, Monster boss)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(boss);
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        return boss.Type == MonsterType.SuperUnique
            && _strength.Of(boss.Class, difficulty, _data.Levels.Find(character.Area)?.MonsterLevelIn(difficulty) ?? 0, boss.Type) is { } powers
            && SecondsFor(character, boss, powers) * Math.Clamp(boss.LifePercent ?? 100, 1, 100) / 100.0 > _options.BossIsBeyond
            && SecondsFor(character, _monsters.AsInEveryGame(boss), powers) <= _options.BossIsBeyond;
    }

    // How long a boss at full life takes them, by the best of their attacks.
    private double SecondsFor(MainPlayer character, Monster boss, MonsterMight powers) => powers.Life / Math.Max(1, BestOn(character, boss).Damage) * _options.AttackSeconds;

    /// <inheritdoc/>
    // (Hell's Huntresses, immune to cold: some 40 of the 105 s of a Blizzard Sorceress's first try for Radament went on them for a Meteor of level 7,
    // while Radament and the Burning Dead, whom cold kills, went on; run4193 23:22:52-23:25:26, 26 December 2026.)
    public bool IsBeyond(MainPlayer character, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(monster);
        if (LifeShare.IsBoss(monster) || _data.Monsters.Find(monster.Class)?.IsBoss == true)
            return false;
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        return _strength.Of(monster.Class, difficulty, _data.Levels.Find(character.Area)?.MonsterLevelIn(difficulty) ?? 0, monster.Type) is { } powers
               && !CanKill(character, monster, powers.Life * Math.Clamp(monster.LifePercent ?? 100, 1, 100) / 100.0);
    }

    // One of them, alone: by some attack within the time, and a spell on no more than all their mana (what strikes with the weapon takes its mana
    // back as it hits). (A first point in Meteor hurts a Gargantuan Beast of 7,300 life for some 100 a cast: a den of them would take hours.)
    private bool CanKill(MainPlayer character, Monster monster, double life)
    {
        // (What it heals by itself meanwhile taken off: Abyss Knights heal 1.2 % of their 6,000 life a second, and 235 Fire Blasts of a trapper's took next to nothing off them; a
        // Strangler at 72 % of its life had 78 % after nine more; run4483 02:27:22-02:29:31, 30 December 2026.)
        var heals = _onTarget.HealsPerSecond(character, monster) * _options.AttackSeconds;
        bool InTime(double damage) => damage > heals && life / (damage - heals) * _options.AttackSeconds <= _options.OneIsBeyond;
        bool OnOnePool(SkillId skill, double damage) => _onTarget.StrikesWithTheWeapon(skill) || _data.Skills.Find(skill) is not { } info
            || life / (damage - heals) * info.ManaCost(SkillLevels.Total(_data, character, skill)) <= (character.GetStat(StatId.MaxMana) ?? 0);
        return AttacksOn(character, monster).Any(s => _onTarget.DamageTo(character, s, monster) is > 0 and var damage && InTime(damage) && OnOnePool(s, damage))
            || InTime(SwingOn(character, monster));
    }

    // So many as stand close in an area (AreaPack), of packs of the kind with its followers.
    private Monster[] PackOf(MainPlayer character, MonsterId kind)
    {
        var pack = _strength.PackOf(kind);
        var one = Enumerable.Repeat(pack.Kind, pack.Count).Concat(Enumerable.Repeat(pack.Follower, pack.Followers)).ToArray();
        // (A kind the game places alone, a Siege Beast with the imps on its back, is one: packs of it are not filled up to an area's
        // pack. Two made up of each Siege Beast and four imps, the beasts' bursts as they die together killed them at once, and the
        // rescue on Mount Arreat waited for levels on it while the character has met none. 15 December 2026.)
        var count = pack.Count == 1 ? Math.Min(one.Length, _options.AreaPack) : _options.AreaPack;
        return [.. Enumerable.Range(0, count).SelectMany(i => Group(character, one[i % one.Length], 1, MonsterType.Normal, i))];
    }

    // How much of what those near them take is each kind's: together 1, or none where they take nothing.
    private static Dictionary<MonsterId, double> SharesOf(List<Foe> near, double seconds)
    {
        var all = near.Sum(f => f.PerSecond * Math.Max(0, seconds - f.Arrives));
        return all <= 0 ? [] : near.GroupBy(f => f.Monster.Class).ToDictionary(g => g.Key, g => g.Sum(f => f.PerSecond * Math.Max(0, seconds - f.Arrives)) / all);
    }

    private bool FromAfar(MainPlayer character) => _profiles.For(character).Style.FightsFromAfar;

    private Monster[] Group(MainPlayer character, MonsterId kind, int count, MonsterType type, int from) =>
    [
        .. Enumerable.Range(from, count).Select(i => new Monster { Id = new UnitId((uint)i + 1), Class = kind, Type = type, Position = new Point(character.Position.X + OpensAt(character) + i, character.Position.Y) }),
    ];

    private int OpensAt(MainPlayer character) => FromAfar(character) ? Math.Clamp(_profiles.For(character).Style.CastRange, 4, _options.OpensAt) : 4;

    // Who is at them within the time: everything that shoots, and as many of those that swing as find room round them.
    private List<Foe> AtCharacter(List<Foe> foes, double seconds) =>
        [.. foes.Where(f => f.Shoots && f.Arrives < seconds), .. foes.Where(f => !f.Shoots && f.Arrives < seconds).OrderByDescending(f => f.PerSecond * (seconds - f.Arrives)).Take(_options.RoundCharacter)];

    private static bool WorksForAll(MonsterMod mod) => mod is MonsterMod.AuraEnchanted or MonsterMod.Cursed;

    private Foe FoeOf(Monster monster, Target target, Point spot, Difficulty difficulty, int areaLevel, double shared, MainPlayer? fighter)
    {
        var distance = spot.DistanceTo(monster.Position);
        var drains = _monsters.DrainsMana(monster);
        if (_strength.Of(monster.Class, difficulty, areaLevel, monster.Type) is not { } powers)
            // (One the tables do not have, a mod's: a twentieth of their life a second once at them.)
            return new Foe(monster, distance / 6, false, target.MaxLife / 20.0, 0, target.MaxLife / 20.0, drains, 3);
        var shoots = powers.Reach > MonsterStrength.SwingReach;
        // (Multiple Shots is nothing to one that bites.)
        var pack = monster.Mods.Distinct().Select(m => (MonsterMod)m).Where(m => !WorksForAll(m) && (shoots || m != MonsterMod.MultipleShots))
            .Aggregate(shared, (all, m) => all * _options.Mods.GetValueOrDefault(m, 1));
        var fast = monster.Mods.Contains((int)MonsterMod.ExtraFast) ? 1.5 : 1;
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

        var each = powers.BlowsPerSecond / Math.Max(1, powers.Blows.Length) * _options.TakesCharacter
            * (fighter is not null && !shoots && FromAfar(fighter) ? _options.CaughtByMelee : 1);
        (perSecond, flinches, hits) = (perSecond * each, flinches * each, hits * each);
        made = [.. made.Select(m => (m.Of, m.PerSecond * each))];
        var speed = Math.Max(1, powers.PaceOf(monster, fast));
        var arrives = Math.Max(0, distance - powers.Reach) / speed + (shoots ? Math.Min(distance, powers.Reach) / ShotSpeed : 0);
        if (powers.Speed <= 0 && distance > powers.Reach)
            arrives = double.PositiveInfinity;
        // (It swings and it shakes the ground: till it is at them the second, half its blows, comes from afar.)
        if (powers.StrikesAround > powers.Reach && distance <= powers.StrikesAround && powers.Speed > 0)
            arrives /= 2;
        var kill = fighter is null ? 0 : KillSeconds(fighter, monster, powers);
        // (Its bolts come each time it is hit, and by nothing else.)
        var shock = fighter is not null && _monsters.IsDeadly(monster) ? _options.ShockBolts * target.Takes(new MonsterBlow(0, 0, [(Element.Lightning, powers.LevelDamage)])) : 0;
        return new Foe(monster, arrives, shoots, perSecond, flinches, hardest, drains, kill) { Blast = blast, Hits = hits, Made = made, Shock = shock, Life = powers.Life * Math.Clamp(monster.LifePercent ?? 100, 1, 100) / 100.0 };
    }

    // A shot's flight, in subtiles a second.
    private const double ShotSpeed = 20;

    // What each cast takes of each of them, by the one it is aimed at: the best attack on that one, and what of it those round it get.
    private List<FightForecast.Fighter> FightersOf(MainPlayer character, List<Foe> foes)
    {
        var aims = foes.Select(f => BestOn(character, f.Monster)).ToList();
        double Share(Foe foe, int target)
        {
            var (skill, damage) = aims[target];
            if (!ReferenceEquals(foe, foes[target]))
                damage = skill is { } blast && _onTarget.RadiusOf(blast) is > 0 and var reach && foe.Monster.Position.DistanceTo(foes[target].Monster.Position) <= reach
                    ? _onTarget.DamageTo(character, blast, foe.Monster) : 0;
            return foe.Life <= 0 ? (ReferenceEquals(foe, foes[target]) ? 1 / Math.Max(1, (foe.KillSeconds - _options.PerKillSeconds) / _options.AttackSeconds) : 0) : damage / foe.Life;
        }

        return [.. foes.Select(f => new FightForecast.Fighter(character.Position.DistanceTo(f.Monster.Position), f.Arrives, f.Shoots, f.PerSecond * (StrikeShare?.Invoke(f.Monster.Class) ?? 1), f.Flinches, f.Shock, [.. foes.Select((_, i) => Share(f, i))]))];
    }

    // The attacks the character fights it with, as the fight chooses them: their own, or those kept in reserve for one that none of their own hurts.
    // (Madawc, immune to lightning, was reckoned with a trapper's bare swings: 999 s, and six times that for the stone skin Fire Blast does not meet, so 21 of 265 rolls
    // were refused for it alone; run4531-run4534, 30 December 2026.)
    private IReadOnlyList<SkillId> AttacksOn(MainPlayer character, Monster monster)
    {
        var skills = _profiles.For(character).Skills;
        return skills.Reserve.Count == 0 || skills.Attacks.Any(s => _onTarget.DamageTo(character, s, monster) > 0)
            ? skills.Attacks : [.. skills.InReserve(s => character.Skills.TryGetValue(s, out var points) ? points.Learned : 0)];
    }

    // Their best attack on it (null: the weapon's swing) and what it takes off it.
    private (SkillId? Skill, double Damage) BestOn(MainPlayer character, Monster monster)
    {
        (SkillId? Skill, double Damage) best = (null, 0);
        foreach (var attack in AttacksOn(character, monster))
            if (_onTarget.DamageTo(character, attack, monster) is var damage && damage > best.Damage)
                best = (attack, damage);

        var swing = SwingOn(character, monster);
        return swing > best.Damage ? (null, swing) : best;
    }

    // What the weapon's plain swing takes off it, one point at the least.
    private double SwingOn(MainPlayer character, Monster monster) =>
        Math.Max(1, ((character.GetStat(StatId.MinDamage) ?? 1) + (character.GetStat(StatId.MaxDamage) ?? 2)) / 2.0 * (1 + (character.GetStat(StatId.Strength) ?? 0) / 100.0)
            * (1 - Math.Clamp(_monsters.Resistance(monster, StatId.DamageReduced), 0, 100) / 100.0));

    /// <summary>How long the character needs to kill the monster with their best attack, in seconds.</summary>
    private double KillSeconds(MainPlayer character, Monster monster, MonsterMight powers)
    {
        var best = BestOn(character, monster).Damage;
        var life = powers.Life * Math.Clamp(monster.LifePercent ?? 100, 1, 100) / 100.0;
        return Math.Min(_options.LongestFight, _options.PerKillSeconds + Math.Ceiling(life / best) * _options.AttackSeconds);
    }

    private sealed record Foe(Monster Monster, double Arrives, bool Shoots, double PerSecond, double Flinches, double HardestBlow, bool DrainsMana, double KillSeconds)
    {
        // What it gives back each time it is hit (lightning enchanted), and its life left, in points.
        public double Shock { get; init; }

        public double Life { get; init; }

        // What it takes off them as it blows up beside them.
        public double Blast { get; init; }

        // Its blows that hit them a second, and what it takes a second by what it is made of.
        public double Hits { get; init; }

        public IReadOnlyList<(string Of, double PerSecond)> Made { get; init; } = [];
    }

    // Them, as a blow meets them.
    private sealed class Target
    {
        private readonly MainPlayer _them;
        private readonly Difficulty _difficulty;
        private readonly double _defense, _block;

        private readonly int _cursed, _amplified;

        public Target(MainPlayer character, double block, Difficulty difficulty, int cursed, int amplified)
        {
            (_them, _difficulty, _cursed, _amplified) = (character, difficulty, cursed, amplified);
            var dexterity = Stat(StatId.Dexterity);
            Level = Math.Max(1, character.Level);
            _defense = Math.Max(0, Stat(StatId.Defense) + dexterity / 4.0);
            _block = block;
            MaxLife = Math.Max(1, Stat(StatId.MaxLife) is > 0 and var most ? most : 40 + 2 * Level);
            Life = Stat(StatId.Life) is > 0 and var life ? life : MaxLife;
        }

        public int Level { get; }

        // What is taken off a physical blow, in percent. (One curse at a time: the one on them already, which their own number holds
        // as less than nothing, or the one that will be. A doll's burst, 23:57 on 14 December 2026: 171, and cursed 296.)
        private int Reduced => Stat(StatId.DamageReduced) is < 0 and var cursed ? Math.Max(-100, Math.Min(cursed, -_amplified)) : Math.Min(50, Stat(StatId.DamageReduced)) - _amplified;

        public bool Cursed => _cursed + _amplified > 0;

        public double MaxLife { get; }

        public double Life { get; }

        private int Stat(StatId stat) => _them.GetStat(stat) ?? 0;

        public double HitChance(double rating, int level) =>
            Data.HitChance.Of(rating, level, _defense, Level) * (1 - _block);

        public double Takes(MonsterBlow blow) => Parts(blow).Sum(p => p.Points);

        // What a blow takes of them by what it is made of.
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
