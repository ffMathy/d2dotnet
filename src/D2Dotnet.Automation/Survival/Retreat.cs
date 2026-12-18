using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of docs/architecture.md: the SampleBot's Bot.Retreat, IsAvoided, QuickReturn and the retreat under way
// (_retreating, _lastRetreat, _avoided), moved verbatim. Section 5.4 names an IRetreatPolicy for the plan (portal or
// walk, and the avoidance); by principle 6 it starts as these options and becomes an interface when a second policy
// appears. Avoidance is per game today (the state of one Retreat); it stays so.
// Stage 69 (step 7): ILegacyRetreat retired. What the retreat did through the bot is given to it: her (the heartbeat's
// read, Bot.Player), the portal home (the TownPortalService's, as Bot forwarded it), the town, the way there on foot and
// the walk (the Traveler's: its Town, the act map's route to it, its TravelToAsync) and the healer (the TownHealer's, below
// 90%). The three are taken late (Lazy): the portal service takes this retreat, the travel and the healer come back to it.

/// <summary>
/// A retreat to town (docs/architecture.md, section 5.4): by town portal, else on foot, then healed. A second retreat
/// from the same area within <see cref="RetreatOptions.RepeatWithin"/> avoids the area for
/// <see cref="RetreatOptions.AvoidFor"/> (never a town or a hit-and-run level); out of a hit-and-run level the next town
/// visit is a quick one (<see cref="QuickReturn"/>).
/// </summary>
public sealed partial class Retreat
{
    private RoutineRunner? _runner;

    /// <summary>Runs the retreat when it is not nested in another routine: the one runner from dependency injection; left unset, one of its own.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly RetreatOptions _options;
    private readonly IGameClock _clock;
    private readonly Func<MainPlayer> _player;
    private readonly Lazy<ITownPortalTrips> _portals;
    private readonly Lazy<ITraveler> _traveler;
    private readonly Lazy<ITownHealer> _healer;
    private readonly ILogger _logger;

    private (AreaId Area, DateTime At)? _lastRetreat;
    private readonly Dictionary<AreaId, DateTime> _avoided = [];

    /// <summary>A retreat by <paramref name="options"/>' rules.</summary>
    /// <param name="options">The hit-and-run levels and the avoidance window.</param>
    /// <param name="clock">The times of the retreats.</param>
    /// <param name="player">Her, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="portals">The portal home (late: the portal service takes this retreat).</param>
    /// <param name="traveler">The act's town, the way there on foot and the walk (late: the travel comes back here).</param>
    /// <param name="healer">The healer in town (late: its talk travels).</param>
    /// <param name="logger">The log lines.</param>
    public Retreat(RetreatOptions options, IGameClock clock, Func<MainPlayer> player, Lazy<ITownPortalTrips> portals, Lazy<ITraveler> traveler,
        Lazy<ITownHealer> healer, ILogger<Retreat>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(healer);
        (_options, _clock, _player, _portals, _traveler, _healer) = (options, clock, player, portals, traveler, healer);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The retreat's rules.</summary>
    public RetreatOptions Options => _options;

    /// <summary>True while she is retreating to town (nothing is fought or picked up on the way).</summary>
    public bool Retreating { get; private set; }

    /// <summary>True after fleeing a hit-and-run fight: the next town visit only heals and refills, then back.</summary>
    public bool QuickReturn { get; set; }

    /// <summary>True while an area is avoided (the character had to leave it twice in a row).</summary>
    public bool IsAvoided(AreaId area) => _avoided.TryGetValue(area, out var until) && Now() < until;

    /// <summary>
    /// To town for <paramref name="reason"/>: by town portal, else on foot (none: <see cref="LowLifeException"/>, out of
    /// the game), then healed.
    /// </summary>
    public Task ToTownAsync(string reason, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(ToTown(reason), cancellationToken: cancellationToken);

    /// <summary>
    /// <see cref="ToTownAsync"/> as a routine (docs/architecture/supervisor.md 7.4): the portal home (its task <paramref name="reason"/>)
    /// or the journey on foot nested, then the healer.
    /// </summary>
    /// <param name="reason">Why she leaves, in a player's words.</param>
    public Routine ToTown(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return cancellationToken => ToTownCore(reason, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> ToTownCore(string reason, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // A second retreat from the same area within three minutes: what is there is too much for now; the area is
        // avoided for a while, and its portal not taken back.
        var leaving = _player().Area;
        var now = Now();
        var twice = _lastRetreat is { } last && last.Area == leaving && now - last.At < _options.RepeatWithin;
        _lastRetreat = (leaving, now);
        // (Not an act boss's level: going back and forth through a portal there is the way to wear the boss down.)
        if (twice && !leaving.IsTown() && !_options.HitAndRunAreas.Contains(leaving))
        {
            _avoided[leaving] = now + _options.AvoidFor;
            Log(_logger, $"{leaving}: retreating from it twice in a row; avoiding it for {Minutes(_options.AvoidFor)}.");
        }

        Retreating = true;
        // Out of a hit-and-run fight to heal: a quick town visit, and straight back (a whole round of chores took 40 s).
        QuickReturn = _options.HitAndRunAreas.Contains(leaving);
        try
        {
            Log(_logger, $"{reason} Leaving for town.");
            var home = new StrongBox<bool>();
            if (_player().Area != _traveler.Value.Town)
            {
                await foreach (var mark in PortalTrips.Home(_portals.Value, reason.TrimEnd('.'), home)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }

            if (home.Value)
            {
                Log(_logger, "Back in town through a town portal.");
            }
            else
            {
                // No way home on foot (Tal Rasha's tomb, the Arcane Sanctuary): out of the game instead.
                if (!_traveler.Value.HasRouteToTown(_player().Area))
                    throw new LowLifeException($"{reason} No town portal, and no way to town on foot from {_player().Area}.");
                Log(_logger, $"{reason} Running back to town.");
                await foreach (var mark in Journeys.To(_traveler.Value, _traveler.Value.Town, fight: false)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
        }
        finally
        {
            Retreating = false;
        }

        yield return new RoutineMark("healed in town");
        await foreach (var mark in TownHeals.Of(_healer.Value)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    // (The old line said "ten minutes": the default still does.)
    private static string Minutes(TimeSpan span) =>
        span == TimeSpan.FromMinutes(10) ? "ten minutes" : $"{span.TotalMinutes:0.#} minutes";

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
