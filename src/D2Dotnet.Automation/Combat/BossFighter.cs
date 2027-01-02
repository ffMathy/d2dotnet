using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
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

/// <summary>A boss to fight: how it is told from the others, its name, and them as read when the fight began.</summary>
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

    /// <summary>Them, as read when the fight began.</summary>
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

    /// <summary>True when this tactic fits the boss and where the character is.</summary>
    bool CanUse(BossContext context);

    /// <summary>Fights the boss until it is dead; false when it is still alive (or never seen).</summary>
    Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default);
}

/// <summary>A boss fought until dead, by the first of its tactics that can be used.</summary>
public sealed class BossFighter : IBossFight
{
    private readonly HeartbeatPlayer _player;
    private readonly IBuffStrategy? _buffs;
    private readonly ISummonStrategy? _summons;

    /// <summary>A boss fighter asking <paramref name="tactics"/>, highest priority first.</summary>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="tactics">The tactics.</param>
    /// <param name="buffs">Their buffs, put on before the boss (stage 43; none: nothing cast first).</param>
    /// <param name="summons">Their summons, cast before the boss (stage 43; none: nothing cast first).</param>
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
    /// 0.9 s"), so back to where it was last seen, and again; in an act boss's level with their own town portal standing.
    /// False when it is still alive (or never seen).
    /// </summary>
    // (Their buffs first, then the tactic's fight nested.)
    public async Task<bool> FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => FightCoreAsync(isBoss, name, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<bool> FightCoreAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken)
    {
        // (Stage 43: their buffs and summons up before the boss, section 6.5's BeforeBoss.)
        await Steps.MarkAsync($"ready for {name}", cancellationToken).ConfigureAwait(false);
        // Not without their mercenary, when they can be brought back: to town first, and back to the boss after.
        // (Not while a pack stands about, whom they would come back to alone at the portal's mouth: the guards are fought first, and it is asked again once they are done
        // (BossRounds). Fetched for Hephasto with eight Urdars about, Kessra's was dead 7 s after they came: 42,180 gold; run4485 02:51:19-02:51:48, 30 December 2026.)
        if (!_player.Player().Area.IsTown() && !PackAbout(isBoss) && Mercenary?.BringBackBeforeBoss() is { } why)
            throw new NeedTownException($"{why}; {name} is next") { Errand = true };
        // (Back through the portal to a boss who waited there, or struck already: the fight's own rules at once, which step out of what strikes
        // first and put on the armour and the golem as they go. Readied before Diablo, half a second into the lightning, Osmund died twice;
        // run3927 15:56:51 and run3928 16:09:49, 23 December 2026.)
        var atOnce = AtOnce?.Invoke() == true;
        if (_buffs is not null && !atOnce)
            await _buffs.KeepUpAsync(BuffMoment.BeforeBoss, cancellationToken).ConfigureAwait(false);
        if (_summons is not null && !atOnce)
            await _summons.MaintainAsync(BuffMoment.BeforeBoss, cancellationToken).ConfigureAwait(false);
        var context = new BossContext(isBoss, name, _player.Player());
        if (For(context) is not { } tactic)
            return false;
        await Steps.MarkAsync($"fighting {name}", cancellationToken).ConfigureAwait(false);
        return await tactic.FightAsync(context, cancellationToken).ConfigureAwait(false);
    }

    // How many about, and how near, are a pack that the mercenary is not fetched into: what stands within sight of the way back.
    private const int APack = 3, PackWithin = 30;

    // Whether a pack beside the boss stands about.
    internal bool PackAbout(Func<Monster, bool> isBoss) => Monsters?.Enemies(_player.Player().Position, PackWithin).Count(m => !isBoss(m)) >= APack;

    /// <summary>The monsters about, for whether the mercenary is fetched before the guards are fought or after (null: before).</summary>
    public MonsterQueries? Monsters { get; init; }

    /// <summary>The step scope its checkpoints are told in; the one from dependency injection shares the panel's tree.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>Their mercenary, brought back from town before a boss when they are dead (none: fought without asking).</summary>
    public D2Dotnet.Automation.Town.MercenaryService? Mercenary { get; init; }

    /// <summary>
    /// Whether the fight begins without getting ready first: the character is being struck, or has just come back through their portal to a boss
    /// already met (none: always ready first).
    /// </summary>
    public Func<bool>? AtOnce { get; init; }

    private StepScope? _steps;
}

/// <summary>Every boss: found, walked up to, fought until dead (Boss.Fight).</summary>
public sealed class PlainBossTactic : IBossTactic
{
    /// <summary>The monsters the fights gave up on: none of them is fought as a guard while given up (null: none known).</summary>
    public TargetBlacklist? Blacklist { get => _rounds.Blacklist; init => _rounds.Blacklist = value; }

