using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.World;

// Stage 34 of the architecture's migration: the SampleBot's monster reads (Bot.Monsters.cs: Enemies, LowExperienceGap,
// DrainsMana, AttackUsesMana, GivesExperience, ShocksWhenHit, IsImmune, IsDeadly, DeadlyBelowLevel, Resistance,
// SummonerReach, IsSummoner, InTheWay), moved verbatim with their comments. What they asked of the bot (the act's
// difficulty, the class's attack) was the seam ILegacyCombat; the bot's members forwarded here. The aim heights and the
// screen calibration are not here (L2 screen work: the Steps.IScreenAim's since stage 69).
// Stage 69 (step 9): the seam is retired. The act's difficulty is the IActMap's (the ActMapCache), the class's attack the
// IHurtCheck (the SkillTableAttack, through Lazy: it takes these reads); the same reads in the same order.

/// <summary>What the monsters near them are: enemies, worth their experience, immune, deadly, summoners, in the way.</summary>
public sealed class MonsterQueries
{
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IActMap _acts;
    private readonly Lazy<IHurtCheck> _hurt;
    private readonly MonsterExperience _experience;
    private readonly MonsterStrength _strength;
    private bool _noTables;

    /// <summary>Reads through <paramref name="reader"/>, with the tables of <paramref name="data"/>.</summary>
    /// <param name="reader">The monsters in sight.</param>
    /// <param name="data">monstats.txt, superuniques.txt, levels.txt.</param>
    /// <param name="acts">The act's map (its difficulty).</param>
    /// <param name="hurt">Whether one of their attacks can hurt a monster (the class's attack, which takes these reads).</param>
    public MonsterQueries(GameReader reader, GameDatabase data, IActMap acts, Lazy<IHurtCheck> hurt)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(hurt);
        (_reader, _data, _acts, _hurt) = (reader, data, acts, hurt);
        _experience = new MonsterExperience(data);
        _strength = new MonsterStrength(data);
    }

    /// <summary>
    /// Whether one whose blow the character should not take strikes at them before <paramref name="seconds"/> are over, as fast as each comes: a unique monster or
    /// a boss from <see cref="BossStrikes"/>, and under a curse that multiplies the blows any other from arm's length.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="seconds">How long the character is held where they stand (a cast).</param>
    internal bool HeavyBlowWithin(MainPlayer player, double seconds)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cursed = player.States.Any(Survival.DefaultSurvivalPolicy.DangerousCurses.Contains);
        return Enemies(player.Position, 30).Any(m => (m.Type is MonsterType.Unique or MonsterType.SuperUnique || Survival.DefaultSurvivalPolicy.ActBosses.Contains(m.Class) ? BossStrikes : cursed ? StrikesFrom(m, 3) : -1) is var from
            && from > 0 && m.Position.DistanceTo(player.Position) - Comes(m, seconds) <= from);
    }

    /// <summary>
    /// Whether more than a boss alone strikes hard (<see cref="StrikesHard"/>) at <paramref name="player"/> now: one of a boss's guard at arm's length, or two
    /// of them, boss or guard, within <see cref="BossStrikes"/>.
    /// </summary>
    internal bool HardGuardStrikes(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var hard = Enemies(player.Position, BossStrikes).Where(m => m.Type is MonsterType.Minion or MonsterType.Unique or MonsterType.SuperUnique && StrikesHard(player, m)).ToList();
        return hard.Count >= 2 || hard.Any(m => m.Type == MonsterType.Minion && m.Position.DistanceTo(player.Position) <= StrikesFrom(m));
    }

    /// <summary>
    /// Whether a unique monster that strikes hard (<see cref="StrikesHard"/>), no act's boss, lands its blow on <paramref name="player"/> before
    /// <paramref name="seconds"/> are over, as fast as it comes.
    /// </summary>
    internal bool HardUniqueWithin(MainPlayer player, double seconds)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Enemies(player.Position, 30).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique && !Survival.DefaultSurvivalPolicy.ActBosses.Contains(m.Class)
            && m.Position.DistanceTo(player.Position) - Comes(m, seconds) <= BossStrikes && StrikesHard(player, m));
    }

    // From how near any monster strikes, in subtiles.
    private const int ArmsLength = 4;

    /// <summary>
    /// From how near <paramref name="monster"/> strikes with what it holds, in subtiles: <paramref name="arm"/>, and what its weapon reaches farther by the game's tables
    /// (<see cref="MonsterMight.LongArm"/>).
    /// </summary>
    internal int StrikesFrom(Monster monster, int arm = ArmsLength)
    {
        if (_noTables)
            return arm;
        try
        {
            return arm + (_strength.Of(monster.Class, Difficulty.Normal, 0, MonsterType.Normal)?.LongArm ?? 0);
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return arm;
        }
    }

    /// <summary>The enemies near enough to <paramref name="at"/> to strike whoever stands there, each by its own reach (<see cref="StrikesFrom"/>).</summary>
    internal IEnumerable<Monster> AtArmsLength(Point at, int arm = ArmsLength) => Enemies(at, arm + LongestArm).Where(m => m.Position.DistanceTo(at) <= StrikesFrom(m, arm));

    // Those near enough to strike by the time these seconds are over: there already, or on the move and at the pace to be.
    // (Not one that shoots, on the move or not: it goes round the character, not up to them. A Dark Archers' leader 21 off with 1 % of its life left was "at arm's length in
    // a moment" and thrown out of reach; run4529 17:46:07, 30 December 2026.)
    internal IEnumerable<Monster> AtArmsLengthWithin(Point at, double seconds) => Enemies(at, StrikesFromAhead)
        .Where(m => m.Position.DistanceTo(at) - (OnTheMove(m) && !StandsOff(m) ? Comes(m, seconds) : 0) <= StrikesFrom(m));

    internal bool StandsOff(Monster monster) => IsOfAKind(monster, might => might.StandsOff);

    /// <summary>Whether nothing throws <paramref name="monster"/> back (<see cref="MonsterMight.StandsFirm"/>).</summary>
    /// <param name="monster">The monster.</param>
    public bool StandsFirm(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return IsOfAKind(monster, might => might.StandsFirm);
    }

    /// <summary>Whether <paramref name="monster"/> flies over what stands on the ground (<see cref="MonsterMight.Flies"/>).</summary>
    internal bool Flies(Monster monster) => IsOfAKind(monster, might => might.Flies);

    // What the tables say of its kind; false without them.
    private bool IsOfAKind(Monster monster, Func<MonsterMight, bool> says)
    {
        if (_noTables)
            return false;
        try
        {
            return _strength.Of(monster.Class, Difficulty.Normal, 0, MonsterType.Normal) is { } might && says(might);
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return false;
        }
    }

    // How far off a monster can be and still strike a cast later: the longest arm, and what the fastest run in that time.
    private const int StrikesFromAhead = 25;

    // The longest reach beyond an arm's in the game's tables (the Siege Beasts').
    private const int LongestArm = 6;

    /// <summary>How near a unique monster or a boss strikes from, in subtiles.</summary>
    internal const int BossStrikes = 6;

    /// <summary>
    /// How far <paramref name="monster"/> comes in <paramref name="seconds"/>, in subtiles: its pace as the game has it now
    /// (<see cref="MonsterMight.PaceOf"/>, what its kind hurries at before it has set out); 0 for a kind the tables lack.
    /// The one answer to "where can it be by then" for every rule that weighs a monster on its way.
    /// </summary>
    public double Comes(Monster monster, double seconds)
    {
        ArgumentNullException.ThrowIfNull(monster);
        if (_noTables)
            return 0;
        try
        {
            return _strength.Of(monster.Class, Difficulty.Normal, 0, MonsterType.Normal)?.PaceOf(monster) is > 0 and var pace ? pace * seconds : 0;
        }
        catch (FileNotFoundException)
        {
            // (Without the game's files, as on the build server: no pace is known, and none is asked for again.)
            _noTables = true;
            return 0;
        }
    }

    /// <summary>Whether the blows of <paramref name="monster"/>'s kind stun (<see cref="MonsterInfo.Stuns"/>): one held by them is reached by all the others.</summary>
    /// <param name="monster">The monster.</param>
    public bool Stuns(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        if (_noTables)
            return false;
        try
        {
            return _data.Monsters.Find(monster.Class)?.Stuns == true;
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return false;
        }
    }

    /// <summary>Told of a kind that has landed a hard blow on the character: it strikes hard from now on, whatever the tables say of it.</summary>
    /// <param name="kind">The kind.</param>
    public void HitHard(MonsterId kind) => _hitHard.TryAdd(kind, true);

    // Under this share of its level's damage, what the tables say of a unique's blow is not what it strikes for: it swings the weapon it carries, which no table
    // tells. (The three Ancients, 4 to 7 at level 87, alone of all enemies; 247 of 1,037 measured, and Ysmira dead within 5 s casting Static Field between two of
    // them, their first blow being the one to learn from; run4258 14:14:43-14:14:48, 27 December 2026.)
    private const double OwnBlow = 0.1;

    // The kinds seen to strike hard, as long as the program runs: a kind strikes the same in every game.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<MonsterId, bool> _hitHard = new();

    /// <summary>
    /// Whether one blow of <paramref name="monster"/> takes a tenth of the life of <paramref name="player"/> or more, before their armour and resistances, by the
    /// game's tables for its kind, the level and the difficulty, or by a blow it has landed (<see cref="HitHard"/>); false for a kind the tables lack.
    /// </summary>
    internal bool StrikesHard(MainPlayer player, Monster monster)
    {
        if (_hitHard.ContainsKey(monster.Class))
            return true;
        if (_noTables || (player.GetStat(StatId.MaxLife) ?? 0) is not (> 0 and var life))
            return false;
        try
        {
            var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
            var level = _data.Levels.Find(player.Area)?.MonsterLevelIn(difficulty) ?? 0;
            return _strength.Of(monster.Class, difficulty, level, monster.Type) is { Blows.Length: > 0 } might
                && might.Blows.Max(b => b.Physical + b.Elemental.Sum(e => e.Damage)) is var blow
                && (blow >= life / 10.0 || monster.Type is MonsterType.Unique or MonsterType.SuperUnique && blow < might.LevelDamage * OwnBlow);
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return false;
        }
    }

    /// <summary>
    /// Whether <paramref name="monster"/> takes half the life of <paramref name="player"/> or more from whoever stands beside it as it dies, before their armour, by the
    /// game's tables for its kind, the level and the difficulty; false for one that does not blow up, and for a kind the tables lack.
    /// </summary>
    internal bool BlastTakesHalf(MainPlayer player, Monster monster)
    {
        if (_noTables || !ExplodesOnDeath(monster) || (player.GetStat(StatId.MaxLife) ?? 0) is not (> 0 and var life))
            return false;
        try
        {
            var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
            var level = _data.Levels.Find(player.Area)?.MonsterLevelIn(difficulty) ?? 0;
            return _strength.Of(monster.Class, difficulty, level, monster.Type) is { } might && might.Life * MonsterStrength.BlastOfLife >= life / 2.0;
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return false;
        }
    }

    /// <summary>Whether <paramref name="monster"/> heals faster than most: at 1.8 % of its whole life a second or more (the vampires' 1.8 and 3 %, most others' 1.2 %).</summary>
    internal bool HealsFast(Monster monster) => _data.Monsters.Find(monster.Class)?.HealsPerSecond >= 0.018;

    // How near a healer stands to those it heals.
    private const int HealersAbout = 20;

    /// <summary>Whether <paramref name="monster"/> has its life back soon once it is let be: it heals fast itself, or one near it heals the others.</summary>
    internal bool HealsBack(Monster monster) => HealsFast(monster) || Enemies(monster.Position, HealersAbout).Any(m => m.Id != monster.Id && HealsOthers(m));

    /// <summary>
    /// Whether <paramref name="monster"/> raises or makes others and heals fast: fought to its end, as what it is left with it heals back while the others are shot,
    /// and those come to life again by it.
    /// </summary>
    // (Baal's second wave in Hell: his mummies left for a cold mage 0.5 to 3.6 s after each Blizzard was cast at one, 80 to 96 % of their life left, back to 100 % at
    // the next look; the two fought on for 17 and 21 s died, and of some twenty-five fights with the mages in between none ended with one dead for good; run4286
    // 00:14:28-00:19:43, 28 December 2026.)
    internal bool FoughtToItsEnd(Monster monster) => (MakerRank(monster) > 0 || IsSummoner(monster)) && HealsFast(monster);

    // A character's own run, in subtiles a second: 11 steps back in some 0.9 s unhindered (run3853). The tables' 9 is the same for every class.
    private const double RunPace = 12;

    // The walk away weighed: the least a boss is kept off by.
    private const int WalkedAway = 11;

    /// <summary>Whether <paramref name="boss"/> runs slower than <paramref name="player"/>'s own run by a twentieth at least, by their speed as the game has it now: a walk away keeps it off for as long as they walk.</summary>
    /// <param name="boss">The boss walked away from.</param>
    /// <param name="player">The character, faster for a Burst of Speed or their boots, slower for a chill.</param>
    // (The game's percent is 100 for one who stands or walks, and 50 more while they run: Kessra's 124 and 174 by turns, and 15.9 steps a
    // second measured over 739 steps back, to Andariel's 10.7; run4095, 25 December 2026.)
    // (Four fifths at first: Hephasto's Holy Freeze slowed Kessra to 88 %, 10.6 a second to their 9.4, and the character stood 3 off them
    // with the traps at work, 100 % to 46 %; run4101 16:18:53-16:19:08, the same day. A walk costs a trapper nothing, so any gain is one.)
    public bool IsSlower(Monster boss, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Comes(boss, 1) <= RunsAt(player) * 0.95;
    }

    // How fast the character runs by their speed as the game has it now, in subtiles a second.
    // (A chill and a Holy Freeze at once take it below nothing, and the game walks on at a quarter: read as no speed known, it was taken for a full run. Thornwyn at -10 %
    // walked 11 steps back in 3 s from a pack that comes 14 a second, no cast made and the mercenary lost; run4348 13:36:55-13:37:03, 28 December 2026.)
    private static double RunsAt(MainPlayer player)
    {
        const uint running = 3;
        const double usual = 100, whileRunning = 150, least = 0.25;
        return RunPace * (player.GetStat(StatId.VelocityPercent) is { } now ? Math.Max(least, now / (player.Mode == running ? whileRunning : usual)) : 1);
    }

    /// <summary>
    /// Whether the character is slowed (a chill, a Holy Freeze) to half their run or less, and <paramref name="monster"/> comes faster than that: no step back on foot
    /// gets them clear of it, and each costs several casts.
    /// </summary>
    /// <param name="monster">The one stepped back from.</param>
    /// <param name="player">The character, with their speed as the game has it now.</param>
    internal bool CatchesSlowed(Monster monster, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return RunsAt(player) is <= RunPace / 2 and var pace && Comes(monster, 1) > pace;
    }

    /// <summary>
    /// Whether walking away from <paramref name="boss"/> on foot buys <paramref name="player"/> nothing: it comes after them so fast that it
    /// is back beside them before one cast is over. Not one a summon or the mercenary holds: that one does not follow.
    /// </summary>
    /// <param name="boss">The boss walked away from.</param>
    /// <param name="player">The character, with their cast's length.</param>
    // (Osmund walked from Andariel, 8 to their run of 9 in monstats.txt, for a fifth of each fight and cast half as often as they could; from
    // a Sand Raer pack's leader 7 s on end at full mana, twice, and was driven out: run3902 08:51 and 09:00:27, 23 December 2026. Duriel,
    // far faster still: run3861 17:41. A summon within 3 counted, and it is cast up to 6 off: Osmund stood 3 from Duriel all fight long and
    // took every blow, 50 life a second, the golem unhurt behind Duriel; run3906 09:54:13-09:54:27, 23 December 2026.)
    public bool KeepsUp(Monster boss, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(boss);
        ArgumentNullException.ThrowIfNull(player);
        return IsAsFast(boss, player) && !Holders().Any(h => h.DistanceTo(boss.Position) <= Combat.SummonAtTheBoss.Beside);
    }

    /// <summary>Whether <paramref name="monster"/> is back beside <paramref name="player"/> before one cast is over, however the character runs from it: held by a summon or not.</summary>
    internal bool IsAsFast(Monster monster, MainPlayer player)
    {
        var pace = Comes(monster, 1);
        return pace > 0 && WalkedAway * (1 - pace / RunsAt(player)) < pace * player.CastingFrames / 25.0;
    }

    // Where the companions stand that a monster strikes at: the mercenary and the summons alive, not a trap, which nothing strikes.
    // (Traps counted: with four beside Hephasto it was taken for held once the Shadow Master had fallen, not thrown back as it came, and struck the character from 88 % to 29 %; run4560
    // 01:56:58, 31 December 2026.)
    private List<Point> Holders() =>
        [.. _reader.ReadMonsters().Where(m => (m.IsMercenary || m.IsPet && !Combat.TrapPlacement.IsTrapUnit(m.Class)) && m.GetStat(StatId.Life) > 0).Select(m => m.Position)];

    /// <summary>
    /// Whether each of <paramref name="monsters"/> is held: a summon or the mercenary stands beside it, nearer to it than
    /// <paramref name="from"/> is, so it strikes at them and not at the character.
    /// </summary>
    /// <param name="monsters">The monsters asked about.</param>
    /// <param name="from">Where the character stands.</param>
    // (The three Ancients, held by the mercenary and the bear for 20 s, 13 off from a Druid at full life and mana who took them for a crowd not to
    // walk into and cast nothing until the mercenary fell; run4090 12:53:07-12:53:27, 25 December 2026.)
    internal bool AllHeld(IEnumerable<Monster> monsters, Point from)
    {
        var holders = Holders();
        return monsters.All(m => holders.Any(h => h.DistanceTo(m.Position) <= Combat.SummonAtTheBoss.Beside && h.DistanceTo(m.Position) < from.DistanceTo(m.Position)));
    }

    /// <summary>Whether half of <paramref name="monsters"/> or more are held (<see cref="AllHeld"/>): the fight is round a companion, not round the character. False for none.</summary>
    /// <param name="monsters">The monsters asked about.</param>
    /// <param name="from">Where the character stands.</param>
    internal bool MostHeld(IReadOnlyCollection<Monster> monsters, Point from) =>
        monsters.Count > 0 && 2 * monsters.Count(m => AllHeld([m], from)) >= monsters.Count;

    /// <summary>True while a monster swings, shoots or casts: it stands until that is over.</summary>
    internal static bool MidBlow(Monster monster) => monster.Mode is 4 or 5 or 7 or 8 or 9 or 10 or 11 or 14;

    /// <summary>Whether <paramref name="monster"/> is walking or running now (the game's monster modes 2 and 15).</summary>
    public static bool OnTheMove(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return monster.Mode is 2 or 15;
    }

    /// <summary>Every monster the game holds, the dead too.</summary>
    internal IReadOnlyList<Monster> Read() => [.. _reader.ReadMonsters()];

    /// <summary>How far <paramref name="monster"/> is from the character now, both read anew; null once it is dead or out of sight.</summary>
    internal double? OffNow(UnitId monster) =>
        _reader.ReadMainPlayer() is { } me && Enemies(me.Position, 60).FirstOrDefault(m => m.Id == monster) is { } it ? me.Position.DistanceTo(it.Position) : null;

    /// <summary>The enemies within <paramref name="range"/> of <paramref name="from"/>, nearest first.</summary>
    public IEnumerable<Monster> Enemies(Point from, int range)
    {
        var read = _reader.ReadMonsters();
        Motion?.Read(read);
        Sightings?.Read(read);
        // (Not the barbarians freed from their cages in the Frigid Highlands, POW: the character stepped back from one as from a monster.)
        return read.Where(m => m.IsEnemy && m.Class != MonsterId.POW && from.DistanceTo(m.Position) <= range).OrderBy(m => from.DistanceTo(m.Position));
    }

    /// <summary>The standing pieces of a Bone Prison or a Bone Wall within <paramref name="range"/> of <paramref name="from"/>, nearest first.</summary>
    public IEnumerable<Monster> ConjuredWalls(Point from, int range) =>
        _reader.ReadMonsters().Where(m => m.IsConjuredWall && m.GetStat(StatId.Life) > 0 && from.DistanceTo(m.Position) <= range)
            .OrderBy(m => from.DistanceTo(m.Position));

    /// <summary>All bones that stand within <paramref name="range"/> of <paramref name="from"/>, a monster's (<see cref="ConjuredWalls"/>) and the character's own, nearest first.</summary>
    internal IEnumerable<Monster> StandingBones(Point from, int range) =>
        ConjuredWalls(from, range).Concat(_reader.ReadBones().Where(m => from.DistanceTo(m.Position) <= range)).DistinctBy(m => m.Id)
            .OrderBy(m => from.DistanceTo(m.Position));

    /// <summary>
    /// The nearest piece of the Bone Prison that shuts in whoever stands at <paramref name="at"/> (all four of its pieces stand
    /// round it, whichever of them it stands by); null when none does, or a piece of it is broken.
    /// </summary>
    // (All four within 3 before: back through a portal between its bars, at one side of the prison and more than 3 from the other, the
    // character walked at Diablo against the bars for five seconds, not a blow at them; run4183 17:47:48-17:47:54, 26 December 2026.)
    public Monster? CagedBy(Point at) => ConjuredWalls(at, PrisonAcross).ToList() is { Count: >= 4 } bars && StandRound(at, bars) ? bars[0] : null;

    // The farthest a piece stands from whoever is in the prison with it.
    private const int PrisonAcross = 5;

    // Whether they stand on every side of it: nowhere half a turn or more without one.
    private static bool StandRound(Point at, IReadOnlyList<Monster> bars)
    {
        var turns = bars.Select(b => Math.Atan2(b.Position.Y - at.Y, b.Position.X - at.X)).Order().ToList();
        return turns.Zip(turns.Skip(1).Append(turns[0] + Math.Tau), (one, next) => next - one).All(gap => gap < Math.PI - 0.01);
    }

    /// <summary>
    /// The monsters that make <paramref name="at"/> a crowd the character does not walk into (empty when it is none): two or more
    /// within 8 of it, any within 4, or a unique or champion within 10, <paramref name="except"/> (the target) not counted.
    /// The one rule of every walk towards monsters: closer for a shot, round a wall, up to what only their mercenary can hurt.
    /// </summary>
    // (Round a wall in the River of Flame the character walked into a pack of World Killers, poisoned and stunned to 55%; a unique
    // Guardian's plain neighbour was walked to, 68% to dead in three seconds, Claw Viper Temple; bringing their mercenary to the
    // High Council's immune members the character walked in among the others, 93% to 53% in two seconds, Travincal, 17 December 2026.)
    public IReadOnlyList<Monster> Crowding(Point at, UnitId? except = null)
    {
        var others = Enemies(at, 10).Where(m => m.Id != except).ToList();
        return others.Count(m => m.Position.DistanceTo(at) <= 8) >= 2 || others.Any(m => m.Position.DistanceTo(at) <= 4)
               || others.Any(m => m.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique)
            ? others
            : [];
    }

    /// <summary>Told of every read of the monsters, so it knows how long each has stood still (none: nobody is told).</summary>
    public Combat.MonsterMotionTracker? Motion { get; init; }

    /// <summary>Told of every read of the monsters, so it knows where each was last seen (none: nobody is told).</summary>
    public MonsterSightings? Sightings { get; init; }

    /// <summary>
    /// Monster levels this far below the character's give little experience (the game cuts it once the character is
    /// more than five levels above the monster), so a travelling character runs past them.
    /// </summary>
    public const int LowExperienceGap = 5;

    /// <summary>True when the monster's hits drain mana: a Ghost or another of its kind, a will-o'-wisp, or a unique with Mana Burn.</summary>
    public bool DrainsMana(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return _data.Monsters.Find(monster.Class)?.DrainsMana == true || monster.Mods.Contains(ManaBurnMod);
    }

    // monumod.txt: manahit (a unique's Mana Burn).
    private const int ManaBurnMod = (int)MonsterMod.ManaBurn;

    /// <summary>True when the character's attack costs mana (a spell on the right button, not Attack).</summary>
    public static bool AttackUsesMana(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.RightSkill != SkillId.AttackSkill;
    }

    /// <summary>
    /// The least a kill has to be worth beside one of their own level (<see cref="MonsterExperience.Worth"/>) to be fought for: an
    /// ordinary monster eight levels below them gives 0.43 of that, one nine below 0.24 and one ten below 0.05.
    /// </summary>
    public const double WorthFightingFor = 0.4;

    /// <summary>
    /// What a kill of <paramref name="monster"/> is worth to them in experience beside one of their own level: 1 for that; null where
    /// the area's level is not known.
    /// </summary>
    public double? ExperienceWorth(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var difficulty = _acts.Act.Difficulty;
        if (_data.Levels.Find(player.Area)?.MonsterLevelIn(difficulty) is not { } level || level <= 0)
            return null;
        return MonsterExperience.Worth(monster.Type, _data.Monsters.Find(monster.Class) is null ? level : _experience.LevelOf(monster.Class, MonsterType.Normal, difficulty, level), player.Level);
    }

    /// <summary>True for a monster of the character's own level or a higher one, by the area and the game's tables; false where they cannot tell.</summary>
    public bool OfTheirLevel(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var difficulty = _acts.Act.Difficulty;
        return _data.Levels.Find(player.Area)?.MonsterLevelIn(difficulty) is > 0 and var level
            && (_data.Monsters.Find(monster.Class) is null ? level : _experience.LevelOf(monster.Class, monster.Type, difficulty, level)) >= player.Level;
    }

    /// <summary>True when a kill of <paramref name="monster"/> still gives their experience worth fighting for (<see cref="WorthFightingFor"/>).</summary>
    public bool GivesExperience(MainPlayer player, Monster monster) => ExperienceWorth(player, monster) is not { } worth || worth >= WorthFightingFor;

    /// <summary>True for Act IV's trapped souls: fire-spitting traps in the walls, which come after nobody and which nothing hurts, a mercenary neither.</summary>
    internal static bool InTheWall(Monster monster) => monster.Class is MonsterId.TrappedSoul or MonsterId.TrappedSoul2;

    /// <summary>True when hitting the monster lets loose lightning: Lightning Enchanted, or a scarab beetle.</summary>
    // (Moved to D2Dotnet.Game.MonsterTraits.ShocksWhenHit, stage 11.)
    public static bool ShocksWhenHit(Monster monster) => monster.ShocksWhenHit();

    /// <summary>
    /// True when the monster resists the attack the character would make now so much (95% or more, such as
    /// Bishibosh against Fire Bolt: fire enchanted and magic resistant) that fighting it is a waste.
    /// </summary>
    // Act IV's trapped souls: fire-spitting traps in the walls, never hurt (twelve casts each, life still 100%).
    public bool IsImmune(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return InTheWall(monster) || !_hurt.Value.CanHurt(player, monster);
    }

    /// <summary>
    /// True when the monster is immune to them (<see cref="IsImmune"/>) by what it has in every game: its class's resistances and,
    /// for a super unique, the modifiers superuniques.txt gives it. False when only a modifier rolled for this game makes it so,
    /// which a new game may not roll again.
    /// </summary>
    // (The Grand Vizier of Chaos is fire enchanted in every game: a fire Assassin left for a new game at each try would only
    // meet them so again; 21 December 2026.)
    public bool IsImmuneEveryGame(MainPlayer player, Monster monster) => IsImmuneAnywhere(player, AsInEveryGame(monster));

    /// <summary>
    /// True when the monster is immune to them (<see cref="IsImmune"/>) wherever it stands: by its resistances alone, not as what they throw comes to nothing over the lava
    /// it hovers on now. What is decided of a monster for longer than a shot, or of one that is not there yet, is decided by this.
    /// </summary>
    // (The Grand Vizier of Chaos, weighed before the seal was opened and so standing nowhere, was "only their mercenary's to hurt", with 50 % of their fire resisted: 55,000 gold and
    // a quarter of an hour of farming for a mercenary, run4504 08:34:48 to run4505 08:48:57, 30 December 2026.)
    internal bool IsImmuneAnywhere(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return IsImmune(player, monster with { Position = default });
    }

    /// <summary>The monster with only what it has in every game: for a super unique, the modifiers superuniques.txt gives it, and none rolled for this game.</summary>
    internal Monster AsInEveryGame(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        // (Nothing rolled on it: as it is, it is in every game.)
        if (monster.Mods.Count == 0)
            return monster;
        int[] fixedMods = monster.Type == MonsterType.SuperUnique && _data.Monsters.Find(monster.Class) is { } info
                          && _data.SuperUniques.FirstOrDefault(u => u.MonsterCode == info.Code) is { } unique
            ? [.. new[] { unique.Mods.First, unique.Mods.Second, unique.Mods.Third }.Where(m => m != 0)]
            : [];
        return monster with
        {
            Mods = fixedMods,
            // (The physical and magic ones too: Stone Skin adds to the first. All three Ancients with it, 443 s each to kill against 73 without, were fought as if
            // they came so every time; run4411 07:55:43, 29 December 2026.)
            Stats = new StatList([.. monster.Stats.Where(s => s.Id is not (StatId.FireResist or StatId.ColdResist or StatId.LightningResist or StatId.PoisonResist
                or StatId.DamageReduced or StatId.MagicResist))]),
        };
    }

    /// <summary>
    /// True for a unique, champion or super unique that is lightning enchanted (Rakanishu, packs with it): every hit on it sends out charged bolts,
    /// which kill a low level character from full life within seconds.
    /// </summary>
    public bool IsDeadly(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return monster.Mods.Contains(LightningEnchanted)
               || (monster.Type == MonsterType.SuperUnique && _data.Monsters.Find(monster.Class) is { } info
                   && _data.SuperUniques.Where(u => u.MonsterCode == info.Code).Any(u => u.Mods.First == LightningEnchanted || u.Mods.Second == LightningEnchanted || u.Mods.Third == LightningEnchanted));
    }

    // monumod.txt: lightning enchanted (read on a unique Foul Crow; a unique Vile Hunter pack with it killed the
    // sorceress as the character stepped out of a portal).
    private const int LightningEnchanted = (int)MonsterMod.LightningEnchanted;

    /// <summary>The level below which deadly monsters are left alone.</summary>
    public const int DeadlyBelowLevel = 13; // (no longer acted on: nothing foreseen makes them leave or wait, 17 December 2026)

    /// <summary>
    /// A monster's resistance: its class's for the difficulty (monstats.txt), with its unique modifiers (magic
    /// resistant +40 to fire, cold and lightning; fire, cold and lightning enchanted +75 to theirs; not a minion's) and what its stats
    /// add. A random unique's modifiers are not known, so they are not counted.
    /// </summary>
    public int Resistance(Monster monster, StatId resistance)
    {
        var own = OwnResistance(monster, resistance);
        return CursedBy(monster, resistance) is > 0 and var taken ? own - (own >= ResistancePierce.Immune ? taken / 5 : taken) : own;
    }

    private int OwnResistance(Monster monster, StatId resistance)
    {
        ArgumentNullException.ThrowIfNull(monster);
        var info = _data.Monsters.Find(monster.Class);
        var value = info?.ResistancesIn(_acts.KnownAct?.Difficulty ?? Difficulty.Normal).Of(resistance) ?? 0;
        // The modifiers read from memory (any unique or champion), else a super unique's from superuniques.txt.
        // (A minion carries its unique's modifiers, not what they add to its resistances: The Arreat Summit's monster bonuses give the
        // enchantments' +75% to the unique alone, its minions more damage from Nightmare on. Counted for them, the Grand Vizier of Chaos's
        // Storm Casters, 60% in Normal, read as immune to fire, and the character stood 20 s beside two of them; run3871, 20:46:41.)
        IEnumerable<int> mods = monster.Type == MonsterType.Minion ? [] : monster.Mods;
        if (monster.Mods.Count == 0 && monster.Type == MonsterType.SuperUnique && info is not null
            && _data.SuperUniques.FirstOrDefault(u => u.MonsterCode == info.Code) is { } unique)
            mods = [unique.Mods.First, unique.Mods.Second, unique.Mods.Third];
        {
            foreach (var mod in mods)
            {
                value += (mod, resistance) switch
                {
                    (8, StatId.FireResist or StatId.ColdResist or StatId.LightningResist) => 40,
                    // (+75 each, as the guides give the enchantments: gamerguides' resistances page, "Fire Enchanted ... Fire
                    // Resist: 75%".)
                    (9, StatId.FireResist) or (17, StatId.LightningResist) or (18, StatId.ColdResist) => 75,
                    _ => 0,
                };
            }
        }

        // The game's own stat, when the monster carries it, already holds the base (monstats) and its modifiers: not
        // added to the table's (a Burning Dead's 50 fire read as 100, immune, and the character hit them with their sword).
        return monster.GetStat(resistance) is { } inGame ? Math.Max(inGame, value) : value;
    }

    // What Lower Resist takes off its elements' resistances now (of one not immune), or 0.
    // (Stage 47: Lower Resist cast at it lately, from the Amazon's wand: its elements' resistances counted lower, a fifth
    // as much on an immune.)
    private int CursedBy(Monster monster, StatId resistance) =>
        resistance is StatId.FireResist or StatId.ColdResist or StatId.LightningResist or StatId.PoisonResist && Curses?.LowerResistOn(monster.Id) is { } level
            ? CurseMarks.LowerResistReduction(level) : 0;

    /// <summary>
    /// What is left of a monster's resistance for <paramref name="player"/>: <see cref="Resistance(Monster, StatId)"/> less
    /// what their items and masteries take off it (<see cref="Pierce"/>). What an attack of theirs does goes by this one.
    /// </summary>
    public int Resistance(MainPlayer player, Monster monster, StatId resistance)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Pierce is { } pierce ? pierce.Left(player, resistance, OwnResistance(monster, resistance), CursedBy(monster, resistance)) : Resistance(monster, resistance);
    }

    /// <summary>What their items and masteries take off a resistance; none: nothing is.</summary>
    public ResistancePierce? Pierce { get; set; }

    /// <summary>
    /// The curses the character cast lately (stage 47: Lower Resist from a wand), counted in <see cref="Resistance(Monster, StatId)"/>; none: no curse
    /// is counted, as before.
    /// </summary>
    public CurseMarks? Curses { get; set; }

    /// <summary>How much further than the fight range summoners are gone for.</summary>
    public const int SummonerReach = 10;

    /// <summary>True when the monster makes more monsters (raises the dead, lets them out of a nest, lays eggs): it is fought first.</summary>
    public bool IsSummoner(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return _data.Monsters.Find(monster.Class)?.IsSummoner == true;
    }

    // One that raises the dead (a shaman, a mummy's lord), not one that lets out or lays its own.
    internal bool RaisesTheDead(Monster monster) => _data.Monsters.Find(monster.Class) is { IsSummoner: true, Spawn.Length: 0 };

    // One that only stands there, whatever is done to it (monstats.txt's AI Idle: the siege's barricades and doors, a cage's door, a Bone
    // Prison's bars): it hurts nobody, and matters only where it walls the way.
    internal bool OnlyStands(Monster monster) => _data.Monsters.Find(monster.Class)?.Ai == "Idle";

    /// <summary>How near its middle a hammer has to come to hit it, in subtiles, by how wide its body is (<see cref="D2Dotnet.Data.MonsterInfo.Width"/>).</summary>
    // (A Sand Warrior, three wide, one east and two south in a tunnel: no hammer from there by the two of most, 22 s of steps beside it with their mana full and none thrown, where
    // one or two of them kill it; run4637 01:00:10-01:00:32, 2 January 2027. An Abyss Knight, two wide, 1.4 off is missed: run3963 23:36:34.)
    internal double HitWithin(Monster monster) => _data.Monsters.Find(monster.Class)?.Width switch { 1 => 0.5, >= 3 => 1.5, _ => 1 };

    /// <summary>How near its middle the character can stand beside it, in subtiles: their bodies do not overlap.</summary>
    // (160 steps that did not get there, run43xx to run4638: beside one three wide the character never stood nearer than two and one subtiles, and 15 of the 24 steps aimed nearer;
    // beside one two wide hardly ever nearer than two, and 24 did.)
    internal double RoomBeside(Monster monster) => _data.Monsters.Find(monster.Class)?.Width switch { 1 => 1, >= 3 => 2.2, _ => 2 };

    // A sand maggot's egg: it strikes nobody, and is one subtile wide, so the hammers fly round it. (Ten hammers in ten seconds at one two steps off, its life 100 % still,
    // as one of three about; run4637 00:54:26-00:54:36, 2 January 2027.)
    internal bool IsEgg(Monster monster) => _data.Monsters.Find(monster.Class)?.Ai == "MaggotEgg";

    // One of those a walk has to go round or break, for as long as it stands; bones fall by themselves (StandingBones).
    internal bool StandsInTheWay(Monster monster)
    {
        if (_noTables || monster.Class is MonsterId.BoneWall or >= MonsterId.BonePrison and <= MonsterId.BonePrison4)
            return false;
        try
        {
            return OnlyStands(monster);
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return false;
        }
    }

    // The copy a boss makes of itself (Baal's: monstats.txt's AI): what is done to it is not done to the boss, a new one takes its place, and it is gone once the character
    // has been away for some seconds. (Two visits to Baal's chamber, 34 Tornados, went to the copy, "guards: those first" and "in range, that one first", Baal at 75 % beside
    // it; run4413 09:08:48-09:09:49, 29 December 2026. Guides leave it be: maxroll.gg/d2/meta/worldstone-keep-and-baal-farming-guide, almarsguides.com on the Eve of Destruction.)
    internal bool IsCopy(Monster monster) => _data.Monsters.Find(monster.Class)?.Ai == "BaalCrabClone";

    // One that never leaves its spot (monstats.txt: no walk and no run; the river's tentacles, Gargoyle Traps, turrets, lightning spires), and makes no others: a character
    // who teleports is past it with the next hop. (Seven Blizzards and a Meteor at two Water Watcher Limbs in the ditch before Travincal's temple, 32 % off one of them, and
    // home without mana from the High Council; run4221 05:22:17-05:23:48, 27 December 2026.)
    internal bool HoppedPast(MainPlayer player, Monster monster) => player.Skills.ContainsKey(SkillId.Teleport) && !OnlyStands(monster) && !IsSummoner(monster)
        && StaysPut(monster.Class);

    private bool StaysPut(MonsterId kind)
    {
        if (_noTables)
            return false;
        try
        {
            return _strength.Of(kind, Difficulty.Normal, 0, MonsterType.Normal) is { Speed: 0 };
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return false;
        }
    }

    /// <summary>True when it blows up as it dies, at what stands beside it: not to be killed, nor let come, at arm's length.</summary>
    /// <param name="monster">The monster.</param>
    public bool ExplodesOnDeath(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return _data.Monsters.Find(monster.Class)?.ExplodesOnDeath == true;
    }

    /// <summary>Whether one that blows up as it dies is running up to the character: every shot before it is there spares its blast.</summary>
    /// <param name="player">The character.</param>
    public bool BlastRunsUp(MainPlayer player) => player is not null && Enemies(player.Position, Combat.SummonersFirstSelector.BlastComing).Any(m => OnTheMove(m) && ExplodesOnDeath(m));

    /// <summary>
    /// True when its corpse blows up at what stands beside it: one that does so by its kind (<see cref="ExplodesOnDeath"/>), or a fire enchanted
    /// unique, not its minions, who carry its modifiers (The Arreat Summit's monster bonuses).
    /// </summary>
    // (Ismail Vilehand, fire enchanted, dead beside the character: 95 % to 23 % at run4081 11:05:31, 99 % to 45 % at run4083 11:18:55, 25 December 2026.)
    internal bool CorpseBlowsUp(Monster monster) => FireEnchantedUnique(monster) || ExplodesOnDeath(monster);

    /// <summary>The most a blast of a corpse takes, in percent of its full life, where an enemy within <paramref name="range"/> blows them up (Nihlathak); 0: none does.</summary>
    internal int CorpsesBlownUp(Point at, int range) => Enemies(at, range).Select(BlowsUpCorpses).DefaultIfEmpty(0).Max();

    /// <summary>The most of a corpse's full life, in percent, that <paramref name="monster"/> blows it up for (Nihlathak); 0: it blows up none.</summary>
    internal int BlowsUpCorpses(Monster monster)
    {
        if (_noTables)
            return 0;
        try
        {
            return _data.Monsters.Find(monster.Class)?.BlowsUpCorpses ?? 0;
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return 0;
        }
    }

    // How far what a monster does as it dies reaches, in subtiles, with what it runs on between two looks (0: it does nothing): a blast 5, a cold
    // enchanted one's frost nova 15.7 (Combat.DeathNovaDodge).
    // (A cold enchanted Imp killed beside the character: 76 % to 30 % in the one ring, "losing 212 a second with 1 monsters about", and the
    // game left; run4183 17:54:52, 26 December 2026.)
    internal double DeathReaches(Monster monster) =>
        monster.Mods.Contains((int)MonsterMod.ColdEnchanted) ? 18 : CorpseBlowsUp(monster) ? 8 : 0;

    internal static bool FireEnchantedUnique(Monster monster) => monster.Type != MonsterType.Minion && monster.Mods.Contains((int)MonsterMod.FireEnchanted);

    /// <summary>
    /// The monsters the character can hurt that are on their mercenary, near the character, when the mercenary is losing to them (<see cref="LosesTo"/>):
    /// helped first, before anything is picked up or walked on to. Empty: the mercenary needs no help.
    /// </summary>
    // (What was no danger to the character counted as none at all: with a dozen monsters on the mercenary, 43% to 8% in 1.3 s, the character,
    // at full life, went to pick up a Studded Leather; run3984 09:01:28 in the Rocky Waste, 24 December 2026.)
    internal IReadOnlyList<Monster> OnTheMercenary(MainPlayer player)
    {
        if (_reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary) is not { LifePercent: > 0 and < NeedByElites and var life } mercenary
            || mercenary.Position.DistanceTo(player.Position) > MercenaryBeside)
            return [];
        var on = Enemies(mercenary.Position, MonsterStrength.ShotReach).Where(m => !IsImmune(player, m) && (m.Position.DistanceTo(mercenary.Position) <= MercenaryReached || ShootsFar(m))).ToList();
        return LosesTo(life, on.Count, on.Exists(m => m.IsElite)) ? on : [];
    }

    /// <summary>
    /// Whether the mercenary at <paramref name="life"/> per cent loses to so many <paramref name="on"/> them: below half their life to two or more, and below three quarters already
    /// where one of them is a champion, a unique or its minion, be it alone.
    /// </summary>
    // (Two Quill Rats, extra strong, lightning enchanted, a unique and its minion, shot the mercenary from more than 8 off: 60 % to dead in 2.8 s, 9 s after 21,060 gold had
    // brought them back, the character meanwhile making room in the bag for a Poleaxe; run4414 09:16:55-09:16:58, 29 December 2026.)
    internal static bool LosesTo(int life, int on, bool elite) => elite ? on > 0 && life < NeedByElites : on >= MercenaryPack && life < MercenaryInNeed;

    // (Below half their life, what is round them wins; one ordinary monster alone is theirs to kill. As near as the character's shots reach.)
    private const int MercenaryInNeed = 50, NeedByElites = 75, MercenaryBeside = 25, MercenaryReached = 8, MercenaryPack = 2;

    /// <summary>Whether <paramref name="monster"/> hits hard (<see cref="StrikesHard"/>) from as far as its shots reach (<see cref="MonsterStrength.ShotReach"/>).</summary>
    internal bool ShootsHard(MainPlayer player, Monster monster) => ShootsFar(monster) && StrikesHard(player, monster);

    /// <summary>Whether it hits from afar by the game's tables (Quill Rats, archers, mages).</summary>
    internal bool ShootsFar(Monster monster)
    {
        if (_noTables)
            return false;
        try
        {
            return _strength.Of(monster.Class, Difficulty.Normal, 0, MonsterType.Normal)?.Reach > MonsterStrength.SwingReach;
        }
        catch (FileNotFoundException)
        {
            _noTables = true;
            return false;
        }
    }

    // Those on the run to blow up at them, from as far off as they need a second and a half from.
    // (Durance of Hate, 14 December 2026: at 23:54:39 the character hopped clear of two undead Stygian Dolls, one was 19 off; nothing within
    // 14 of them, so the character picked up what lay there for 968 ms, and it took 300 of their 771. At 23:51:39 the same at a chest, 279.
    // They run 18 to 19.5 subtiles a second.)
    internal IEnumerable<Monster> ComingToBurst(Point spot) => Enemies(spot, BurstComesFrom).Where(m => m.Mode is 2 or 15 && ExplodesOnDeath(m));

    internal const int BurstComesFrom = 30;

    /// <summary>What makes the makers goes first: 0 for one that makes none, higher the more kinds come out of it, one from the other (<see cref="Data.MonsterInfo.MakerRank"/>).</summary>
    /// <param name="monster">The monster.</param>
    public int MakerRank(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return _data.Monsters.Find(monster.Class)?.MakerRank ?? 0;
    }

    /// <summary>True when one of its skills lays a curse on them (<see cref="Data.MonsterInfo.Curses"/>: an Oblivion Knight, a Succubus witch).</summary>
    /// <param name="monster">The monster.</param>
    public bool LaysCurses(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return _data.Monsters.Find(monster.Class)?.Curses == true;
    }

    /// <summary>
    /// How soon it is to be killed, before the rest, whatever is nearer: 0 for most; 1 for one that curses them or heals the others; above that a maker
    /// of monsters, the higher the more kinds come out of it (<see cref="MakerRank"/>).
    /// </summary>
    /// <param name="monster">The monster.</param>
    // (The guides on the Chaos Sanctuary: kill the Oblivion Knights first, their Amplify Damage, Decrepify and Lower Resist are what
    // make the others deadly: Maxroll's "Chaos Sanctuary Farming Guide", GamerGuides' "Chaos Sanctuary", d2emu's Terror Zone guide.
    // runs 2777 to 2782: 20 game leaves at 30-50 % cursed by them, 120-230 life a second lost against 23-40 healed.)
    // (An aura enchanted boss as well: their aura is on them and their pack while they stand near them, Conviction 80 off each of their
    // resistances, Fanaticism or Might on their blows. The Chaos Sanctuary's door, run3596 00:05:39: in a Conviction aura their fire
    // was 12 and their cold -26 among Venom Lords, 77 % to 15 % in 2 s. The guides: kill Lord De Seis, the Sanctuary's aura
    // enchanted boss, first, or draw their pack out of their aura: amazonbasin's Terror's End, GamerGuides' Chaos Sanctuary.)
    public int KillFirstRank(Monster monster) =>
        MakerRank(monster) is > 0 and var rank ? rank + 1 : LaysCurses(monster) || SpreadsAura(monster) || (HealsOthers(monster) && !LeftBehind(monster)) ? 1 : 0;

    /// <summary>
    /// The character while they fight from afar and can hop now, else null: who can leave those that heal the others behind, and kill what comes after
    /// them out of the healers' sight (null: nobody does).
    /// </summary>
    public Func<MainPlayer?>? ShootsAndHops { get; init; }

    // How many faster ones have to come, by how much faster, and from how near, for a healer to be left behind.
    private const int Followers = 2, FollowFrom = 35;
    private const double Faster = 1.25;

    /// <summary>
    /// True for one that only heals the others, while two or more that outrun it are about the character, who shoots and hops: led away from it and killed
    /// there first, and it after them.
    /// </summary>
    // (Travincal in Hell: among nine Zealots, who run 8 to 11 a second, and five Heirophants, who run 6, the character hopped back to a Heirophant again and
    // again for a shot; the Zealots' wounds closed, one dead in 50 s, and the Heirophants' Blizzards killed the character; run4218 04:35:57-04:37:01,
    // 27 December 2026. They heal while they see them: diablo2.diablowiki.net/Zakarum_Priest.)
    internal bool LeftBehind(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return ShootsAndHops is not null && HealsOthers(monster) && !WoundedHealer(monster) && MakerRank(monster) == 0 && !LaysCurses(monster) && !SpreadsAura(monster)
            && ShootsAndHops() is { } player && Comes(monster, 1) is > 0 and var pace
            && Enemies(player.Position, FollowFrom).Count(m => !HealsOthers(m) && Comes(m, 1) >= pace * Faster && !IsImmune(player, m)) >= Followers;
    }

    /// <summary>Whether <paramref name="monster"/>, a unique or one of its guard, heals others and is down to <see cref="FinishFrom"/> % of its life: killed now, before the others of its kind heal it again.</summary>
    /// <param name="monster">The monster.</param>
    // (A member of the High Council of Hell at 17 % left for a Zealot, and at 67 % a minute later; six of them between 17 % and 70 % and none killed in two minutes; run4223
    // 05:50:38-05:51:37, 27 December 2026.)
    public bool WoundedHealer(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return monster.LifePercent is > 0 and <= FinishFrom && monster.Type is MonsterType.Minion or MonsterType.Unique or MonsterType.SuperUnique && HealsOthers(monster);
    }

    /// <summary>The life, in percent, from which one that heals others is finished before anything else.</summary>
    public const int FinishFrom = 45;

    /// <summary>True when it heals the monsters about it (<see cref="Data.MonsterInfo.HealsOthers"/>: a Zakarum priest, a Council member).</summary>
    /// <param name="monster">The monster.</param>
    // (A Barbarian at Travincal swung Zealots from 10% back to 46% and from 46% to 73% while the Cantors healed them, and left the
    // game twice, run3707 05:58:33 and 06:03; the guides: kill the priests first, they heal the Zealots and each other while they see them: diablo2.diablowiki.net/Zakarum_Priest, diablo2.wiki.fextralife.com/Zakarum+Priest.)
    public bool HealsOthers(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return _data.Monsters.Find(monster.Class)?.HealsOthers == true;
    }

    /// <summary>True when it is aura enchanted (a boss whose aura lies on them and on their pack round them).</summary>
    /// <param name="monster">The monster.</param>
    public static bool SpreadsAura(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return monster.HasMod(MonsterMod.AuraEnchanted);
    }

    /// <summary>
    /// The nearest other enemy standing in the line from <paramref name="from"/> to the target, which a bolt would hit
    /// instead; null when the line is free of monsters.
    /// </summary>
    public static Monster? InTheWay(Point from, Monster target, IEnumerable<Monster> enemies)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(enemies);
        double dx = target.Position.X - from.X, dy = target.Position.Y - from.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1)
            return null;
        Monster? nearest = null;
        var nearestAlong = double.MaxValue;
        foreach (var other in enemies)
        {
            if (other.Id == target.Id)
                continue;
            double ox = other.Position.X - from.X, oy = other.Position.Y - from.Y;
            var along = (ox * dx + oy * dy) / length; // how far along the line
            var aside = Math.Abs(ox * dy - oy * dx) / length; // how far from it
            if (along > 0.5 && along < length - 1 && aside < InTheWayWidth && along < nearestAlong)
                (nearest, nearestAlong) = (other, along);
        }

        return nearest;
    }

    // Subtiles either side of a missile's line where a monster is hit instead of the target (a monster is about 2 wide).
    private const double InTheWayWidth = 1.6;
}
