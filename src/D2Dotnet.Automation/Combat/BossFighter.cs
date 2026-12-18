using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's Boss.Fight (Quests.cs) is the BossFighter, which asks its
// IBossTactics, the highest Priority whose CanUse holds first: PlainBossTactic for every boss (Boss.Fight's loop, moved
// verbatim with its comments) and PortalFirstBossTactic in an act boss's level (Bot.HitAndRun: Duriel's, the Council's...),
// the same loop with the town portal opened where the boss is first seen. The walk is the Walker's (Bot.WalkTo), the
// portal the TownPortalService's (Bot.OpenPortalHere), the fight of one monster the FightEngine's (then through the
// seam, Bot.Fight), the picture then the seam's (Bot.Proof). Departures, and why: synchronous (Fight, not FightAsync) like every step round it;
// the outcome is Boss.Fight's bool (dead, or not), not a FightOutcome, as nothing asks more; the context holds the
// boss's test and name, not a Monster, because Boss.Fight finds the boss itself (and again after it is lost); the
// mobility's CanUse is not asked, as neither tactic needs one.
// Stage 62: FightAsync, as section 5.3 has it (still Boss.Fight's bool): the buffs, the summons, the walks up to the boss and
// the fights of it awaited, a token passed down; the opening where the boss is first seen stays an Action (the town portal
// is the Town stage's).
// Stage 69 (step 10): the ILegacyFight seam retired; the fight is the IMonsterFight's (the FightEngine), the picture the
// ProofTrail's (Bot.Proof forwarded to it).

/// <summary>A boss to fight: how it is told from the others, its name, and her as read when the fight began.</summary>
public sealed class BossContext
{
    /// <summary>The boss told by <paramref name="isBoss"/>, named <paramref name="name"/> in the log.</summary>
    public BossContext(Func<Monster, bool> isBoss, string name, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(isBoss);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(player);
        (IsBoss, Name, Player) = (isBoss, name, player);
    }

    /// <summary>True for the boss.</summary>
    public Func<Monster, bool> IsBoss { get; }

    /// <summary>Its name, as the log and the pictures say it.</summary>
    public string Name { get; }

    /// <summary>Her, as read when the fight began.</summary>
    public MainPlayer Player { get; }
}

/// <summary>How to fight one boss. Several per boss; the highest <see cref="Priority"/> whose <see cref="CanUse"/> holds wins.</summary>
/// <remarks>
/// The <see cref="BossFighter"/>'s defaults: <see cref="PortalFirstBossTactic"/> (10, in the act bosses' levels)
/// and <see cref="PlainBossTactic"/> (0). The acts' encounters have their own, held by their quests (the moat, the
/// seals, the Ancients, Baal's waves). The list is fixed: to add one, register a <see cref="BossFighter"/> with it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IBossTactic"/></example>
public interface IBossTactic
{
    /// <summary>Higher is asked first.</summary>
    int Priority { get; }

    /// <summary>True when this tactic fits the boss and where she is.</summary>
    bool CanUse(BossContext context);

    /// <summary>Fights the boss until it is dead; false when it is still alive (or never seen).</summary>
    Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default);
}

/// <summary>A boss fought until dead, by the first of its tactics that can be used.</summary>
public sealed class BossFighter : IBossFightSteps
{
    private readonly HeartbeatPlayer _player;
    private readonly IBuffStrategy? _buffs;
    private readonly ISummonStrategy? _summons;

    /// <summary>A boss fighter asking <paramref name="tactics"/>, highest priority first.</summary>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="tactics">The tactics.</param>
    /// <param name="buffs">Her buffs, put on before the boss (stage 43; none: nothing cast first).</param>
    /// <param name="summons">Her summons, cast before the boss (stage 43; none: nothing cast first).</param>
    public BossFighter(HeartbeatPlayer player, IEnumerable<IBossTactic> tactics, IBuffStrategy? buffs = null, ISummonStrategy? summons = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(tactics);
        (_player, _buffs, _summons) = (player, buffs, summons);
        // (A stable sort: two of the same priority keep the order they were given in.)
        Tactics = tactics.OrderByDescending(t => t.Priority).ToList();
    }

    /// <summary>The tactics, in the order they are asked.</summary>
    public IReadOnlyList<IBossTactic> Tactics { get; }

    /// <summary>The tactic that would fight the boss now (none when none can be used).</summary>
    public IBossTactic? For(BossContext context) => Tactics.FirstOrDefault(t => t.CanUse(context));