    /// <summary>Whether the guards about the character can be led out of the sight of a boss that blows up the dead (<see cref="AwayFromTheCorpseBlower.CanLead"/>): then they are fought before it (null: never).</summary>
    public Func<MainPlayer, Maps.MapGrid, bool>? LeadsGuardsOff { get => _rounds.LeadsGuardsOff; init => _rounds.LeadsGuardsOff = value; }

    /// <summary>Whether a guard is beyond what the character can kill in good time (<see cref="IThreatAssessment.IsBeyond"/>): not cleared away before the boss (null: none is).</summary>
    public Func<MainPlayer, Monster, bool>? HardlyHurt { get => _rounds.HardlyHurt; init => _rounds.HardlyHurt = value; }

    /// <summary>Whether the boss is as good as immune by what this game rolled for it (<see cref="IThreatAssessment.IsBeyondThisGame"/>): left for another game's roll (null: never).</summary>
    public Func<MainPlayer, Monster, bool>? BeyondThisGame { get => _rounds.BeyondThisGame; init => _rounds.BeyondThisGame = value; }

    /// <summary>A boss nothing else of the character's hurts, killed with the blasts of the dead (null: left to the mercenary or another game).</summary>
    public BlastBossFight? ByTheDead { get => _rounds.ByTheDead; init => _rounds.ByTheDead = value; }

    /// <summary>Why the character goes to town for a mercenary lost to the boss's guards (<c>MercenaryService.BringBackBeforeBoss</c>); null: never.</summary>
    public Func<string?>? BringBack { get => _rounds.BringBack; init => _rounds.BringBack = value; }

    /// <summary>
    /// Where a character who fights from afar can shoot the boss from, a hop away and clear of its pack (<see cref="RaiserReach.Landing(MainPlayer, Monster, Maps.MapGrid)"/>):
    /// hopped to instead of walking up to the boss. Null, or null for it: walked up to.
    /// </summary>
    public Func<MainPlayer, Monster, Point?>? ShotSpot { get => _rounds.ShotSpot; init => _rounds.ShotSpot = value; }

    /// <summary>What the hop to <see cref="ShotSpot"/> is made with (null: none is made).</summary>
    public IMovement? Movement { get => _rounds.Movement; init => _rounds.Movement = value; }

    /// <summary>Leads the boss's guards off it when they leave no <see cref="ShotSpot"/> (null: the character walks up to the boss then).</summary>
    public LeadOff? Lead { get => _rounds.Lead; init => _rounds.Lead = value; }

    /// <summary>
    /// Fetches healing potions from town and comes back, when too few are left and the character is clear of the monsters: asked of a boss still farther off than a
    /// fight; true when the trip was made (null: none is).
    /// </summary>
    public Func<CancellationToken, Task<bool>>? Restock { get => _rounds.Restock; init => _rounds.Restock = value; }

    private readonly BossRounds _rounds;

    /// <summary>The plain fight of a boss.</summary>
    /// <param name="reader">The boss's reads.</param>
    /// <param name="monsters">Whether it is immune to every skill the character has.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="bus">The commands' bus: the fight of one monster (FightMonster) and the walk (WalkTo).</param>
    /// <param name="proof">The pictures in the trail.</param>
    /// <param name="clock">The wait for the guards to come to them.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="byMercenary">A boss the character cannot hurt left to their mercenary; none: left for another game.</param>
    public PlainBossTactic(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, Wolverine.IMessageBus bus,
        ProofTrail proof, IGameClock clock, ILogger? logger = null, MercenaryBossFight? byMercenary = null) =>
        _rounds = new BossRounds(reader, monsters, player, grid, bus, proof, clock, logger, byMercenary);

    /// <summary>How near a boss's guards are fought, and how near they count as on their way to them.</summary>
    public const int InReach = 30, Coming = 45;

    /// <summary>
    /// The guards to fight before <paramref name="boss"/>: the monsters <paramref name="within"/> so far of them at <paramref name="me"/> (not the
    /// ones <paramref name="leftOut"/>) while there are three or more; none when fewer.
    /// </summary>
    /// <param name="me">Where the character stands.</param>
    /// <param name="boss">The boss.</param>
    /// <param name="monsters">The monsters about.</param>
    /// <param name="leftOut">True for one not to be fought (immune, given up on).</param>
    /// <param name="within">How near them they count.</param>
    public static IReadOnlyList<Monster> GuardsToFight(Point me, Monster boss, IEnumerable<Monster> monsters, Func<Monster, bool> leftOut, int within = InReach)
    {
        ArgumentNullException.ThrowIfNull(boss);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(leftOut);
        var guards = monsters.Where(m => m.IsEnemy && m.Id != boss.Id && m.Position.DistanceTo(me) <= within && !leftOut(m)).ToList();
        return guards.Count >= 3 ? guards : [];
    }

