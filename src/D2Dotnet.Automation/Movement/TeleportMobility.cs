using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of docs/architecture.md: the SampleBot's Bot.Teleport.cs's TeleportTo and TimedTeleport, with the hop
// telemetry (_lastHopEnd, _lastCastStart, _hopGapMs, _failedHopMs, _failedHops) and Bot.Walk's line that sums a trip's
// hops up, moved verbatim with their comments. CastMs is CastTiming's (550 ms, as before; since stage 41 her faster cast
// rate's breakpoint, CastTiming.For). Departures: the times come
// from the clock's TimeProvider (the system's in the bot, so the same), and the log lines go through [LoggerMessage] in
// the same words.

/// <summary>
/// Teleport (docs/architecture.md, section 6.4): the skill selected as the right one, the cursor on the spot, a right
/// click; each hop of a trip timed, and the trip's hops summed up.
/// </summary>
public sealed partial class TeleportMobility : IMobility
{
    private readonly ILegacyMovement _legacy;
    private readonly ISkillCaster _caster;
    private readonly IGameInput _input;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly CastTiming _timing;
    private readonly ILogger _logger;

    private DateTime? _lastHopEnd;
    private DateTime _lastCastStart = DateTime.MinValue;
    private double _hopGapMs, _failedHopMs;
    private int _failedHops;

