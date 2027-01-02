using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Wolverine;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of the architecture's migration: the SampleBot's Bot.Retreat, IsAvoided, QuickReturn and the retreat under way
// (_retreating, _lastRetreat, _avoided), moved verbatim. Section 5.4 names an IRetreatPolicy for the plan (portal or
// walk, and the avoidance); by principle 6 it starts as these options and becomes an interface when a second policy
// appears. Avoidance is per game today (the state of one Retreat); it stays so.
// Stage 69 (step 7): ILegacyRetreat retired. What the retreat did through the bot is given to it: them (the heartbeat's
// read, Bot.Player), the portal home (the TownPortalService's, as Bot forwarded it), the town, the way there on foot and
// the walk (the Traveler's: its Town, the act map's route to it, its TravelToAsync) and the healing (HealInTown, below
// 90%). The portal home and the healing are commands since 18 December 2026 (TakePortalHome, HealInTown), sent through the
// bus; the travel is taken late (Lazy), as it comes back to the retreat.

/// <summary>
/// A retreat to town (.claude/rules/roles-and-registration.md): by town portal, else on foot, then healed. A second retreat
/// from the same area within <see cref="RetreatOptions.RepeatWithin"/> avoids the area for
/// <see cref="RetreatOptions.AvoidFor"/> (never a town or a hit-and-run level); out of a hit-and-run level the next town
/// visit is a quick one (<see cref="QuickReturn"/>).
/// </summary>
public sealed partial class Retreat
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly RetreatOptions _options;
    private readonly IGameClock _clock;
    private readonly Func<MainPlayer> _player;
    private readonly IMessageBus _bus;
    private readonly Lazy<ITraveler> _traveler;
    private readonly ILogger _logger;

    private (AreaId Area, DateTime At)? _lastRetreat;
    private readonly Dictionary<AreaId, DateTime> _avoided = [];

    /// <summary>A retreat by <paramref name="options"/>' rules.</summary>
    /// <param name="options">The hit-and-run levels and the avoidance window.</param>
    /// <param name="clock">The times of the retreats.</param>
    /// <param name="player">Them, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="bus">The commands' bus: the portal home (<see cref="TakePortalHome"/>) and the healing (<see cref="HealInTown"/>).</param>
    /// <param name="traveler">The act's town, the way there on foot and the walk (late: the travel comes back here).</param>
    /// <param name="logger">The log lines.</param>
    public Retreat(RetreatOptions options, IGameClock clock, Func<MainPlayer> player, IMessageBus bus, Lazy<ITraveler> traveler,
        ILogger<Retreat>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(traveler);
        (_options, _clock, _player, _bus, _traveler) = (options, clock, player, bus, traveler);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Told the level the character is about to leave, while what lies there can still be seen; null: nobody is.</summary>
    public Action<AreaId>? Leaving { get; init; }

    /// <summary>The level a boss is fought in with a town portal standing for it (<see cref="Town.PortalTracker.BossLevel"/>); null: only those of the options are fought so.</summary>
    public Func<AreaId?>? BossLevel { get; init; }

    /// <summary>Whether the character had to leave the game for their life in a level (<see cref="Town.PortalTracker.ComesAlong"/>: or their portal is brought along there anyway); null: not asked.</summary>
    public Func<AreaId, bool>? WasDrivenOutOf { get; init; }

    /// <summary>
    /// Whether <paramref name="area"/> is fought hit and run, to town through the standing portal and back with the boss still hurt: an act boss's level
    /// (<see cref="RetreatOptions.HitAndRunAreas"/>), any with a portal standing for a boss, or any the character had to leave the game in.
    /// </summary>
    /// <param name="area">The level.</param>
    public bool IsHitAndRun(AreaId area) => _options.HitAndRunAreas.Contains(area) || BossLevel?.Invoke() == area || WasDrivenOutOf?.Invoke(area) == true;

    /// <summary>The retreat's rules.</summary>
    public RetreatOptions Options => _options;

    /// <summary>True while the character is retreating to town (nothing is fought or picked up on the way).</summary>
    public bool Retreating { get; private set; }

    /// <summary>True after fleeing a hit-and-run fight: the next town visit only heals and refills, then back.</summary>
    public bool QuickReturn { get; set; }

    /// <summary>True while an area is avoided (the character had to leave it twice in a row).</summary>
    public bool IsAvoided(AreaId area) => _avoided.TryGetValue(area, out var until) && Now() < until;

    /// <summary>
    /// To town for <paramref name="reason"/>: by town portal, else on foot (none: <see cref="LowLifeException"/>, out of
    /// the game), then healed.
    /// </summary>
    public async Task ToTownAsync(string reason, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => ToTownCoreAsync(reason, false, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>To town for <paramref name="reason"/> as <see cref="ToTownAsync"/>, driven off by nothing: the area is not avoided for it, and its portal taken back.</summary>
    // (For scrolls to wake the Ancients anew with, and each time by waypoint and on foot back to them, 20 s, their own portal standing in town; run4275
    // 20:22:37-20:23:10, 27 December 2026.)
    public async Task GoOnErrandAsync(string reason, CancellationToken cancellationToken = default) =>
        await Steps.RunAsync(ct => ToTownCoreAsync(reason, true, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task ToTownCoreAsync(string reason, bool errand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reason);
        await ToTownCore(reason, errand, cancellationToken).ConfigureAwait(false);
    }

    private async Task ToTownCore(string reason, bool errand, CancellationToken cancellationToken)
    {
        // A second retreat from the same area within three minutes: what is there is too much for now; the area is
        // avoided for a while, and its portal not taken back.
        var leaving = _player().Area;
        var now = Now();
        var twice = !errand && _lastRetreat is { } last && last.Area == leaving && now - last.At < _options.RepeatWithin;
        if (!errand)
            _lastRetreat = (leaving, now);
        // (Not an act boss's level: going back and forth through a portal there is the way to wear the boss down.)
        if (twice && !leaving.IsTown() && !IsHitAndRun(leaving))
        {
            _avoided[leaving] = now + _options.AvoidFor;
            Log(_logger, $"{leaving}: retreating from it twice in a row; not levelled in nor gone back to by its portal for {Minutes(_options.AvoidFor)} (a quest there is still tried).");
        }

        Leaving?.Invoke(leaving);
        Retreating = true;
        // Out of a hit-and-run fight to heal: a quick town visit, and straight back (a whole round of chores took 40 s).
        QuickReturn = IsHitAndRun(leaving);
        try
        {
            Log(_logger, $"{char.ToUpperInvariant(reason[0])}{reason[1..].TrimEnd('.')}. Leaving for town.");
            bool home = default;
            if (_player().Area != _traveler.Value.Town)
            {
                home = await _bus.InvokeAsync<bool>(new TakePortalHome(reason.TrimEnd('.')) { Errand = errand }, cancellationToken).ConfigureAwait(false);
            }

            if (home)
            {
                Log(_logger, "Back in town through a town portal.");
            }
            else
            {
                // No way home on foot (Tal Rasha's tomb, the Arcane Sanctuary): out of the game instead.
                if (!_traveler.Value.HasRouteToTown(_player().Area))
                    throw new LowLifeException($"{reason} No town portal, and no way to town on foot from {_player().Area}.");
                Log(_logger, $"{reason} Running back to town.");
                await _bus.InvokeAsync(new Navigation.TravelTo(_traveler.Value.Town, Fight: false), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Retreating = false;
        }

        await Steps.MarkAsync("healed in town", cancellationToken).ConfigureAwait(false);
        await _bus.InvokeAsync(new HealInTown(), cancellationToken).ConfigureAwait(false);
    }

    // (The old line said "ten minutes": the default still does.)
    private static string Minutes(TimeSpan span) =>
        span == TimeSpan.FromMinutes(10) ? "ten minutes" : $"{span.TotalMinutes:0.#} minutes";

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
