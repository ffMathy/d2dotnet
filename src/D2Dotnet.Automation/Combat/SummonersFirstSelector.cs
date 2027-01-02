using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of the architecture's migration: FightNearby's choice of the next monster (Bot.Fight.cs), moved verbatim: summoners
// first, then (for an attack that costs mana) those that drain it, then those with a clear line, then the nearest. The
// interface takes them and the grid, not a FightContext (stage 35's) as section 5.4's Next(FightContext, ...) does.

/// <summary>Which monster to fight next.</summary>
/// <remarks>
/// Default <see cref="SummonersFirstSelector"/>: a summoner the character has a line to, then who drains their mana, then who
/// the character has a line to, the nearest first. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="ITargetSelector"/></example>
public interface ITargetSelector
{
    /// <summary>The monster of <paramref name="candidates"/> to fight next, or null when there is none.</summary>
    /// <param name="player">Them.</param>
    /// <param name="grid">The grid here, for the lines.</param>
    /// <param name="candidates">The monsters worth fighting.</param>
    Monster? Next(MainPlayer player, MapGrid grid, IReadOnlyList<Monster> candidates);
}

/// <summary>Summoners with a clear line first, then those that curse them, then the mana drainers (for a spell), then a clear line, then the nearest; then those the character hardly hurts, and what only stands there (a barricade) and a boss's copy of itself last.</summary>
public sealed class SummonersFirstSelector : ITargetSelector
{
    private readonly MonsterQueries _monsters;

    /// <summary>Asks <paramref name="monsters"/> which summon and which drain mana.</summary>
    public SummonersFirstSelector(MonsterQueries monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        _monsters = monsters;
    }

    /// <summary>Which of them the character can shoot, from here or from a hop away (null: those with a clear line).</summary>
    public RaiserReach? Reach { get; init; }

    /// <summary>Where a blast of theirs is on its way down: one seen to is passed over for another meanwhile (null: none is).</summary>
    public SkillCooldowns? Blasts { get; init; }

    /// <summary>Where a choice that took long is told, part by part (null: not told).</summary>
    public Microsoft.Extensions.Logging.ILogger? Logger { get; init; }

    // A choice slower than this is told: a diagnostic's threshold, not a timing of the game.
    private const long SlowChoice = 100;

    /// <summary>Their shots on their way: one they will kill is passed over for another (null: none is).</summary>
    public ShotsInFlight? Shots { get; init; }

    /// <summary>Whether one is beyond what the character can kill in good time (<see cref="IThreatAssessment.IsBeyond"/>): after all the others (null: none is).</summary>
    public Func<MainPlayer, Monster, bool>? Beyond { get; init; }

    /// <summary>How long the character needs to kill one, in seconds (<see cref="ThreatAssessment.SecondsToKill"/>); null: not told.</summary>
    public Func<MainPlayer, Monster, double>? SecondsToKill { get; init; }

    // From how many seconds on an ordinary unique is hardly hurt, as ThreatAssessmentOptions.OneIsBeyond has it for the others.
    private const double LongFight = 30;

    /// <summary>
    /// Whether the character hardly hurts one, so that all they can kill goes first: beyond them (<see cref="Beyond"/>), or a unique of no name of its own that takes over half
    /// a minute, one that curses, heals or lends its aura too. Never one that raises or makes others: that never ends.
    /// </summary>
    // (A unique Cantor immune to lightning, who heals the others, shot at with Fire Blast alone for 31 s, 100 % to 57 %, while Thrashers the traps kill came round the character,
    // killed the mercenary and drove them home; after the Thrashers it was dead in 7 s; run4455 20:07:20-20:07:52 and 20:08:47, 29 December 2026.)
    internal bool HardlyHurt(MainPlayer player, Monster monster) =>
        Beyond?.Invoke(player, monster) == true
        || monster.Type == MonsterType.Unique && !Survival.DefaultSurvivalPolicy.ActBosses.Contains(monster.Class) && _monsters.KillFirstRank(monster) <= 1
           && SecondsToKill?.Invoke(player, monster) > LongFight;

    // From how many times as long on a boss is not left for another, and one hardly hurt goes after the others hardly hurt.
    private const double MuchLonger = 2;