    /// <summary>
    /// The boss (in sight) fought until dead: a fight ends when it is out of sight a moment (Andariel's "lost after
    /// 0.9 s"), so back to where it was last seen, and again; in an act boss's level with her own town portal standing.
    /// False when it is still alive (or never seen).
    /// </summary>
    public async Task<bool> FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default)
    {
        var killed = new StrongBox<bool>();
        await Runner.RunAsync(Fight(isBoss, name, killed), cancellationToken: cancellationToken).ConfigureAwait(false);
        return killed.Value;
    }

    /// <summary>Runs the fights' routines (.claude/rules/flow-and-interrupts.md); the one from DI shares the panel's tree.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private RoutineRunner? _runner;

    /// <summary><see cref="FightAsync"/> as a routine: her buffs first, then the tactic's fight nested.</summary>
    /// <param name="isBoss">Which monster is the boss.</param>
    /// <param name="name">His name, as a player says it.</param>
    /// <param name="killed">Set true once he is dead.</param>
    public Routine Fight(Func<Monster, bool> isBoss, string name, StrongBox<bool> killed) => Routines.Do("", ct => FightCore(isBoss, name, killed, ct));

    private async Task FightCore(Func<Monster, bool> isBoss, string name, StrongBox<bool> killed,
        CancellationToken cancellationToken)
    {
        // (Stage 43: her buffs and summons up before the boss, section 6.5's BeforeBoss.)
        await Runner.Scope.MarkAsync($"ready for {name}", cancellationToken).ConfigureAwait(false);
        if (_buffs is not null)
            await _buffs.KeepUpAsync(BuffMoment.BeforeBoss, cancellationToken).ConfigureAwait(false);
        if (_summons is not null)
            await _summons.MaintainAsync(BuffMoment.BeforeBoss, cancellationToken).ConfigureAwait(false);
        var context = new BossContext(isBoss, name, _player.Player());
        if (For(context) is not { } tactic)
            return;
        await Runner.Scope.MarkAsync($"fighting {name}", cancellationToken).ConfigureAwait(false);
        await Runner.Scope.PullAsync(BossTactics.Fight(tactic, context, killed), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Every boss: found, walked up to, fought until dead (Boss.Fight).</summary>
public sealed class PlainBossTactic : IBossTacticSteps
{
    private readonly BossRounds _rounds;

    /// <summary>The plain fight of a boss.</summary>
    /// <param name="reader">The boss's reads.</param>
    /// <param name="monsters">Whether it is immune to every skill she has.</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level she stands in.</param>
    /// <param name="monsterFight">The fight of one monster (the FightEngine).</param>
    /// <param name="proof">The pictures in the trail.</param>
    /// <param name="walker">The walk up to it, fighting on the way.</param>
    /// <param name="clock">The wait for the guards to come to her.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="byMercenary">A boss she cannot hurt left to her mercenary; none: left for another game.</param>
    public PlainBossTactic(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, IMonsterFight monsterFight,
        ProofTrail proof, IWalker walker, IGameClock clock, ILogger? logger = null, MercenaryBossFight? byMercenary = null) =>
        _rounds = new BossRounds(reader, monsters, player, grid, monsterFight, proof, walker, clock, logger, byMercenary);

    /// <summary>How near a boss's guards are fought, and how near they count as on their way to her.</summary>
    public const int InReach = 30, Coming = 45;

    /// <summary>
    /// The guards to fight before <paramref name="boss"/>: the monsters <paramref name="within"/> so far of her at <paramref name="me"/> (not the
    /// ones <paramref name="leftOut"/>) while there are three or more; none when fewer.
    /// </summary>
    /// <param name="me">Where she stands.</param>
    /// <param name="boss">The boss.</param>
    /// <param name="monsters">The monsters about.</param>
    /// <param name="leftOut">True for one not to be fought (immune, given up on).</param>
    /// <param name="within">How near her they count.</param>
    public static IReadOnlyList<Monster> GuardsToFight(Point me, Monster boss, IEnumerable<Monster> monsters, Func<Monster, bool> leftOut, int within = InReach)
    {
        ArgumentNullException.ThrowIfNull(boss);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(leftOut);
        var guards = monsters.Where(m => m.IsEnemy && m.Id != boss.Id && m.Position.DistanceTo(me) <= within && !leftOut(m)).ToList();
        return guards.Count >= 3 ? guards : [];
    }

    /// <inheritdoc/>
    public int Priority => 0;

    /// <inheritdoc/>
    public bool CanUse(BossContext context) => true;

    /// <inheritdoc/>
    public Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default) => BossRounds.RunAsync(this, context, cancellationToken);

    /// <inheritdoc/>
    public Routine Fight(BossContext context, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _rounds.Fight(context, whenFound: null, killed);
    }
}

/// <summary>
/// A boss in an act boss's level (Duriel's, the Council's...): the plain fight, with a town portal opened where the boss is
/// first seen, out of its reach, to walk into when life runs low and come back with the boss still hurt.
/// </summary>
public sealed class PortalFirstBossTactic : IBossTacticSteps
{
    private readonly BossRounds _rounds;
    private readonly ITownPortalHere _portals;
    private readonly IReadOnlySet<AreaId> _hitAndRun;
    private readonly ILogger _logger;

    /// <summary>The fight of a boss with a way out left standing first.</summary>
    /// <param name="reader">The boss's reads.</param>
    /// <param name="monsters">Whether it is immune to every skill she has.</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level she stands in.</param>
    /// <param name="monsterFight">The fight of one monster (the FightEngine).</param>
    /// <param name="proof">The pictures in the trail.</param>
    /// <param name="walker">The walk up to it, fighting on the way.</param>
    /// <param name="portals">The town portal opened and left standing.</param>
    /// <param name="hitAndRunAreas">The act bosses' levels (the bot's HitAndRun).</param>
    /// <param name="clock">The wait for the guards to come to her.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="byMercenary">A boss she cannot hurt left to her mercenary; none: left for another game.</param>
    public PortalFirstBossTactic(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, IMonsterFight monsterFight,
        ProofTrail proof, IWalker walker,
        ITownPortalHere portals, IReadOnlySet<AreaId> hitAndRunAreas, IGameClock clock, ILogger? logger = null, MercenaryBossFight? byMercenary = null)
    {
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(hitAndRunAreas);
        _rounds = new BossRounds(reader, monsters, player, grid, monsterFight, proof, walker, clock, logger, byMercenary);
        (_portals, _hitAndRun) = (portals, hitAndRunAreas);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 10;

    /// <inheritdoc/>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _hitAndRun.Contains(context.Player.Area);
    }

    /// <inheritdoc/>
    // (Stage 63: the portal opened where the boss is first seen is awaited, as the town portal is asynchronous.)
    public Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default) => BossRounds.RunAsync(this, context, cancellationToken);

    /// <inheritdoc/>
    public Routine Fight(BossContext context, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _rounds.Fight(context, whenFound: async token =>
        {
            // In an act boss's level: a way out left standing first (as for Duriel and the High Council), to
            // walk into when life runs low and come back with the boss still hurt; opened here, where the boss
            // is first seen, out of his reach (one cast beside Mephisto had her die on the way to it).
            if (await _portals.OpenPortalHereAsync(token).ConfigureAwait(false))
                CombatLog.Line(_logger, $"A town portal standing for the fight with {context.Name}.");
        }, killed);
    }
}

