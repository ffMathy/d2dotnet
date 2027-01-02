using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of the architecture's migration: the first of WalkToCore's chores, moved verbatim with its comments: the monsters
// coming at them along the way ahead, fought first (the River of Flame fix), then the fight on the way (travelling, only
// what is worth its experience unless the character is hemmed in or hurt). Both stay one errand under the one Slow line ("looking
// for a fight on the way") they shared.
// Stage 69 (step 11): the ILegacyWalk seam is retired: the monsters coming at them are the ThreatTracker's, immune and worth
// their experience the MonsterQueries', given up and hopeless the TargetBlacklist's, the travel flag the IWalkState's, the
// teleport's rule the walker's TeleportTravel, the ranges ThreatTracker's constants and the fight the INearbyFight's (the
// AreaClearer, through Lazy: it walks): the same calls in the same order.

/// <summary>The fight on the way: what comes at them along the way ahead first, then what is near.</summary>
public sealed class OncomingThreatInterjection : IInterjection
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly ThreatTracker _threats;
    private readonly TargetBlacklist _blacklist;
    private readonly IWalkState _walk;
    private readonly Wolverine.IMessageBus _bus;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly FightLeave? _leave;

    /// <summary>Fights by the ClearAround sent on <paramref name="bus"/>.</summary>
    /// <param name="player">Them, read afresh.</param>
    /// <param name="monsters">The enemies near them, immune or worth their experience.</param>
    /// <param name="threats">The monsters coming at them along the way.</param>
    /// <param name="blacklist">The monsters given up on, and those beyond them.</param>
    /// <param name="walk">Whether the character travels.</param>
    /// <param name="bus">The commands' bus: the fight on the way.</param>
    /// <param name="clock">The Slow line's time.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="leave">Where the fight under way is told to end once the character can hop on (null: each fight runs its course).</param>
    public OncomingThreatInterjection(HeartbeatPlayer player, MonsterQueries monsters, ThreatTracker threats, TargetBlacklist blacklist, IWalkState walk,
        Wolverine.IMessageBus bus, IGameClock clock, ILogger<OncomingThreatInterjection>? logger = null, FightLeave? leave = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(threats);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _threats, _blacklist, _walk, _bus, _time) = (player, threats, blacklist, walk, bus, clock.Time);
        _monsters = monsters;
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _leave = leave;
    }

    /// <inheritdoc/>
    public int Priority => Order;

    /// <summary>What comes after this is asked once nothing is fought here.</summary>
    internal const int Order = 100;

    /// <summary>
    /// Which monsters are worth stopping for (null: those worth their experience, and all of them when four hem them in).
    /// With it, what is no danger to them is passed by on their way to something, and fought when it is, or when it blocks them.
    /// </summary>
    public Engagement? Engagement { get; init; }

    /// <summary>
    /// The doors: while one is being opened, only what is at them (within <see cref="AtCharacter"/>, or what hit them on the way) is
    /// fought, not what waits behind it. Null: every walk step.
    /// </summary>
    public DoorService? Doors { get; init; }

    /// <summary>How near a monster is fought while the character opens a door, in subtiles.</summary>
    public const int AtCharacter = 5;

    /// <summary>
    /// The walk runs the interjections only when fighting and not travelling by teleport; while a door is opened, only with a
    /// monster at them.
    /// </summary>
    // (Opening a tomb's door, the fight on the way took the Unravelers and Burning Dead behind it: the map counts a doorway as
    // open, the game's door did not, and five "Could not get closer" took 13 s before the door was opened, a Barbarian in Tal
    // Rasha's Tomb, run3695 02:22:32 to 02:22:46.)
    public bool Wants(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Doors is not { Opening: true })
            return true;
        var me = _player.Player();
        return context.Walker.HitWhileWalking || _monsters.Enemies(me.Position, AtCharacter).Any();
    }

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 62: the fights awaited.)</remarks>
    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        // (No words: each fight tells the panel itself, "fighting the Flayer".)
        await RunCore(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunCore(InterjectionContext context, CancellationToken cancellationToken)
    {
        await Steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
        var walker = context.Walker;
        var session = context.Session;
        // Travelling: only monsters worth their experience, unless a crowd hems the character in or the way is
        // blocked (then everything close).
        var me = _player.Player();
        // (Or being hurt: what is run past still shoots from behind, the skeleton mages of the Jail.)
        // (Or hit on the way, by whatever it was: one passed over as too low to be worth it hits back all the same.)
        // (By what they are to them, with an Engagement: a blow or four about them is no reason to stop for what costs them a
        // twentieth of their life on the way by.)
        var passing = Engagement is { Purpose: not FieldPurpose.Monsters };
        // (Nor is what the mercenary is losing to passed by, though it is no danger to the character.)
        var danger = passing ? Engagement!.Choosing(_player.Player, ThreatTracker.FightRange, _time) : static _ => true;
        bool worth(Game.Monster m) => danger(m) || _monsters.OnTheMercenary(_player.Player()).Any(o => o.Id == m.Id);
        var hemmed = session.Failures > 0 || (!passing && (_monsters.Enemies(me.Position, 5).Count() >= 4 || me.LifePercent < 75 || walker.HitWhileWalking));
        if (walker.HitWhileWalking && !passing)
            NavigationLog.Line(_logger, $"Hit while walking (life {me.LifePercent}%): fighting back.");
        walker.HitWhileWalking = false;
        // (Fought for want of the mana to hop, what is on the way is left as soon as there is mana again: the one under way
        // ends (FightLeave), no next one begins. In the Plains of Despair a potion filled their mana in 3 s, and the character fought on for 8 more until the character died.)
        bool HopsAgain() => _walk.Travelling && walker.TeleportTravel(_player.Player());
        using var left = _walk.Travelling ? _leave?.When(HopsAgain) : null;
        using (new SlowTimer(_time, _logger, "looking for a fight on the way"))
        {
            // Monsters coming at them from where the character is going: fought first and at once, whatever their
            // level, and from further (25), before they reach them (walked or teleported past, they met them
            // head on: a pack of World Killers in the River of Flame).
            var oncoming = _threats.Oncoming(me.Position, session.Target, session.LastPath)
                .Where(m => worth(m) && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m)).Select(m => m.Id).ToHashSet();
            if (oncoming.Count > 0)
            {
                NavigationLog.Line(_logger, $"{oncoming.Count} coming at them along the way ahead: fighting them first.");
                await _bus.InvokeAsync(new Combat.ClearAround(ThreatTracker.OncomingRange, m => oncoming.Contains(m.Id) && worth(m) && !HopsAgain()), cancellationToken).ConfigureAwait(false);
                me = _player.Player();
            }

            if (passing && !hemmed)
                await _bus.InvokeAsync(new Combat.ClearAround(ThreatTracker.FightRange, m => worth(m) && !HopsAgain()), cancellationToken).ConfigureAwait(false);
            else if (!_walk.Travelling || hemmed)
                await _bus.InvokeAsync(new Combat.ClearAround(_walk.Travelling && me.LifePercent >= 75 ? 8 : ThreatTracker.FightRange, _walk.Travelling ? _ => !HopsAgain() : null), cancellationToken).ConfigureAwait(false);
            else if (!walker.TeleportTravel(me))
                await _bus.InvokeAsync(new Combat.ClearAround(ThreatTracker.FightRange, m => _monsters.GivesExperience(me, m) && !HopsAgain()), cancellationToken).ConfigureAwait(false);
        }
    }
}
