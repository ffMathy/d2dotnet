using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of docs/architecture.md: the SampleBot's Bot.Retreat, IsAvoided, QuickReturn and the retreat under way
// (_retreating, _lastRetreat, _avoided), moved verbatim. Section 5.4 names an IRetreatPolicy for the plan (portal or
// walk, and the avoidance); by principle 6 it starts as these options and becomes an interface when a second policy
// appears. Avoidance is per game today (the state of one Retreat); it stays so.

/// <summary>
/// A retreat to town (docs/architecture.md, section 5.4): by town portal, else on foot, then healed. A second retreat
/// from the same area within <see cref="RetreatOptions.RepeatWithin"/> avoids the area for
/// <see cref="RetreatOptions.AvoidFor"/> (never a town or a hit-and-run level); out of a hit-and-run level the next town
/// visit is a quick one (<see cref="QuickReturn"/>).
/// </summary>
public sealed partial class Retreat
{
    private readonly RetreatOptions _options;
    private readonly IGameClock _clock;
    private readonly ILegacyRetreat _legacy;
    private readonly ILogger _logger;

    private (AreaId Area, DateTime At)? _lastRetreat;
    private readonly Dictionary<AreaId, DateTime> _avoided = [];

    /// <summary>A retreat by <paramref name="options"/>' rules.</summary>
    /// <param name="options">The hit-and-run levels and the avoidance window.</param>
    /// <param name="clock">The times of the retreats.</param>
    /// <param name="legacy">The portal, the travel and the healer, still the SampleBot's.</param>
    /// <param name="logger">The log lines.</param>
    public Retreat(RetreatOptions options, IGameClock clock, ILegacyRetreat legacy, ILogger<Retreat>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(legacy);
        (_options, _clock, _legacy) = (options, clock, legacy);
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
    public async Task ToTownAsync(string reason, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reason);
        // A second retreat from the same area within three minutes: what is there is too much for now; the area is
        // avoided for a while, and its portal not taken back.
        var leaving = _legacy.Player().Area;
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
            if (_legacy.Player().Area != _legacy.Town && await _legacy.TownPortalHomeAsync(reason.TrimEnd('.'), cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                Log(_logger, "Back in town through a town portal.");
            }
            else
            {
                // No way home on foot (Tal Rasha's tomb, the Arcane Sanctuary): out of the game instead.
                if (!_legacy.HasRouteToTown(_legacy.Player().Area))
                    throw new LowLifeException($"{reason} No town portal, and no way to town on foot from {_legacy.Player().Area}.");
                Log(_logger, $"{reason} Running back to town.");
                await _legacy.TravelToAsync(_legacy.Town, fight: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Retreating = false;
        }

        await _legacy.HealInTownAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // (The old line said "ten minutes": the default still does.)
    private static string Minutes(TimeSpan span) =>
        span == TimeSpan.FromMinutes(10) ? "ten minutes" : $"{span.TotalMinutes:0.#} minutes";

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