// Boss.Fight's loop (Quests.cs), moved verbatim with its comments: the two tactics share it, the portal's tactic with its
// opening where the boss is first seen.
internal sealed class BossRounds
{
    // How near a guard left unhurt has to come to be fought again: at her side, where the walls no longer stand between.
    // How many guard fights before it is judged whether they are thinning: enough for a breeder or two to fall.
    private const int GuardsJudgedEvery = 6;

    private const int UnhurtCloseIn = 10;

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IMonsterFight _monsterFight;
    private readonly ProofTrail _proof;
    private readonly IWalker _walker;
    private readonly ILogger _logger;
    private readonly SummonersFirstSelector _selector;
    private readonly IGameClock _clock;
    private readonly MercenaryBossFight? _byMercenary;

    // The checkpoints: inside the bot's run they are that run's (StepScope's frame is the flow's).
    private readonly StepScope _steps = new();

    public BossRounds(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, IMonsterFight monsterFight,
        ProofTrail proof, IWalker walker, IGameClock clock, ILogger? logger, MercenaryBossFight? byMercenary)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsterFight);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(walker);
        (_reader, _monsters, _player, _grid, _monsterFight, _proof, _walker) = (reader, monsters, player, grid, monsterFight, proof, walker);
        ArgumentNullException.ThrowIfNull(clock);
        (_clock, _byMercenary) = (clock, byMercenary);
        _selector = new SummonersFirstSelector(monsters);
        _logger = logger ?? NullLogger.Instance;
    }

    private void Log(string line) => CombatLog.Line(_logger, line);

    public Routine Fight(BossContext context, Func<CancellationToken, Task>? whenFound, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(killed);
        return Routines.Do("", ct => FightCore(context, whenFound, killed, ct));
    }

    // The Task form of a tactic's fight, for a caller outside a routine: run on a runner of its own (no panel steps).
    public static async Task<bool> RunAsync(IBossTacticSteps tactic, BossContext context, CancellationToken cancellationToken)
    {
        var killed = new StrongBox<bool>();
        await new RoutineRunner().RunAsync(tactic.Fight(context, killed), cancellationToken: cancellationToken).ConfigureAwait(false);
        return killed.Value;
    }

    private async Task FightCore(BossContext context, Func<CancellationToken, Task>? whenFound, StrongBox<bool> killed,
        CancellationToken cancellationToken)
    {
        var name = context.Name;
        var guardFights = new Dictionary<UnitId, int>();
        // Guards a fight left unhurt (no shot: a Ghost in the wall, one round a corner): not chosen again while they keep
        // off her. (Run 2915, the Countess: the same Ghost fought seven times, "round the wall" and "no shot" each time,
        // 0.3 to 3.5 s a go, and 86 s before the Countess herself.)
        var unhurt = new HashSet<UnitId>();
        // When the guards were begun on, and the fights that left one unhurt: told once they are done, so a slow start on
        // a boss shows whether it was guards she could not shoot. (Since 61b4c2d no Countess guard was fought unhurt twice,
        // but her guards still took 9 to 61 s a run, 32 s of it in 21 fights with no shot, run2943 19:43-20:19.)
        DateTimeOffset? guardsBegan = null;
        var (unhurtFights, unhurtTime) = (0, TimeSpan.Zero);
        bool IsBoss(Monster m) => context.IsBoss(m);
        // (None for one who makes them himself, Blood Raven with her zombies: himself first, or there is no end to them. Nor
        // does the walk up to him stop for them: it ended at once, round after round, and the fight with it, no shot fired.)
        // Guards who breed more of themselves, and fewer of them none the wiser for her fights: no end to them, so himself.
        // (Run 3552, Hephasto in Hell: cold-immune Grotesques birthing Wyrms, 49 met and 17 killed in 60 s, driven out six
        // times while still on the guards, Hephasto hardly hit.) Judged on what the fights did, never ahead of them.
        var (guardsAtStart, endless) = (0, false);
        IReadOnlyList<Monster> Guards(Monster boss, int within = PlainBossTactic.InReach)
        {
            if (endless)
                return [];
            var me = _player.Player();
            var guards = PlainBossTactic.GuardsToFight(me.Position, boss, _reader.ReadMonsters(), m => _monsters.IsImmune(me, m) || guardFights!.GetValueOrDefault(m.Id) >= 8
                || (unhurt.Contains(m.Id) && m.Position.DistanceTo(me.Position) > UnhurtCloseIn), within);
            return guards.Count > 0 && _monsters.IsSummoner(boss) ? [] : guards;
        }
        Point? lastSeen = null;
        var waits = 0;
        for (var round = 0; round < 12; round++)
        {
            if (_reader.ReadMonsters().FirstOrDefault(IsBoss) is { } found)
            {
                if (round == 0)
                {
                    Log($"{name} found.");
                    _proof.Proof($"{name} found", true);
                    // (Stage 36: the town portal left standing in an act boss's level is the PortalFirstBossTactic's.)
                    if (whenFound is not null)
                        await whenFound(cancellationToken).ConfigureAwait(false);
                }

                // Far off, the game holds the boss without its life (it reads 0%, Andariel seen from the stairs):
                // up to it first, fighting on the way; only close does 0% mean dead.
                lastSeen = found.Position;
                // His guards first, the nearest to her, while three or more of them are about. (Izual was shot at past
                // twelve of them, who stopped the bolts and closed in: no hurt done to him in 36 s, and out at 29%.)
                if (Guards(found) is { Count: > 0 } guards && _selector.Next(_player.Player(), _grid.GridHere(), guards) is { } guard)
                {
                    if (guardFights.Count == 0)
                    {
                        Log($"{name} has guards about him: those first.");
                        guardsBegan = _clock.Time.GetUtcNow();
                        guardsAtStart = guards.Count;
                    }
                    else if (guardFights.Values.Sum() % GuardsJudgedEvery == 0 && guards.Count >= guardsAtStart && guards.Any(_monsters.IsSummoner))
                    {
                        endless = true;
                        Log($"{name}'s guards keep coming ({guardsAtStart} when she began, {guards.Count} after {guardFights.Values.Sum()} fights, "
                            + $"{string.Join(", ", guards.Where(_monsters.IsSummoner).Select(g => g.Class.ToString()).Distinct())} making more): {name} himself now.");
                        continue;
                    }
                    guardFights[guard.Id] = guardFights.GetValueOrDefault(guard.Id) + 1;
                    var lifeBefore = guard.LifePercent;
                    var fightBegan = _clock.Time.GetUtcNow();
                    await _steps.PullAsync(Fights.With(_monsterFight, guard.Id, seconds: 12), cancellationToken).ConfigureAwait(false);
                    if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == guard.Id) is { IsEnemy: true } after && after.LifePercent >= lifeBefore)
                    {
                        unhurt.Add(guard.Id);
                        (unhurtFights, unhurtTime) = (unhurtFights + 1, unhurtTime + (_clock.Time.GetUtcNow() - fightBegan));
                    }
                    else
                    {
                        unhurt.Remove(guard.Id);
                    }
                    round = Math.Max(0, round - 1); // (not one of the boss's rounds)
                    continue;
                }

                if (guardsBegan is { } began)
                {
                    Log($"{name}'s guards done in {(_clock.Time.GetUtcNow() - began).TotalSeconds:F0} s: {guardFights.Count} fought, {guardFights.Values.Sum()} fights, "
                        + $"{unhurtFights} of them leaving one unhurt ({unhurtTime.TotalSeconds:F1} s); {name} next.");
                    guardsBegan = null;
                }

                if (_player.Player().Position.DistanceTo(found.Position) > 25)
                {
                    // Hopped out of his guards, and they on their way to her: let them come, to be shot as they do. (Back
                    // at them at once, she landed among them again: 100% to 31% in 12 s, one shot fired.)
                    if (guardFights.Count > 0 && waits < 6 && Guards(found, PlainBossTactic.Coming).Count > 0)
                    {
                        waits++;
                        // Only while they do come: the nearest of them no nearer in half a second, and the wait is over.
                        // (Run 2786: 8 s stood still for Storm Casters and Oblivion Knights who kept their places.)
                        double Nearest() => Guards(found, PlainBossTactic.Coming).Select(g => _player.Player().Position.DistanceTo(g.Position)).DefaultIfEmpty(double.MaxValue).Min();
                        var nearest = Nearest();
                        for (var i = 1; i <= 40 && Guards(found).Count == 0; i++)
                        {
                            await _clock.UntilAsync(() => Guards(found).Count > 0, TimeSpan.FromMilliseconds(50), "BossRounds.LetThemCome", cancellationToken).ConfigureAwait(false);
                            if (i % 10 != 0)
                                continue;
                            var now = Nearest();
                            if (now > nearest - 1)
                            {
                                waits = 6;
                                break;
                            }

                            nearest = now;
                        }

                        if (Guards(found).Count > 0)
                            continue;
                    }

                    // (Nor any nearer once his guards are in reach: they come to her, she never hops in among them.)
                    await _steps.PullAsync(Walks.To(_walker, _grid.GridHere(), found.Position, 20, fight: true, until: () => _reader.ReadMonsters().FirstOrDefault(IsBoss) is { } b && (_player.Player().Position.DistanceTo(b.Position) <= 20 || Guards(b).Count > 0), what: name), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (found.LifePercent == 0)
                    break;
                // Immune to every skill she has (Nightmare's Countess, fire enchanted and magic resistant, hit with the
                // staff among her pack until she died): her mercenary's, when her build leaves them to him and he lives; else
                // left for another game, whose roll of her modifiers may differ.
                if (_monsters.IsImmune(_player.Player(), found))
                {
                    if (_byMercenary?.CanFight(_player.Player()) == true && await _byMercenary.FightAsync(IsBoss, name, cancellationToken).ConfigureAwait(false))
                        continue;
                    Log($"{name} resists every skill she has (mods [{string.Join(", ", found.Mods)}]): left for another game.");
                    _proof.Proof($"{name} immune", true);
                    return;
                }

                await _steps.PullAsync(Fights.With(_monsterFight, found.Id, seconds: 120), cancellationToken).ConfigureAwait(false);
            }
            else if (lastSeen is { } spot)
            {
                await _steps.PullAsync(Walks.To(_walker, _grid.GridHere(), spot, 10, fight: true, until: () => _reader.ReadMonsters().Any(IsBoss), what: $"where {name} was last seen"), cancellationToken).ConfigureAwait(false);
                if (!_reader.ReadMonsters().Any(IsBoss))
                    break;
            }
            else
            {
                break;
            }
        }

        // Never seen, he is not known to be dead: the caller looks for him elsewhere, or tries again.
        if (lastSeen is null)
        {
            Log($"{name} was not seen.");
            return;
        }

        killed.Value = _reader.ReadMonsters().FirstOrDefault(IsBoss) is not { } alive || alive.LifePercent == 0 && _player.Player().Position.DistanceTo(alive.Position) <= 25;
    }
}
