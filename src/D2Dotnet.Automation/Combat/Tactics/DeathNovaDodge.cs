using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Frozen;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Out of the reach of a cold enchanted monster's death nova before it dies: a Frost Nova cast where it falls (the
/// <c>coldunique</c> missile), whose damage grows with the monster's level and hurts a lot in Hell. When one about to die
/// (its life at most <see cref="AboutToDieAt"/>%) is within the nova's reach of her, she steps to the nearest walkable spot
/// beyond it, and shoots from there.
/// </summary>
/// <remarks>
/// The user, 17 December 2026: "for cold enchanted monsters, she should make sure she is outside of range of the cold ring
/// that spawns after the monster's death, before it dies". The reach is missiles.txt's: <c>coldunique</c> flies Vel 24 for
/// 14 frames, 24 × <see cref="ShotLead.SubtilesPerVelocity"/> × 14 / 25 ≈ 15.7 subtiles. Which missile a mod casts at death
/// is the game's code, not its tables (the Diablo Wiki's Cold Enchanted: "when killed, a monster with this attribute will
/// cast Frost Nova"; Fandom's Cold Enchanted page says the same). For a build that fights from afar only: a melee build
/// has to stand at the monster to strike it.
/// </remarks>
public sealed class DeathNovaDodge : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    // The mods whose monsters cast a missile where they die, and that missile (missiles.txt's Missile column).
    private static readonly FrozenDictionary<MonsterMod, string> DeathMissiles = new Dictionary<MonsterMod, string>
    {
        [MonsterMod.ColdEnchanted] = "coldunique",
    }.ToFrozenDictionary();

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;
    private readonly Dictionary<MonsterMod, double> _reach;

    /// <summary>A dodge over <paramref name="missiles"/>' reaches, moving with <paramref name="movement"/>.</summary>
    /// <param name="monsters">The monsters near her.</param>
    /// <param name="missiles">missiles.txt's rows (<see cref="Data.GameDatabase.Missiles"/>).</param>
    /// <param name="movement">How she steps out.</param>
    /// <param name="reporter">The panel.</param>
    /// <param name="logger">The log.</param>
    public DeathNovaDodge(MonsterQueries monsters, IEnumerable<MissileInfo> missiles, IMovement movement, IActivityReporter reporter, ILogger<DeathNovaDodge>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(missiles);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _movement, _reporter) = (monsters, movement, reporter);
        _logger = logger ?? (ILogger)Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var byName = missiles.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _reach = DeathMissiles.Where(d => byName.ContainsKey(d.Value))
            .ToDictionary(d => d.Key, d => ReachOf(byName[d.Value]));
    }

    /// <summary>A monster's life (percent) at which it counts as about to die: her next shots may kill it.</summary>
    // (40 was too late: her orbs and balls on their way kill from more, and the nova hit her too often, 17 December 2026.)
    public int AboutToDieAt { get; init; } = 60;

    /// <summary>The subtiles kept beyond the nova's reach (the monster moves; so does she while it is cast).</summary>
    // (2 left her 15 away of a 15.7 reach: the monster walks after her and a teleport lands a few subtiles off, and she
    // stepped six times for one Horror in a second, 17 December 2026.)
    public double Margin { get; init; } = 6;

    /// <summary>How far a missile flies: its speed (subtiles a second) times its life (frames, 25 a second).</summary>
    /// <param name="missile">The missile.</param>
    public static double ReachOf(MissileInfo missile)
    {
        ArgumentNullException.ThrowIfNull(missile);
        return missile.Velocity * ShotLead.SubtilesPerVelocity * missile.Frames / 25.0;
    }

    /// <summary>The reach of the nova <paramref name="mod"/>'s monsters cast where they die; null when none.</summary>
    /// <param name="mod">The mod.</param>
    public double? ReachOf(MonsterMod mod) => _reach.TryGetValue(mod, out var reach) ? reach : null;

    /// <inheritdoc/>
    public int Order => 150;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => cancellationToken => TryCore(context, result, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> TryCore(FightContext context, StrongBox<TacticResult> result, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_reach.Count == 0)
            { result.Value = TacticResult.Pass; yield break; }
        var me = context.Player.Position;
        // Every one about to die whose nova would reach her (the target or ones beside it), the nearest first: the spot she
        // steps to is beyond them all.
        var dying = _monsters.Enemies(me, 30)
            .Where(m => m.LifePercent is { } life && life <= AboutToDieAt)
            .Select(m => (Monster: m, Reach: m.Mods.Select(mod => ReachOf((MonsterMod)mod) ?? 0).DefaultIfEmpty(0).Max()))
            .Where(d => d.Reach > 0)
            .ToList();
        var (danger, reach) = dying.Where(d => me.DistanceTo(d.Monster.Position) <= d.Reach)
            .OrderBy(d => me.DistanceTo(d.Monster.Position))
            .FirstOrDefault();
        if (danger is null || context.Session.DeathNovaSteps >= MostSteps)
            { result.Value = TacticResult.Pass; yield break; }
        if (Beyond(context, danger.Position, reach + Margin, [.. dying.Select(d => (d.Monster.Position, d.Reach))]) is not { } spot)
            { result.Value = TacticResult.Pass; yield break; }
        context.Session.DeathNovaSteps++;
        // (The target by the fight's name for it; another by its kind.)
        var name = danger.Id == context.Session.Id ? context.Session.Name : danger.Class.ToString();
        yield return new RoutineMark($"stepping out of reach of the frost nova the dying {name} will cast");
        CombatLog.Line(_logger, $"{name} {danger.Id.Value} is cold enchanted at {danger.LifePercent}% life, {me.DistanceTo(danger.Position):0} away: out of its death nova's reach ({reach:0.0}) to {spot} first.");
        { result.Value = await _movement.MoveToAsync(spot, cancellationToken).ConfigureAwait(false) ? TacticResult.Handled : TacticResult.Pass; yield break; }
    }

    // (Six a fight: a pack of them all dying apart would otherwise keep her stepping instead of shooting.)
    // (Twelve: with the margin she no longer lands inside the reach and steps again for the same one.)
    private const int MostSteps = 12;

    // The walkable spot nearest her at that distance from the monster, round from the way straight away from it; within
    // her shot (RangedPositioning.CastRange) of it, so she shoots on from there.
    private static Point? Beyond(FightContext context, Point from, double distance, IReadOnlyList<(Point At, double Reach)> others)
    {
        var me = context.Player.Position;
        var away = Math.Atan2(me.Y - from.Y, me.X - from.X);
        if (me == from)
            away = 0;
        var grid = context.Grid;
        foreach (var turn in new[] { 0, 20, -20, 40, -40, 60, -60, 90, -90, 120, -120, 180 })
        {
            var angle = away + turn * Math.PI / 180;
            var spot = new Point(from.X + (int)Math.Round(Math.Cos(angle) * distance), from.Y + (int)Math.Round(Math.Sin(angle) * distance));
            if (grid.IsWalkable(spot) && spot.DistanceTo(from) <= Math.Max(RangedPositioning.CastRange, distance)
                && others.All(o => spot.DistanceTo(o.At) > o.Reach))
                return spot;
        }

        return null;
    }
}