    /// <summary>Which of those <paramref name="about"/> a boss that cannot be shot is fought first: the nearest in sight of <paramref name="me"/>, else the nearest.</summary>
    // (The nearest alone, a Venom Lord behind the wall the character had taken cover by: left at once for one in sight, then the Infector of Souls again, and the same Venom Lord
    // again, ten times a second for four seconds, not a shot; run4513 12:32:47-51, 30 December 2026.)
    internal static Monster? FirstOfThoseAbout(Point me, Maps.MapGrid grid, IEnumerable<Monster> about) =>
        about.OrderBy(m => !grid.IsLineClear(me, m.Position, RangedPositioning.MissileHalfWidth)).ThenBy(m => m.Position.DistanceTo(me)).FirstOrDefault();

    /// <inheritdoc/>
    public int Priority => 0;

    /// <inheritdoc/>
    public bool CanUse(BossContext context) => true;

    /// <inheritdoc/>
    public Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default) =>
        _rounds.FightAsync(context, whenFound: null, cancellationToken);
}

/// <summary>
/// A boss in an act boss's level (Duriel's, the Council's...): the plain fight, with a town portal opened where the boss is
/// first seen, out of its reach, to walk into when life runs low and come back with the boss still hurt.
/// </summary>
public sealed class PortalFirstBossTactic : IBossTactic
{
    /// <summary>The monsters the fights gave up on: none of them is fought as a guard while given up (null: none known).</summary>
    public TargetBlacklist? Blacklist { get => _rounds.Blacklist; init => _rounds.Blacklist = value; }

    /// <summary>Whether the guards about the character can be led out of the sight of a boss that blows up the dead (<see cref="AwayFromTheCorpseBlower.CanLead"/>): then they are fought before it (null: never).</summary>
    public Func<MainPlayer, Maps.MapGrid, bool>? LeadsGuardsOff { get => _rounds.LeadsGuardsOff; init => _rounds.LeadsGuardsOff = value; }

    /// <summary>Whether a guard is beyond what the character can kill in good time (<see cref="IThreatAssessment.IsBeyond"/>): not cleared away before the boss (null: none is).</summary>
    public Func<MainPlayer, Monster, bool>? HardlyHurt { get => _rounds.HardlyHurt; init => _rounds.HardlyHurt = value; }

    /// <summary>Whether the boss is as good as immune by what this game rolled for it (<see cref="IThreatAssessment.IsBeyondThisGame"/>): left for another game's roll (null: never).</summary>
    public Func<MainPlayer, Monster, bool>? BeyondThisGame { get => _rounds.BeyondThisGame; init => _rounds.BeyondThisGame = value; }

    /// <summary>A boss nothing else of the character's hurts, killed with the blasts of the dead (null: left to the mercenary or another game).</summary>
    public BlastBossFight? ByTheDead { get => _rounds.ByTheDead; init => _rounds.ByTheDead = value; }

    /// <summary>Why the character goes to town for a mercenary lost to the boss's guards (<c>MercenaryService.BringBackBeforeBoss</c>); null: never.</summary>
    public Func<string?>? BringBack { get => _rounds.BringBack; init => _rounds.BringBack = value; }

    /// <summary>
    /// Where a character who fights from afar can shoot the boss from, a hop away and clear of its pack (<see cref="RaiserReach.Landing(MainPlayer, Monster, Maps.MapGrid)"/>):
    /// hopped to instead of walking up to the boss. Null, or null for it: walked up to.
    /// </summary>
    public Func<MainPlayer, Monster, Point?>? ShotSpot { get => _rounds.ShotSpot; init => _rounds.ShotSpot = value; }

    /// <summary>What the hop to <see cref="ShotSpot"/> is made with (null: none is made).</summary>
    public IMovement? Movement { get => _rounds.Movement; init => _rounds.Movement = value; }

    /// <summary>Leads the boss's guards off it when they leave no <see cref="ShotSpot"/> (null: the character walks up to the boss then).</summary>
    public LeadOff? Lead { get => _rounds.Lead; init => _rounds.Lead = value; }

    /// <summary>
    /// Fetches healing potions from town and comes back, when too few are left and the character is clear of the monsters: asked of a boss still farther off than a
    /// fight; true when the trip was made (null: none is).
    /// </summary>
    public Func<CancellationToken, Task<bool>>? Restock { get => _rounds.Restock; init => _rounds.Restock = value; }

    /// <summary>
    /// Told where a portal stands for a boss, and when the boss is dead: with it any boss is fought so, whichever level they are in, but for the Ancients, whom a portal turns to stone (null: only in the levels given).
    /// </summary>
    public Town.PortalTracker? Tracker { get; init; }

    private readonly BossRounds _rounds;
    private readonly ITownPortalHere _portals;
    private readonly IReadOnlySet<AreaId> _hitAndRun;
    private readonly ILogger _logger;