    /// <summary>Teleport cast through <paramref name="caster"/>, the click through <paramref name="input"/>.</summary>
    /// <param name="legacy">The player's read, the mana rule, the aim and the skill keys bound again.</param>
    /// <param name="caster">Selects Teleport as the right skill by its key.</param>
    /// <param name="input">The aim and the right click.</param>
    /// <param name="reader">What was hovered when a cast went.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="timing">How long a cast's animation lasts.</param>
    /// <param name="logger">The log lines.</param>
    public TeleportMobility(ILegacyMovement legacy, ISkillCaster caster, IGameInput input, GameReader reader, IGameClock clock,
        CastTiming timing, ILogger<TeleportMobility>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(timing);
        (_legacy, _caster, _input, _reader, _clock, _timing) = (legacy, caster, input, reader, clock, timing);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public MobilityKind Kind => MobilityKind.Blink;

    /// <inheritdoc/>
    public IReadOnlyList<SkillId> RequiredSkills { get; } = [SkillId.Teleport];

    /// <inheritdoc/>
    public bool CanCrossHiddenWalls => true;

    /// <summary>How long a cast's animation lasts.</summary>
    public CastTiming Timing => _timing;

    /// <summary>When the last cast went (the next waits out its animation).</summary>
    public DateTime LastCastStart => _lastCastStart;

    /// <summary>
    /// Out of town with Teleport and the mana for a cast (the mana kept for the fight spent on it too when fleeing): no
    /// skill works in a town.
    /// </summary>
    public bool CanUse(MoveContext context) =>
        !context.Player.Area.IsTown() && _legacy.CanCast(context.Player, SkillId.Teleport, context.Fleeing);

    /// <summary>Teleport and the mana for a cast with the fight's kept (in a town too: asked ahead of a trip).</summary>
    public bool Has(MainPlayer player) => _legacy.CanCast(player, SkillId.Teleport, false);

    /// <inheritdoc/>
    public double Score(MoveContext context, Point to) => 2;

    /// <summary>A teleport to <paramref name="to"/>; fleeing, the quick one with the fight's mana too.</summary>
    public bool MoveTo(MoveContext context, Point to) =>
        TeleportTo(to, quick: context.IsQuick, fleeing: context.Fleeing);

    /// <summary>
    /// Teleports to the point (a Sorceress with Teleport on a skill key and the mana for it): Teleport selected as the
    /// right skill, the cursor on the point, a right click. True once she has moved; false when she cannot cast it or
    /// did not move. Fleeing, the mana kept for the fight is spent on it too (see <see cref="ILegacyMovement.CanCast"/>).
    /// </summary>
    /// <param name="point">Where to.</param>
    /// <param name="quick">Travelling: a cast that has not moved her in 0.8 s failed (else 1.5 s).</param>
    /// <param name="raw">The cursor where the point is, on screen or not (else brought closer when off screen).</param>
    /// <param name="fleeing">Out of a danger: the mana kept for the fight spent on it too.</param>
    public bool TeleportTo(Point point, bool quick = false, bool raw = false, bool fleeing = false)
    {
        var player = _legacy.Player();
        // No skill works in a town: in Kurast Docks two casts that could not move her cost 10 s.
        if (player.Area.IsTown())
            return false;
        if (!_legacy.CanCast(player, SkillId.Teleport, fleeing))
        {
            Log(_logger, $"No Teleport: not the mana for it ({player.GetStat(StatId.Mana)}).");
            return false;
        }

        if (_caster.KeyFor(SkillId.Teleport) is null)
        {
            Log(_logger, "No Teleport: it has no key.");
            return false;
        }

        // (Stage 20 of docs/architecture.md: the select is the library's SkillCaster, SkillSelectTiming.Travel: up to
        // 500 ms, the key again once in a while, as one lost to a stun or a frame changed nothing.)
        if (_caster.SelectRight(player, SkillId.Teleport, SkillSelectTiming.Travel, "TeleportTo") is not RightSkillSelection.Selected)
        {
            Log(_logger, $"No Teleport: its key did not make it the right skill (it is {_legacy.Player().RightSkill}).");
            _legacy.SkillKeyFailed(SkillId.Teleport);
            return false;
        }

        var start = player.Position;
        // (Raw: the cursor where the point is, on screen or not: what the game makes of one off screen, measured.)
        if (raw)
            _input.AimAt(_legacy.ToScreen(start, point));
        else
            _legacy.Aim(start, point, aimHeight: 0);
        _lastCastStart = Now();
        // (For a cast that does not move her: what was hovered when it went, and her modes while it was waited for: the
        // High Council's lightning took her from 76% to 20% beside them after one such cast, and why it failed is open.)
        var hovered = _reader.ReadHover();
        var modes = new List<string>();
        _input.RightClick();
        // Up to 1.5 s: slowed (Duriel's Holy Freeze, a cold blow) the cast takes longer than the 0.7 s first waited, and
        // a walk then started over it.
        // (Travelling, 0.8 s: a cast that has not moved her by then failed; else 1.5, for one slowed by Holy Freeze.)
        var deadline = Now().AddMilliseconds(quick ? 800 : 1500);
        while (Now() < deadline)
        {
            _clock.Sleep(TimeSpan.FromMilliseconds(60), "TeleportTo");
            var now = _legacy.Player();
            if (now.Position.DistanceTo(start) > 4)
                return true;
            if (modes.Count == 0 || modes[^1] != now.Mode.ToString())
                modes.Add(now.Mode.ToString());
        }

        Log(_logger, $"No Teleport: cast at {point} but she did not move (at {_legacy.Player().Position}; her modes while waited for: {string.Join(" ", modes)}; hovered at the cast: {hovered?.ToString() ?? "nothing"}).");
        return false;
    }

    /// <summary>
    /// A teleport on a trip, its time added up: the cast (one that moved her) to <paramref name="ms"/>, the casts that
    /// did not, and the gap since the last one ended (what the walk did between the hops).
    /// </summary>
    /// <param name="to">The landing.</param>
    /// <param name="ms">The trip's time in casts that moved her, added to.</param>
    /// <param name="raw">The cursor where the landing is, on screen or not.</param>
    public bool TimedTeleport(Point to, ref double ms, bool raw = false)
    {
        _legacy.NoteFirstMove(_legacy.Player().Area, "teleporting");
        // Not within the last cast's animation (13 frames at 0% cast rate, about half a second): a cast then is lost,
        // the hop counted failed after 0.8 s, and a walk step taken (2 to 3.6 s between hops).
        // (Stage 41 of docs/architecture.md: the frames of her faster cast rate's breakpoint, read now.)
        var ready = _lastCastStart + _timing.For(_legacy.Player());
        if (Now() < ready)
            _clock.Sleep(ready - Now(), "TimedTeleport");
        var start = Now();
        if (_lastHopEnd is { } end && start - end < TimeSpan.FromSeconds(10))
            _hopGapMs += (start - end).TotalMilliseconds;
        var moved = TeleportTo(to, quick: true, raw: raw);
        var took = (Now() - start).TotalMilliseconds;
        if (moved)
        {
            ms += took;
            _lastHopEnd = Now();
        }
        else
        {
            _failedHopMs += took;
            _failedHops++;
        }

        return moved;
    }

    /// <summary>
    /// The end of a trip with <paramref name="hops"/> teleports in it: their times summed up in one line, and the
    /// telemetry started again for the next trip.
    /// </summary>
    /// <param name="target">Where the trip went.</param>
    /// <param name="hops">The teleports that moved her.</param>
    /// <param name="teleportMs">Their time in casts.</param>
    public void EndTrip(Point target, int hops, double teleportMs)
    {
        Log(_logger, $"Teleported {hops} times on the way to {target}: a cast {teleportMs / hops / 1000:F2} s, "
            + $"between hops {(hops > 1 ? _hopGapMs / (hops - 1) / 1000 : 0):F2} s, {_failedHops} casts that did not move her ({_failedHopMs / 1000:F1} s).");
        _hopGapMs = _failedHopMs = 0;
        _failedHops = 0;
        _lastHopEnd = null;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
