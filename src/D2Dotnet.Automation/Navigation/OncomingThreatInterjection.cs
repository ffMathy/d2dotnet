using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the first of WalkToCore's chores, moved verbatim with its comments: the monsters
// coming at her along the way ahead, fought first (the River of Flame fix), then the fight on the way (travelling, only
// what is worth its experience unless she is hemmed in or hurt). Both stay one errand under the one Slow line ("looking
// for a fight on the way") they shared.

/// <summary>The fight on the way: what comes at her along the way ahead first, then what is near.</summary>
public sealed class OncomingThreatInterjection : IInterjection
{
    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly ILegacyWalk _legacy;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Fights through the seams' fight.</summary>
    public OncomingThreatInterjection(HeartbeatPlayer player, MonsterQueries monsters, ILegacyWalk legacy, IGameClock clock, ILogger<OncomingThreatInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _legacy, _time) = (player, legacy, clock.Time);
        _monsters = monsters;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 100;

    /// <summary>Always: the walk runs the interjections only when fighting and not travelling by teleport.</summary>
    public bool Wants(InterjectionContext context) => true;

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 62: the fights awaited.)</remarks>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var walker = context.Walker;
        var session = context.Session;
        // Travelling: only monsters worth their experience, unless a crowd hems the character in or the way is
        // blocked (then everything close).
        var me = _player.Player();
        // (Or being hurt: what is run past still shoots from behind, the skeleton mages of the Jail.)
        // (Or hit on the way, by whatever it was: one passed over as too low to be worth it hits back all the same.)
        var hemmed = session.Failures > 0 || _monsters.Enemies(me.Position, 5).Count() >= 4 || me.LifePercent < 75 || walker.HitWhileWalking;
        if (walker.HitWhileWalking)
            NavigationLog.Line(_logger, $"Hit while walking (life {me.LifePercent}%): fighting back.");
        walker.HitWhileWalking = false;
        using (new SlowTimer(_time, _logger, "looking for a fight on the way"))
        {
            // Monsters coming at her from where she is going: fought first and at once, whatever their
            // level, and from further (25), before they reach her (walked or teleported past, they met her
            // head on: a pack of World Killers in the River of Flame).
            var oncoming = _legacy.Oncoming(me.Position, session.Target, session.LastPath)
                .Where(m => !_legacy.IsImmune(me, m) && !_legacy.GivenUp(m.Id) && !_legacy.Hopeless(me, m)).Select(m => m.Id).ToHashSet();
            if (oncoming.Count > 0)
            {
                NavigationLog.Line(_logger, $"{oncoming.Count} coming at her along the way ahead: fighting them first.");
                await _legacy.FightNearbyAsync(_legacy.OncomingRange, m => oncoming.Contains(m.Id), cancellationToken: cancellationToken).ConfigureAwait(false);
                me = _player.Player();
            }

            if (!_legacy.Travelling || hemmed)
                await _legacy.FightNearbyAsync(_legacy.Travelling && me.LifePercent >= 75 ? 8 : _legacy.FightRange, cancellationToken: cancellationToken).ConfigureAwait(false);
            else if (!_legacy.TeleportTravel(me))
                await _legacy.FightNearbyAsync(_legacy.FightRange, m => _legacy.GivesExperience(me, m), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }
}