    /// <summary>The fight of a boss with a way out left standing first.</summary>
    /// <param name="reader">The boss's reads.</param>
    /// <param name="monsters">Whether it is immune to every skill the character has.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="bus">The commands' bus: the fight of one monster (FightMonster) and the walk (WalkTo).</param>
    /// <param name="proof">The pictures in the trail.</param>
    /// <param name="portals">The town portal opened and left standing.</param>
    /// <param name="hitAndRunAreas">The act bosses' levels (the bot's HitAndRun).</param>
    /// <param name="clock">The wait for the guards to come to them.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="byMercenary">A boss the character cannot hurt left to their mercenary; none: left for another game.</param>
    public PortalFirstBossTactic(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, Wolverine.IMessageBus bus,
        ProofTrail proof,
        ITownPortalHere portals, IReadOnlySet<AreaId> hitAndRunAreas, IGameClock clock, ILogger? logger = null, MercenaryBossFight? byMercenary = null)
    {
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(hitAndRunAreas);
        _rounds = new BossRounds(reader, monsters, player, grid, bus, proof, clock, logger, byMercenary);
        (_portals, _hitAndRun) = (portals, hitAndRunAreas);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 10;

    /// <inheritdoc/>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return !Survival.RetreatOptions.PortalUndoesFight(context.Player.Area)
            && (Tracker is not null && !context.Player.Area.IsTown() || _hitAndRun.Contains(context.Player.Area));
    }

    /// <inheritdoc/>
    // (Stage 63: the portal opened where the boss is first seen is awaited, as the town portal is asynchronous.)
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var dead = await _rounds.FightAsync(context, whenFound: async token =>
        {
            // In an act boss's level: a way out left standing first (as for Duriel and the High Council), to
            // walk into when life runs low and come back with the boss still hurt; opened here, where the boss
            // is first seen, out of their reach (one cast beside Mephisto had them die on the way to it).
            if (await _portals.OpenPortalHereAsync(token).ConfigureAwait(false))
            {
                Tracker?.StandsForABoss(context.Player.Area);
                CombatLog.Line(_logger, $"A town portal standing for the fight with {context.Name}.");
            }
        }, cancellationToken).ConfigureAwait(false);
        if (dead)
            Tracker?.StandsForABoss(null);
        return dead;
    }
}

// Boss.Fight's loop (Quests.cs), moved verbatim with its comments: the two tactics share it, the portal's tactic with its
// opening where the boss is first seen.
internal sealed class BossRounds
{
    // How near a guard left unhurt has to come to be fought again: at their side, where the walls no longer stand between.
    // How many guard fights before it is judged whether they are thinning: enough for a breeder or two to fall.
    private const int GuardsJudgedEvery = 6;

    private const int UnhurtCloseIn = 10;

    // The monsters the fight gave up on (null: none known): not fought again as guards while given up. (Each guard that
    // gave "no shot", a crowd between, was sent for again at once, up to eight times: Devilkin 514 seven times in a second
    // at the Countess, run3665 21:27:29, a picture asked each time.)
    internal TargetBlacklist? Blacklist { get; set; }

    internal Func<MainPlayer, Monster, bool>? HardlyHurt { get; set; }

    internal Func<MainPlayer, Maps.MapGrid, bool>? LeadsGuardsOff { get; set; }

    // As good as immune by what this game rolled for it (IThreatAssessment.IsBeyondThisGame): left for another game's roll, as one immune is.
    internal Func<MainPlayer, Monster, bool>? BeyondThisGame { get; set; }

    internal BlastBossFight? ByTheDead { get; set; }

    internal Func<string?>? BringBack { get; set; }

    internal Func<MainPlayer, Monster, Point?>? ShotSpot { get; set; }

    internal IMovement? Movement { get; set; }

    internal LeadOff? Lead { get; set; }

    internal Func<CancellationToken, Task<bool>>? Restock { get; set; }

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly Wolverine.IMessageBus _bus;
    private readonly ProofTrail _proof;
    private readonly ILogger _logger;
    private readonly SummonersFirstSelector _selector;
    private readonly IGameClock _clock;
    private readonly MercenaryBossFight? _byMercenary;

    // The checkpoints: inside the bot's run they are that run's (StepScope's frame is the flow's).
    private readonly StepScope _steps = new();

