using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the first of WalkToCore's chores, moved verbatim with its comments: the monsters
// coming at her along the way ahead, fought first (the River of Flame fix), then the fight on the way (travelling, only
// what is worth its experience unless she is hemmed in or hurt). Both stay one errand under the one Slow line ("looking
// for a fight on the way") they shared.
// Stage 69 (step 11): the ILegacyWalk seam is retired: the monsters coming at her are the ThreatTracker's, immune and worth
// their experience the MonsterQueries', given up and hopeless the TargetBlacklist's, the travel flag the IWalkState's, the
// teleport's rule the walker's TeleportTravel, the ranges ThreatTracker's constants and the fight the INearbyFight's (the
// AreaClearer, through Lazy: it walks): the same calls in the same order.

/// <summary>The fight on the way: what comes at her along the way ahead first, then what is near.</summary>
public sealed class OncomingThreatInterjection : IInterjectionSteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly ThreatTracker _threats;
    private readonly TargetBlacklist _blacklist;
    private readonly IWalkState _walk;
    private readonly Lazy<INearbyFight> _fight;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly FightLeave? _leave;

    /// <summary>Fights through <paramref name="fight"/>.</summary>
    /// <param name="player">Her, read afresh.</param>
    /// <param name="monsters">The enemies near her, immune or worth their experience.</param>
    /// <param name="threats">The monsters coming at her along the way.</param>
    /// <param name="blacklist">The monsters given up on, and those beyond her.</param>
    /// <param name="walk">Whether she travels.</param>
    /// <param name="fight">The fight on the way.</param>
    /// <param name="clock">The Slow line's time.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="leave">Where the fight under way is told to end once she can hop on (null: each fight runs its course).</param>
    public OncomingThreatInterjection(HeartbeatPlayer player, MonsterQueries monsters, ThreatTracker threats, TargetBlacklist blacklist, IWalkState walk,
        Lazy<INearbyFight> fight, IGameClock clock, ILogger<OncomingThreatInterjection>? logger = null, FightLeave? leave = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(threats);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _threats, _blacklist, _walk, _fight, _time) = (player, threats, blacklist, walk, fight, clock.Time);
        _monsters = monsters;
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _leave = leave;
    }

    /// <inheritdoc/>
    public int Priority => 100;

    /// <summary>
    /// Which monsters are worth stopping for (null: those worth their experience, and all of them when four hem her in).
    /// With it, what is no danger to her is passed by on her way to something, and fought when it is, or when it blocks her.
    /// </summary>
    public Engagement? Engagement { get; init; }

    /// <summary>Always: the walk runs the interjections only when fighting and not travelling by teleport.</summary>
    public bool Wants(InterjectionContext context) => true;

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 62: the fights awaited.)</remarks>
    /// <inheritdoc/>
    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Run(context), cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public Routine Run(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // (No words: each fight tells the panel itself, "fighting the Flayer".)
        return cancellationToken => RunCore(context, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> RunCore(InterjectionContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new RoutineMark("");
        var walker = context.Walker;
        var session = context.Session;
        // Travelling: only monsters worth their experience, unless a crowd hems the character in or the way is
        // blocked (then everything close).
        var me = _player.Player();
        // (Or being hurt: what is run past still shoots from behind, the skeleton mages of the Jail.)
        // (Or hit on the way, by whatever it was: one passed over as too low to be worth it hits back all the same.)
        // (By what they are to her, with an Engagement: a blow or four about her is no reason to stop for what costs her a
        // twentieth of her life on the way by.)
        var passing = Engagement is { Purpose: not FieldPurpose.Monsters };
        var worth = passing ? Engagement!.Choosing(_player.Player, ThreatTracker.FightRange, _time) : static _ => true;
        var hemmed = session.Failures > 0 || (!passing && (_monsters.Enemies(me.Position, 5).Count() >= 4 || me.LifePercent < 75 || walker.HitWhileWalking));
        if (walker.HitWhileWalking && !passing)
            NavigationLog.Line(_logger, $"Hit while walking (life {me.LifePercent}%): fighting back.");
        walker.HitWhileWalking = false;
        // (Fought for want of the mana to hop, what is on the way is left as soon as there is mana again: the one under way
        // ends (FightLeave), no next one begins. In the Plains of Despair a potion filled her mana in 3 s, and she fought on for 8 more until she died.)
        bool HopsAgain() => _walk.Travelling && walker.TeleportTravel(_player.Player());
        using var left = _walk.Travelling ? _leave?.When(HopsAgain) : null;
        using (new SlowTimer(_time, _logger, "looking for a fight on the way"))
        {
            // Monsters coming at her from where she is going: fought first and at once, whatever their
            // level, and from further (25), before they reach her (walked or teleported past, they met her
            // head on: a pack of World Killers in the River of Flame).
            var oncoming = _threats.Oncoming(me.Position, session.Target, session.LastPath)
                .Where(m => worth(m) && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m)).Select(m => m.Id).ToHashSet();
            if (oncoming.Count > 0)
            {
                NavigationLog.Line(_logger, $"{oncoming.Count} coming at her along the way ahead: fighting them first.");
                await foreach (var mark in NearbyFights.Within(_fight.Value, ThreatTracker.OncomingRange, m => oncoming.Contains(m.Id) && worth(m) && !HopsAgain())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                me = _player.Player();
            }

            if (passing && !hemmed)
                await foreach (var mark in NearbyFights.Within(_fight.Value, ThreatTracker.FightRange, m => worth(m) && !HopsAgain())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            else if (!_walk.Travelling || hemmed)
                await foreach (var mark in NearbyFights.Within(_fight.Value, _walk.Travelling && me.LifePercent >= 75 ? 8 : ThreatTracker.FightRange, _walk.Travelling ? _ => !HopsAgain() : null)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            else if (!walker.TeleportTravel(me))
                await foreach (var mark in NearbyFights.Within(_fight.Value, ThreatTracker.FightRange, m => _monsters.GivesExperience(me, m) && !HopsAgain())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
        }
    }
}