    /// <summary>
    /// Whether <paramref name="other"/> goes before <paramref name="target"/>, one the character hardly hurts: it is not such a one, or it takes them half as long or less.
    /// </summary>
    // (A unique Urdar immune to lightning among three minions the traps took a quarter of their due off, all four over half a minute's work: Fire Blast after Fire Blast at the
    // unique, 92 % to 89 % in 30 s, its lightning and its minions' blows meanwhile; run4480 01:58:48-01:59:18, 30 December 2026.)
    internal bool GoesBeforeHardlyHurt(MainPlayer player, Monster target, Monster other) =>
        !HardlyHurt(player, other)
        || SecondsToKill is { } seconds && seconds(player, other) is var theirs && theirs < double.PositiveInfinity && seconds(player, target) >= theirs * MuchLonger;

    /// <summary>
    /// Whether <paramref name="other"/>, a boss like <paramref name="target"/>, takes the character so much longer to kill that the target is not left for it, though it is
    /// the nearer one or alone in reach.
    /// </summary>
    // (Three bosses at once, the hardest one always the nearest: of 70 s with the Ancients in Hell most went to Korlic, 78 s to kill, some twenty attacks for 2 % of their
    // life, "that one first" each time Talic, 16 s, or Madawc, 21 s, stood a few steps out of range; run4264 15:59:59-16:01:09, 27 December 2026.)
    internal bool TakesMuchLonger(MainPlayer player, Monster target, Monster other) =>
        SecondsToKill is { } seconds && target.Type == MonsterType.SuperUnique && other.Type == MonsterType.SuperUnique
        && seconds(player, target) is > 0 and < double.PositiveInfinity and var one && seconds(player, other) >= one * MuchLonger;

    // Down to this share of its life, and no farther off than a spell is cast from, one goes before those at full life: a shot or two take what it strikes with away.
    // (Five of Baal's cold mages at 2, 5, 17, 28 and 37 % life, all of them shooting, and Static Field cast at the nearest, at 100 %: 73 % to 20 % of the character's life, and
    // the wave lost with the game; run4303 03:38:00-03:38:07, 28 December 2026.)
    internal const int NearlyDead = 25;
    private const int FinishedFrom = 20;

    // One this near is fought, whatever falls on it.
    internal const int CloseBy = 6;

    // One that blows up as it dies goes first from here on: it runs at them, and takes half their life whoever kills it beside them.
    // (Two undead Stygian Dolls came while the character went for a Dark Lord 25 off: 81% to 10%, Durance of Hate, 14 December 2026.
    // monstats2.txt's deathDmg: a share of its own life at what stands round it.)
    internal const int BlastComing = 20;

    /// <summary>
    /// Whether one of <paramref name="blasts"/> falls on <paramref name="monster"/> and it is left to that for the others: when it takes half of the life it has left
    /// or more, and not one that raises the others and heals fast (<see cref="MonsterQueries.FoughtToItsEnd"/>).
    /// </summary>
    // (Two Oblivion Knights in Baal's throne room shot at by turns, each left thirteen times for a Meteor that took a tenth of it: 30 s, neither dead, both shooting all the
    // while; run4289 00:55:07-00:55:37, 28 December 2026.)
    internal bool LeftToABlast(MainPlayer player, Monster monster, SkillCooldowns? blasts) =>
        blasts?.SeenTo(monster.Position) == true && !_monsters.FoughtToItsEnd(monster) && Shots?.TakesMost(player, monster) != false;

    /// <summary>
    /// True when <paramref name="monster"/> is passed over for now: a blast of theirs falls on it, or their shots on their way
    /// will kill it. <see cref="SummonerPriority"/> asks this too, so a fight is never left for one this would not pick.
    /// </summary>
    public bool Waits(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        // (One a Meteor of theirs falls on waits for it, the others go first meanwhile: never one that is at them.)
        // (Nor one that blows up: it runs on while the Meteor falls. Durance of Hate 1, 17:20:35: 78% to 32%.)
        return !(_monsters.ExplodesOnDeath(monster) && monster.Position.DistanceTo(player.Position) <= BlastComing) && LeftToABlast(player, monster, Blasts)
               && monster.Position.DistanceTo(player.Position) > CloseBy || Shots?.Enough(player, monster) == true;
    }

