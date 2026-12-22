using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: the SampleBot's Bot.Teleport.cs's TeleportTo and TimedTeleport, with the hop
// telemetry (_lastHopEnd, _lastCastStart, _hopGapMs, _failedHopMs, _failedHops) and Bot.Walk's line that sums a trip's
// hops up, moved verbatim with their comments. CastMs is CastTiming's (550 ms, as before; since stage 41 their faster cast
// rate's breakpoint, CastTiming.For). Departures: the times come
// from the clock's TimeProvider (the system's in the bot, so the same), and the log lines go through [LoggerMessage] in
// the same words.
// (Stage 50: the cast and the telemetry are CastBlinkMobility's, moved there verbatim, which the Warlock's Blade Warp
// shares; Teleport's lines and waits are the same words and times.)
// (Stage 61: TeleportToAsync and TimedTeleportAsync, over the base's asynchronous cast and hop.)

/// <summary>
/// Teleport (.claude/rules/class-profiles.md): the skill selected as the right one, the cursor on the spot, a right
/// click; each hop of a trip timed, and the trip's hops summed up.
/// </summary>
public sealed class TeleportMobility : CastBlinkMobility
{
    /// <summary>Teleport cast through <paramref name="caster"/>, the click through <paramref name="input"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="mana">The mana rule of the casts.</param>
    /// <param name="skillKeys">The skill keys, bound again when a key did not select its skill.</param>
    /// <param name="aim">The aim at the window.</param>
    /// <param name="arrival">The first move after an arrival, logged once an area.</param>
    /// <param name="caster">Selects Teleport as the right skill by its key.</param>
    /// <param name="input">The aim and the right click.</param>
    /// <param name="reader">What was hovered when a cast went.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="timing">How long a cast's animation lasts.</param>
    /// <param name="logger">The log lines.</param>
    public TeleportMobility(HeartbeatPlayer player, SkillMana mana, SkillKeyBinder skillKeys, IScreenAim aim, AreaArrivalGuard arrival,
        ISkillCaster caster, IGameInput input, GameReader reader, IGameClock clock,
        CastTiming timing, ILogger<TeleportMobility>? logger = null)
        : base(player, mana, skillKeys, aim, arrival, caster, input, reader, clock, timing, logger)
    {
    }

    /// <inheritdoc/>
    public override SkillId Skill => SkillId.Teleport;

    /// <inheritdoc/>
    protected override string Name => "Teleport";

    /// <inheritdoc/>
    protected override string Moving => "teleporting";

    /// <inheritdoc/>
    protected override string Moved => "Teleported";

    /// <summary>True: a teleport goes over walls, water and the void.</summary>
    public override bool CanCrossHiddenWalls => true;

    /// <inheritdoc/>
    public override double Score(MoveContext context, Point to) => 2;

    /// <summary>
    /// Teleports to the point (a Sorceress with Teleport on a skill key and the mana for it): Teleport selected as the
    /// right skill, the cursor on the point, a right click. True once the character has moved; false when the character cannot cast it or
    /// did not move. Fleeing, the mana kept for the fight is spent on it too (see <see cref="SkillMana.CanCast"/>).
    /// </summary>
    /// <param name="point">Where to.</param>
    /// <param name="quick">Travelling: a cast that has not moved them in 0.8 s failed (else 1.5 s).</param>
    /// <param name="raw">The cursor where the point is, on screen or not (else brought closer when off screen).</param>
    /// <param name="fleeing">Out of a danger: the mana kept for the fight spent on it too.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> TeleportToAsync(Point point, bool quick = false, bool raw = false, bool fleeing = false,
        CancellationToken cancellationToken = default) => CastToAsync(point, quick, raw, fleeing, cancellationToken);

    /// <summary>
    /// A teleport on a trip, its time added up: the cast (one that moved them) to <paramref name="ms"/>, the casts that
    /// did not, and the gap since the last one ended (what the walk did between the hops).
    /// </summary>
    /// <param name="to">The landing.</param>
    /// <param name="ms">The trip's time in casts that moved them, added to.</param>
    /// <param name="raw">The cursor where the landing is, on screen or not.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> TimedTeleportAsync(Point to, TripCastTime ms, bool raw = false, CancellationToken cancellationToken = default) =>
        TimedHopAsync(to, ms, raw, cancellationToken);
}