    public BossRounds(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, Wolverine.IMessageBus bus,
        ProofTrail proof, IGameClock clock, ILogger? logger, MercenaryBossFight? byMercenary)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(proof);
        (_reader, _monsters, _player, _grid, _bus, _proof) = (reader, monsters, player, grid, bus, proof);
        ArgumentNullException.ThrowIfNull(clock);
        (_clock, _byMercenary) = (clock, byMercenary);
        _selector = new SummonersFirstSelector(monsters);
        _logger = logger ?? NullLogger.Instance;
    }

    private void Log(string line) => CombatLog.Line(_logger, line);

    // A round at the boss shorter than this did nothing but find no shot; and the most fights with those in the way for it.
    private static readonly TimeSpan NoShotRound = TimeSpan.FromSeconds(1);
    private const int MostCrowdFights = 30;

    // How often one fight with a boss has its guards led off, and how near it the character comes back from it.
    private const int MostLeads = 6, FromTheBoss = 18;

    // The hops past those the character cannot hurt that one fight with a boss takes.
    private const int MostSideHops = 12;

    public async Task<bool> FightAsync(BossContext context, Func<CancellationToken, Task>? whenFound, CancellationToken cancellationToken)
    {
        var name = context.Name;
        var guardFights = new Dictionary<UnitId, int>();
        // Guards a fight left unhurt (no shot: a Ghost in the wall, one round a corner): not chosen again while they keep
        // off them. (Run 2915, the Countess: the same Ghost fought seven times, "round the wall" and "no shot" each time,
        // 0.3 to 3.5 s a go, and 86 s before the Countess themselves.)
        var unhurt = new HashSet<UnitId>();
        // When the guards were begun on, and the fights that left one unhurt: told once they are done, so a slow start on
        // a boss shows whether it was guards the character could not shoot. (Since 61b4c2d no Countess guard was fought unhurt twice,
        // but their guards still took 9 to 61 s a run, 32 s of it in 21 fights with no shot, run2943 19:43-20:19.)
        DateTimeOffset? guardsBegan = null;
        var (unhurtFights, unhurtTime) = (0, TimeSpan.Zero);
        bool IsBoss(Monster m) => context.IsBoss(m);
        // (None for one who makes them themselves, Blood Raven with their zombies: themselves first, or there is no end to them. Nor
        // does the walk up to them stop for them: it ended at once, round after round, and the fight with it, no shot fired.)
        // Guards who breed more of themselves, and fewer of them none the wiser for their fights: no end to them, so themselves.
        // (Run 3552, Hephasto in Hell: cold-immune Grotesques birthing Wyrms, 49 met and 17 killed in 60 s, driven out six
        // times while still on the guards, Hephasto hardly hit.) Judged on what the fights did, never ahead of them.
        // (Nor for more of them than when the character began, when most of those met fell: at the Hellforge 37 of 44 had for 2 % of a life, the rest of the level walking in,
        // and among the eleven left the character went for Hephasto: 81 % to 45 % in 2 s, the mercenary dead, out of the game; run4388 23:01:32-23:02:12, 28 December 2026.)
        var (guardsAtStart, endless) = (0, false);
        var met = new HashSet<UnitId>();
        IReadOnlyList<Monster> Guards(Monster boss, int within = PlainBossTactic.InReach)
        {
            // (Nor for one who blows corpses up: each guard killed is one more blast for them, and Nihlathak has some 13,000 life in Hell, less than two
            // of their guards. Twelve seconds on guards, Nihlathak not hurt, out at 42 %; run4255 13:24:04, 27 December 2026.)
            // (Those who have followed the character out of its sight are fought there: no body of theirs is in its reach.)
            // (Nor are they passed by while they can be led off: round fourteen of them to a corner 19 from Nihlathak, all seventeen about then across the only way back, one killed and home at 49 %;
            // run4672 12:13:16-12:13:24, 2 January 2027.)
            var me = _player.Player();
            if (endless || _monsters.BlowsUpCorpses(boss) > 0 && boss.Position.DistanceTo(me.Position) < AwayFromTheCorpseBlower.Aware && LeadsGuardsOff?.Invoke(me, _grid.GridHere()) != true)
                return [];
            // (Nor for one only the blasts of the dead hurt: that fight takes the guards itself, and keeps their corpses for the boss.)
            if (_monsters.IsImmuneAnywhere(me, boss) && ByTheDead?.CanFight(me, boss) == true && ByTheDead.HasDead(me, boss))
                return [];
            var guards = PlainBossTactic.GuardsToFight(me.Position, boss, _reader.ReadMonsters(), m => _monsters.IsImmune(me, m) || _monsters.IsCopy(m) || HardlyHurt?.Invoke(me, m) == true || Blacklist?.GivenUp(m.Id) == true || guardFights!.GetValueOrDefault(m.Id) >= 8
                || (unhurt.Contains(m.Id) && m.Position.DistanceTo(me.Position) > UnhurtCloseIn), within);
            return guards.Count > 0 && _monsters.IsSummoner(boss) ? [] : guards;
        }
        int Fallen() => met.Count - _reader.ReadMonsters().Count(m => m.IsEnemy && m.GetStat(StatId.Life) > 0 && met.Contains(m.Id));
        Point? lastSeen = null;
        UnitId? lastId = null;
        var waits = 0;
        var crowdFights = 0;
        // (Not looked for again once a hop to one did not go: walked then.)
        var hops = Movement is not null && ShotSpot is not null;
        var (sideHops, leads) = (0, 0);
        // (Rounds that take life off the boss are never the last: a hop out of the pack ends one, and Lord De Seis was left at 67 % of theirs, their
        // seal open, for the next seal's boss with no healing potion left, out of the game 8 s on; run4028 21:59:10, 24 December 2026.)
        var lowest = 100;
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
                (lastSeen, lastId) = (found.Position, found.Id);
                // Their guards first, the nearest to them, while three or more of them are about. (Izual was shot at past
                // twelve of them, who stopped the bolts and closed in: no hurt done to them in 36 s, and out at 29%.)
                if (Guards(found) is { Count: > 0 } guards && _selector.Next(_player.Player(), _grid.GridHere(), guards) is { } guard)
                {
                    met.UnionWith(guards.Select(g => g.Id));
                    if (guardFights.Count == 0)
                    {
                        Log($"{name} has guards about: those first.");
                        guardsBegan = _clock.Time.GetUtcNow();
                        guardsAtStart = guards.Count;
                    }
                    else if (guardFights.Values.Sum() % GuardsJudgedEvery == 0 && guards.Count >= guardsAtStart && guards.Any(_monsters.IsSummoner)
                        && 2 * Fallen() < met.Count)
                    {
                        endless = true;
                        Log($"{name}'s guards keep coming ({guardsAtStart} when the character began, {guards.Count} after {guardFights.Values.Sum()} fights, {Fallen()} of {met.Count} met fallen, "
                            + $"{string.Join(", ", guards.Where(_monsters.IsSummoner).Select(g => g.Class.ToString()).Distinct())} making more): {name} themselves now.");
                        continue;
                    }
                    guardFights[guard.Id] = guardFights.GetValueOrDefault(guard.Id) + 1;
                    var lifeBefore = guard.LifePercent;
                    var fightBegan = _clock.Time.GetUtcNow();
                    await _bus.InvokeAsync(new Combat.FightMonster(guard.Id, Seconds: 12), cancellationToken).ConfigureAwait(false);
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
                    // (Asked again once the guards are done, not only before the fight: the mercenary fell to Mephisto's guards, the
                    // portal standing, and the character fought Mephisto alone, 383 life and three rejuvenations for a quarter of
                    // theirs; with the mercenary back it was 98 life for the rest, run3869 19:28:27-19:29:54, 22 December 2026.)
                    if (BringBack?.Invoke() is { } why)
                        throw new NeedTownException($"{why}; {name} is next") { Errand = true };
                    // (And the way out where the character is now: opened before the guards it was 40 steps off as Hephasto struck, too far on foot; run4388 23:02:12, 28 December 2026.)
                    if (whenFound is not null)
                        await whenFound(cancellationToken).ConfigureAwait(false);
                }

                if (_player.Player().Position.DistanceTo(found.Position) > 25)
                {
                    // (The guards' fights may have taken the potions the boss was begun with.)
                    if (Restock is not null && await Restock(cancellationToken).ConfigureAwait(false))
                        continue;

                    // Hopped out of their guards, and they on their way to them: let them come, to be shot as they do. (Back
                    // at them at once, the character landed among them again: 100% to 31% in 12 s, one shot fired.)
                    // (Only with no spot clear of them to shoot the boss from: with one, the character stood 1.0, 2.0 and 3.1 s before Andariel for guards
                    // who did not come, and hopped to it after all; run4193 23:14:54, 23:17:43 and 23:19:23, 26 December 2026.)
                    if (guardFights.Count > 0 && waits < 6 && !(hops && ShotSpot!(_player.Player(), found) is not null) && Guards(found, PlainBossTactic.Coming).Count > 0)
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

                    // One who fights from afar hops to where the boss can be shot from, clear of its pack, not up to the boss itself.
                    // (Lord De Seis 36 off, nine Doom Knights no fire hurts beside them: teleported onto the spot they stood on, the mercenary dead 2 s
                    // later and the character at 36 % after two casts, which had taken a quarter of the boss's life; run4031 22:14:32-38,
                    // 24 December 2026.)
                    // (With guards the character can hurt too: none is in reach here, and walked up to the boss the last hop went in among them. Lord De
                    // Seis' Doom Knights, 98 % to dead two seconds after it; run4034 22:46:20, 24 December 2026. They are fought first from the spot.)
                    if (hops && ShotSpot!(_player.Player(), found) is { } spotForIt)
                    {
                        await _steps.MarkAsync($"hopping to where the character can shoot {name}, clear of the others", cancellationToken).ConfigureAwait(false);
                        hops = await Movement!.MoveAsync(new MoveRequest(spotForIt) { CastTo = spotForIt, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) == MobilityKind.Blink;
                        if (hops)
                            Log($"Hopped to {spotForIt} for a shot at {name}, clear of the others: {spotForIt.DistanceTo(found.Position):F0} from it.");
                        continue;
                    }

                    // No such spot for its guards: they are led off it until there is one, not walked in among. (Out of Lord De Seis's pack, 25 from the nearest,
                    // the walk up to them hopped back 19 from them among four Doom Knights, 100 % to 42 % two seconds later; run4052 02:23:52-54, 25 December 2026.)
                    if (hops && Lead is not null && leads < MostLeads
                        && _monsters.Enemies(found.Position, ThreatTracker.OncomingRange).Count(m => m.Id != found.Id) >= OutOfThePack.PackByBoss && Lead.Can())
                    {
                        leads++;
                        if (await Lead.OffAsync(found.Position, $"spot where {name} stands", OutOfThePack.PackByBoss, cancellationToken,
                                () => _reader.ReadMonsters().FirstOrDefault(IsBoss) is { } there && ShotSpot!(_player.Player(), there) is not null, FromTheBoss).ConfigureAwait(false))
                        {
                            round = Math.Max(0, round - 1); // (not one of the boss's rounds)
                            continue;
                        }

                        leads = MostLeads; // (they do not come after: walked up to)
                    }

                    // (Nor any nearer once their guards are in reach: they come to them, the character never hops in among them.)
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), found.Position, 20, Fight: true, Until: () => _reader.ReadMonsters().FirstOrDefault(IsBoss) is { } b && (_player.Player().Position.DistanceTo(b.Position) <= 20 || Guards(b).Count > 0
                        || hops && ShotSpot!(_player.Player(), b) is not null), What: name), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (found.LifePercent == 0)
                    break;
                // Immune to every skill the character has (Nightmare's Countess, fire enchanted and magic resistant, hit with the
                // staff among their pack until the character died): their mercenary's, when their build leaves them to them and they live; else
                // left for another game, whose roll of their modifiers may differ.
                if (_monsters.IsImmuneAnywhere(_player.Player(), found) || BeyondThisGame?.Invoke(_player.Player(), found) == true)
                {
                    // With the dead about it, where the character has the skill: it needs nobody else and no other game.
                    var withTheDead = ByTheDead?.CanFight(_player.Player(), found) == true;
                    if (withTheDead && await ByTheDead!.FightAsync(IsBoss, name, cancellationToken).ConfigureAwait(false))
                        continue;
                    var mercenaryAtIt = _byMercenary?.CanFight(_player.Player()) == true;
                    if (mercenaryAtIt && await _byMercenary!.FightAsync(IsBoss, name, cancellationToken).ConfigureAwait(false))
                        continue;
                    // Their mercenary dead of it, with life taken off the boss: not dead yet, told to the caller, who fetches them and comes back to what is left of the boss's life. (A new game was started with
                    // the Infector of Souls at 29 %, the Grand Vizier dead and three seals open, all gone with it; run4066 06:28:33, 25 December 2026.) With none to
                    // fetch, the next look at the boss ends as below.
                    var now = _reader.ReadMonsters();
                    // (Nor when the dead have run out with life taken off it: the Grand Vizier at 60 %, the two others dead, all five seals open, and a new game; run4512 11:55:51, 30 December 2026.)
                    if (now.FirstOrDefault(IsBoss)?.LifePercent is { } leftOfIt && !now.Any(m => m.IsMercenary && m.LifePercent > 0)
                        && (mercenaryAtIt && leftOfIt < found.LifePercent || withTheDead && leftOfIt < 100 && _byMercenary?.LeftToThem(_player.Player()) == true))
                    {
                        Log($"{name} is left at {leftOfIt}% life: their mercenary is fetched for the rest.");
                        return false;
                    }

                    _proof.Proof($"{name} immune", true);
                    // (A new game, not a false the caller goes on from, when only a modifier rolled for this game makes it
                    // so: the Chaos Sanctuary's seals took them back to the same boss try after try in one game; run3819 21:48,
                    // 21 December 2026. Not for one immune in every game, as the Grand Vizier of Chaos is to fire: another game
                    // would bring them back the same.)
                    if (_monsters.IsImmuneEveryGame(_player.Player(), found))
                    {
                        Log($"{name} resists every skill the character has in every game (mods [{string.Join(", ", found.Mods)}]), and their mercenary {(mercenaryAtIt ? "did not kill it" : "is not there to kill it")}.");
                        return false;
                    }

                    throw new TooDangerousException($"{name} resists every skill the character has (mods [{string.Join(", ", found.Mods)}]), their mercenary too: a new game, for other modifiers.");
                }

                var bossLife = found.LifePercent;
                var bossBegan = _clock.Time.GetUtcNow();
                await _bus.InvokeAsync(new Combat.FightMonster(found.Id, Seconds: 120), cancellationToken).ConfigureAwait(false);
                if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == found.Id)?.LifePercent is { } left && left < lowest)
                    (lowest, round) = (left, 0);
                // A round at the boss that did nothing, ended at once (no shot: a crowd between, not walked into): the nearest of
                // those about is fought first, as they come, so the way to the boss clears; not the next round at the boss at once. (Blood
                // Raven, who raises their own and so has no guards fought first: their Hungry Dead between, twelve rounds of "no
                // shot" in one second, and the quest gave the Burial Grounds up as explored, run3846 07:52:23, 22 December 2026.)
                if (_clock.Time.GetUtcNow() - bossBegan < NoShotRound && crowdFights < MostCrowdFights
                    && _reader.ReadMonsters().FirstOrDefault(m => m.Id == found.Id) is { LifePercent: > 0 } still && still.LifePercent >= bossLife)
                {
                    var me = _player.Player();
                    bool ToFight(Monster m) => m.IsEnemy && m.LifePercent > 0 && !IsBoss(m) && m.Position.DistanceTo(me.Position) <= PlainBossTactic.InReach
                                               && !_monsters.IsImmune(me, m) && Blacklist?.GivenUp(m.Id) != true && guardFights.GetValueOrDefault(m.Id) < 8;
                    var nearest = PlainBossTactic.FirstOfThoseAbout(me.Position, _grid.GridHere(), _reader.ReadMonsters().Where(ToFight));
                    if (nearest is not null)
                    {
                        crowdFights++;
                        guardFights[nearest.Id] = guardFights.GetValueOrDefault(nearest.Id) + 1;
                        Log($"No shot at {name} past those about: the {nearest.Class} first, {me.Position.DistanceTo(nearest.Position):F0} off.");
                        await _bus.InvokeAsync(new Combat.FightMonster(nearest.Id, Seconds: 12), cancellationToken).ConfigureAwait(false);
                        round = Math.Max(0, round - 1); // (not one of the boss's rounds)
                        continue;
                    }

                    // Only those the character cannot hurt between: to where the boss can be shot past them, when there is such a place within a hop.
                    // (Three Doom Knights no fire hurts before Lord De Seis, 18 off: the wait below ended at once as they were in reach, twelve
                    // rounds went by in a second, and De Seis was left at full life for the next seal; run4033 22:35:57-58, 24 December 2026.)
                    if (hops && sideHops < MostSideHops && ShotSpot!(me, still) is { } aside)
                    {
                        sideHops++;
                        await _steps.MarkAsync($"hopping to where the character can shoot {name} past the others", cancellationToken).ConfigureAwait(false);
                        hops = await Movement!.MoveAsync(new MoveRequest(aside) { CastTo = aside, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) == MobilityKind.Blink;
                        if (hops)
                        {
                            Log($"Hopped to {aside} for a shot at {name} past those the character cannot hurt: {aside.DistanceTo(still.Position):F0} from it.");
                            round = Math.Max(0, round - 1); // (not one of the boss's rounds)
                            continue;
                        }
                    }

                    // None to fight in reach yet: a moment for them to come, or for the line to the boss to clear, not the next round at once.
                    bool Between(Monster boss, IEnumerable<Monster> about) => MonsterQueries.InTheWay(me.Position, boss, about.Where(m => m.IsEnemy && m.Id != boss.Id)) is not null;
                    me = _player.Player();
                    var blocked = Between(still, _reader.ReadMonsters());
                    await _clock.UntilAsync(() =>
                        {
                            me = _player.Player();
                            var about = _reader.ReadMonsters();
                            return about.Any(ToFight) || about.FirstOrDefault(IsBoss) is not { } boss || blocked && !Between(boss, about);
                        },
                        NoShotRound, "BossRounds.CrowdComes", cancellationToken).ConfigureAwait(false);
                }
            }
            else if (lastSeen is { } spot)
            {
                // (Its body seen: nothing to go back for. After the Grand Vizier of Chaos and Lord De Seis the character led their guards off the spot once more, 8 s and
                // 2 s; run4059 04:19:18 and 04:21:42, 25 December 2026.)
                if (lastId is { } id && _reader.ReadCorpses().Any(c => c.Id == id))
                    break;
                await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), spot, 10, Fight: true, Until: () => _reader.ReadMonsters().Any(IsBoss), What: $"where {name} was last seen"), cancellationToken).ConfigureAwait(false);
                if (!_reader.ReadMonsters().Any(IsBoss))
                    break;
            }
            else
            {
                break;
            }
        }

        // Never seen, they are not known to be dead: the caller looks for them elsewhere, or tries again.
        if (lastSeen is null)
        {
            Log($"{name} was not seen.");
            return false;
        }

        return _reader.ReadMonsters().FirstOrDefault(IsBoss) is not { } alive || alive.LifePercent == 0 && _player.Player().Position.DistanceTo(alive.Position) <= 25;
    }
}