    /// <inheritdoc/>
    public Monster? Next(MainPlayer player, MapGrid grid, IReadOnlyList<Monster> candidates)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(candidates);
        // (Each key worked out once per monster, and the time each part takes summed: choosing among 9 in the Chaos Sanctuary
        // took 200 ms, run3588 22:46:39, and the log is to say which part.)
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long waits = 0, bursts = 0, ranks = 0, rest = 0;
        long lapStart = 0;
        void Lap(ref long part) { var now = watch.ElapsedTicks; part += now - lapStart; lapStart = now; }
        var keyed = new List<(Monster M, int Wait, int Last, int Burst, int Rank, int Drain, int Line, double Distance)>(candidates.Count);
        foreach (var m in candidates)
        {
            var wait = Waits(player, m) ? 1 : 0;
            Lap(ref waits);
            var burst = _monsters.ExplodesOnDeath(m) && m.Position.DistanceTo(player.Position) <= BlastComing
                && grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth) ? 0 : 1;
            Lap(ref bursts);
            // (A summoner only with a line to it: in the Plains of Despair three Flesh Spawners behind walls were walked after
            // one by one for 10 s, not a shot fired at full life and mana, until the pack round them had closed in and killed
            // them. One that comes into reach later ends another's fight: SummonerPriority.)
            // (What makes the makers before what it made: a sand maggot before its eggs, however near those lie.)
            var rank = _monsters.KillFirstRank(m) is > 0 and var r && (Reach?.Reaches(player, m, grid) ?? grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth)) ? r : 0;
            Lap(ref ranks);
            // (One that drains their mana with a line to it alone, as a raiser: behind a wall it was left for one in line, and picked again.)
            var line = grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth);
            // (What only stands there after all that can hurt them: a barricade was fought for 7 s with Death Maulers' minions about, run3972
            // 01:23:51, 24 December 2026.)
            // (Nor one the character hardly hurts before those they can kill.)
            keyed.Add((m, wait, _monsters.IsCopy(m) ? 3 : _monsters.OnlyStands(m) ? 2 : HardlyHurt(player, m) ? 1 : 0, burst, rank, line && MonsterQueries.AttackUsesMana(player) && _monsters.DrainsMana(m) ? 0 : 1, line ? 0 : 1, player.Position.DistanceTo(m.Position)));
            Lap(ref rest);
        }

        if (watch.ElapsedMilliseconds > SlowChoice && Logger is { } logger)
        {
            double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            CombatLog.Line(logger, $"Slow: choosing among {candidates.Count} took {watch.ElapsedMilliseconds} ms: what their shots and blasts leave {Ms(waits):0} ms, "
                + $"those that blow up {Ms(bursts):0} ms, those to kill first and whether the character reaches them {Ms(ranks):0} ms, the rest {Ms(rest):0} ms.");
        }

        // (With another beside the character that one stays first, as it strikes meanwhile: only one nearly dead as near goes before it.)
        // (A Steel Weevil at full life 4 off gone for, a Horror Mage at 10 % 6 off and three Serpent Magi at 3 to 30 % beside it: 89 % to 47 % of the character's life in 1.5 s, none of
        // them dead and the game given up for them; run4702 18:08:07, 2 January 2027.)
        var pressed = keyed.Exists(k => k.Distance <= CloseBy && k.M.LifePercent > NearlyDead);
        // (Among those hardly hurt, the ones another takes half as long as or less after that other.)
        var hard = keyed.Where(k => k.Last == 1).Select(k => k.M).ToList();
        var longest = hard.Count < 2 ? [] : hard.Where(m => hard.Exists(o => o.Id != m.Id && GoesBeforeHardlyHurt(player, m, o))).Select(m => m.Id).ToHashSet();
        return keyed.OrderBy(k => k.Last).ThenBy(k => longest.Contains(k.M.Id) ? 1 : 0).ThenBy(k => k.Wait).ThenBy(k => k.Burst).ThenByDescending(k => k.Rank)
            .ThenBy(k => k.Rank > 0 && _monsters.WoundedHealer(k.M) ? k.M.LifePercent : 100).ThenBy(k => k.Drain).ThenBy(k => k.Line)
            .ThenBy(k => k.M.LifePercent <= NearlyDead && k.Distance <= (pressed ? CloseBy : FinishedFrom) ? 0 : 1).ThenBy(k => k.Distance)
            .Select(k => k.M).FirstOrDefault();
    }
}
