using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of docs/architecture.md: the fire on the ground and the lightning (Bot.Fight.cs: OwnFire, _fireSeen,
// GroundFire, FromRay, InFire, StepOutOfFire, _lastLightningDodge, DodgeLightning), moved verbatim with their comments.
// The way out is the movement's Escape (stage 29), the step the reporter's, the times the clock's (the system's in the
// bot, so the same as DateTime.UtcNow). The bot's members forwarded here until stage 69. Stage 41: her own fire (OwnFire, and the class
// check that it is a sorceress's) is her profile's OwnGroundFire, the same names, matched ignoring case as before.
// Stage 62: StepOutOfFireAsync and DodgeLightningAsync, the escape awaited, a token passed down.

/// <summary>The combat's log lines, as the SampleBot logged them.</summary>
internal static partial class CombatLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    public static partial void Line(ILogger logger, string line);
}

/// <summary>The hazards near her: fire on the ground stepped out of, lightning dodged, beams (rays) kept off.</summary>
public sealed class HazardService
{
    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ICharacterProfileProvider _profiles;

    private readonly HashSet<string> _fireSeen = [];

    private DateTime _lastLightningDodge = DateTime.MinValue;

    /// <summary>Hazards read through <paramref name="reader"/>, stepped out of through <paramref name="movement"/>.</summary>
    /// <param name="reader">The missiles near her.</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level she stands in.</param>
    /// <param name="movement">The way out (Escape: teleported when she can, else walked).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The lightning dodge's pace.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Her profile, whose own fire on the ground does not hurt her (the built-in ones without).</param>
    public HazardService(GameReader reader, HeartbeatPlayer player, IPlayerGrid grid, IMovement movement, IActivityReporter reporter, IGameClock clock,
        ILogger<HazardService>? logger = null, ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _player, _grid, _movement, _reporter, _time) = (reader, player, grid, movement, reporter, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    private void Log(string line) => CombatLog.Line(_logger, line);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Where enemy fire lies on the ground within 20 of her (missiles.txt fire that stays where it is: fire walls,
    /// burning ground); her own (her profile's <see cref="CharacterProfile.OwnGroundFire"/>) is left out. Each kind is
    /// logged the first time it is seen.
    /// </summary>
    public IReadOnlyList<Point> GroundFire()
    {
        var player = _player.Player();
        // (Stage 41: her profile's own fire, a sorceress's Fire Wall, Blaze and Meteor's flames; was the class check.)
        var own = _profiles.For(player).OwnGroundFire;
        var fire = new List<Point>();
        foreach (var missile in _reader.ReadMissiles())
        {
            if (missile.Position.DistanceTo(player.Position) > 20)
                break; // (nearest first)
            // (Every kind seen once in the log: proof the missiles are read, and what is about.)
            if (_fireSeen.Add("any " + (missile.Name ?? missile.Class.ToString())))
                Log($"Missile seen: {missile.Name ?? $"class {missile.Class}"} at {missile.Position} ({missile.Position.DistanceTo(player.Position):F0} from her{(missile.IsGroundFire ? ", ground fire" : "")}).");
            if (!missile.IsGroundFire || (missile.Name is { } name && own.Contains(name, StringComparer.OrdinalIgnoreCase)))
                continue;
            if (_fireSeen.Add(missile.Name ?? missile.Class.ToString()))
                Log($"Fire on the ground: {missile.Name ?? $"missile {missile.Class}"} at {missile.Position} ({missile.Position.DistanceTo(player.Position):F0} from her).");
            fire.Add(missile.Position);
        }

        return fire;
    }

    /// <summary>
    /// How far a spot is from the ray that starts at a and goes through b (a beam cast from a at b): its distance to
    /// the line for a spot ahead of a, else its distance to a.
    /// </summary>
    public static double FromRay(Point a, Point b, Point p)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, px = p.X - a.X, py = p.Y - a.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.001 || px * dx + py * dy <= 0)
            return Math.Sqrt(px * px + py * py);
        return Math.Abs(px * dy - py * dx) / length;
    }

    /// <summary>True when a spot is within 3 of fire on the ground.</summary>
    public static bool InFire(Point p, IReadOnlyList<Point> fire)
    {
        ArgumentNullException.ThrowIfNull(fire);
        return fire.Any(f => p.DistanceTo(f) < 3);
    }

    /// <summary>
    /// Out of fire on the ground when she stands within 2 of it: to the nearest spot 4 or more from any (walked, else
    /// teleported). True when she moved.
    /// </summary>
    public async Task<bool> StepOutOfFireAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        var fire = GroundFire();
        if (!fire.Any(f => f.DistanceTo(player.Position) <= 3))
            return false;
        var grid = _grid.GridHere();
        if (grid.FindPathTo(player.Position, p => fire.All(f => p.DistanceTo(f) >= 5), maxLength: 24) is not { Count: > 1 } way)
            return false;
        Log($"Standing in fire at {player.Position}: out to {way[^1]}.");
        _reporter.Step = "out of the fire";
        // Teleported out when she can (at once; a walk through burning ground burns on), else walked.
        // (Stage 29 of docs/architecture.md: IMovement.Escape, a quick teleport with the fight's mana too, else a straight run.)
        await _movement.EscapeAsync(way[^1], cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Enemy lightning within 6 of her (Diablo's red lightning, a Storm Caster's bolts, a lightning enchanted
    /// monster's charged bolts): out of its way at once, to a spot 7 or more from every bolt and, with a boss
    /// <paramref name="from"/>, off the line from it to her (a beam goes on along it); by Teleport when she can. At
    /// most once every 0.6 s. True when she moved.
    /// </summary>
    public async Task<bool> DodgeLightningAsync(MainPlayer player, Monster? from = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Now() - _lastLightningDodge < TimeSpan.FromMilliseconds(600))
            return false;
        var bolts = new List<Missile>();
        foreach (var missile in _reader.ReadMissiles())
        {
            if (missile.Position.DistanceTo(player.Position) > 6)
                break; // (nearest first)
            if (missile.IsLightning)
                bolts.Add(missile);
        }

        if (bolts.Count == 0)
            return false;
        var grid = _grid.GridHere();
        var fire = GroundFire();
        var way = grid.FindPathTo(player.Position, p => bolts.All(b => p.DistanceTo(b.Position) >= 7) && p.DistanceTo(player.Position) >= 5
                && !InFire(p, fire) && (from is null || FromRay(from.Position, player.Position, p) >= 6 && p.DistanceTo(from.Position) >= 12),
            maxLength: 30);
        if (way is not { Count: > 1 })
            return false;
        _lastLightningDodge = Now();
        Log($"Lightning at her ({string.Join(", ", bolts.Select(b => b.Name).Distinct())}, the nearest {bolts[0].Position.DistanceTo(player.Position):F0} off): out of its way to {way[^1]}.");
        _reporter.Step = "out of the lightning";
        // (Stage 29 of docs/architecture.md: IMovement.Escape, a quick teleport with the fight's mana too, else a straight run.)
        await _movement.EscapeAsync(way[^1], cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }
}
