using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Frozen;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Out of the reach of a cold enchanted monster's death nova before it dies: a Frost Nova cast where it falls (the
/// <c>coldunique</c> missile), whose damage grows with the monster's level and hurts a lot in Hell. When one about to die
/// (its life at most <see cref="AboutToDieAt"/>%) is within the nova's reach of them, the character steps to the nearest walkable spot
/// beyond it, and shoots from there.
/// </summary>
/// <remarks>
/// The user, 17 December 2026: "for cold enchanted monsters, the character should make sure the character is outside of range of the cold ring
/// that spawns after the monster's death, before it dies". The reach is missiles.txt's: <c>coldunique</c> flies Vel 24 for
/// 14 frames, 24 × <see cref="ShotLead.SubtilesPerVelocity"/> × 14 / 25 ≈ 15.7 subtiles. Which missile a mod casts at death
/// is the game's code, not its tables (the Diablo Wiki's Cold Enchanted: "when killed, a monster with this attribute will
/// cast Frost Nova"; Fandom's Cold Enchanted page says the same). For a build that fights from afar only: a melee build
/// has to stand at the monster to strike it, and so does one whose casts reach only a few steps.
/// </remarks>
public sealed class DeathNovaDodge : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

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
    private UnitId? _toldStuck;

    /// <summary>A dodge over <paramref name="missiles"/>' reaches, moving with <paramref name="movement"/>.</summary>
    /// <param name="monsters">The monsters near them.</param>
    /// <param name="missiles">missiles.txt's rows (<see cref="Data.GameDatabase.Missiles"/>).</param>
    /// <param name="movement">How the character steps out.</param>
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

    /// <summary>A monster's life (percent) at which it counts as about to die: their next shots may kill it.</summary>
    // (40 was too late: their orbs and balls on their way kill from more, and the nova hit them too often, 17 December 2026.)
    public int AboutToDieAt { get; init; } = 60;

    /// <summary>
    /// Whether the character's next cast, with the shots on their way, may kill a monster under <see cref="AboutToDieAt"/>; null, or its answer null: not known, and that
    /// life alone says it is about to die.
    /// </summary>
    // (A Fire Ball took 8 % of a Venom Lord in Nightmare, and the character hopped away from their deaths at 60 % life, 24 times in 25 s and four of them in 4 s
    // without a cast, till the mana was gone; run4045 00:40:21-00:40:45, 25 December 2026.)
    public Func<MainPlayer, Monster, bool?>? NextCastKills { get; init; }

    /// <summary>What <see cref="NextCastKills"/> goes by, for the log (null: not said).</summary>
    public Func<MainPlayer, Monster, string>? Weighed { get; init; }

    /// <summary>The subtiles kept beyond the nova's reach (the monster moves; so does the character while it is cast).</summary>
    // (2 left their 15 away of a 15.7 reach: the monster walks after them and a teleport lands a few subtiles off, and the character
    // stepped six times for one Horror in a second, 17 December 2026.)
    public double Margin { get; init; } = 6;

    /// <summary>How far a missile flies: its speed (subtiles a second) times its life (frames, 25 a second).</summary>
    /// <param name="missile">The missile.</param>
    public static double ReachOf(MissileInfo missile)
    {
        ArgumentNullException.ThrowIfNull(missile);
        return CastReach.FlightOf(missile.Velocity, missile.Frames);
    }

    /// <summary>The reach of the nova <paramref name="mod"/>'s monsters cast where they die; null when none.</summary>
    /// <param name="mod">The mod.</param>
    public double? ReachOf(MonsterMod mod) => _reach.TryGetValue(mod, out var reach) ? reach : null;

    /// <inheritdoc/>
    public int Order => 150;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        // (Nor for one whose casts reach a few steps only: from beyond the nova they never reach the dying one. A Druid with Tornado ran from one
        // cold enchanted Fallen of Baal's first wave for 10 of 21 seconds, a single cast in them, while the mercenary died alone with the pack;
        // run4092 13:15:28-13:15:49, 25 December 2026.)
        if (_reach.Count == 0 || CastReach.FromCloseBy(context.Reach))
            return TacticResult.Pass;
        var me = context.Player.Position;
        // Every one about to die whose nova would reach them (the target or ones beside it), the nearest first: the spot the character
        // steps to is beyond them all.
        var dying = _monsters.Enemies(me, 30)
            .Where(m => m.LifePercent is { } life && life <= AboutToDieAt && m.Mods.Any(mod => _reach.ContainsKey((MonsterMod)mod))
                && NextCastKills?.Invoke(context.Player, m) != false)
            .Select(m => (Monster: m, Reach: m.Mods.Select(mod => ReachOf((MonsterMod)mod) ?? 0).DefaultIfEmpty(0).Max()))
            .Where(d => d.Reach > 0)
            .ToList();
        var (danger, reach) = dying.Where(d => me.DistanceTo(d.Monster.Position) <= d.Reach)
            .OrderBy(d => me.DistanceTo(d.Monster.Position))
            .FirstOrDefault();
        if (danger is null || context.Session.DeathNovaSteps >= MostSteps)
            return TacticResult.Pass;
        // (On foot one step, then a cast: a monster that keeps up is within the nova's reach again after every step. A trapper ran from a Dark Hunter at 3 % life eleven times in
        // 15 s, full mana and not a trap laid, others shooting at them; run4415 09:49:44-09:50:00, 29 December 2026.)
        var blinks = _movement.Can(MobilityKind.Blink, new MoveContext(context.Player));
        if (!blinks && context.Session.AttacksAtDeathNovaStep == context.Session.Attacks)
            return TacticResult.Pass;
        // (Never to where more of the others stand: from three Storm Casters at the Chaos Sanctuary's door the character stepped on into
        // it twice, 48 steps, and stood among thirteen, 84 % to 40 % and out of the game; run3879 22:28:21 to 22:28:31, 22 December 2026.)
        var round = _monsters.Enemies(me, CrowdSeen).Where(m => dying.All(d => d.Monster.Id != m.Id)).Select(m => m.Position).ToList();
        // (On foot, a spot the character is at soon: not one across a ravine, the long way round.)
        if (Beyond(context.Grid, me, danger.Position, reach + Margin, context.Reach, [.. dying.Select(d => (d.Monster.Position, d.Reach))], round,
                onFoot: !blinks) is not { } spot)
        {
            // (Told once a monster: a unique Venom Lord's nova took half of Osmund's life from 12 off, and the log said nothing of it; run4589 12:24:54, 31 December 2026.)
            if (_toldStuck != danger.Id)
            {
                _toldStuck = danger.Id;
                CombatLog.Line(_logger, $"No way out of the death nova's reach of {danger.Class} {danger.Id.Value} ({danger.LifePercent}% life, {me.DistanceTo(danger.Position):0} away, {round.Count} others about).");
            }

            return TacticResult.Pass;
        }

        context.Session.DeathNovaSteps++;
        context.Session.AttacksAtDeathNovaStep = context.Session.Attacks;
        // (The target by the fight's name for it; another by its kind.)
        var name = danger.Id == context.Session.Id ? context.Session.Name : danger.Class.ToString();
        await Steps.MarkAsync($"stepping out of reach of the frost nova the dying {name} will cast", cancellationToken).ConfigureAwait(false);
        CombatLog.Line(_logger, $"{name} {danger.Id.Value} is cold enchanted at {danger.LifePercent}% life, {me.DistanceTo(danger.Position):0} away: out of its death nova's reach ({reach:0.0}) to {spot} first{(Weighed is { } weighed ? $" ({weighed(context.Player, danger)})" : "")}.");
        // (A teleport, or a run straight there that ends where something stands in the way; and then no more of it in this fight: the ones in
        // the way are to be killed. A walk along the paths pushed on among nine monsters of the Frozen River for 32, 6 and 23 s, not a spear
        // cast at full mana and five rejuvenation potions drunk; run3933 17:12:05-17:13:13, 23 December 2026.)
        if (await _movement.MoveAsync(new MoveRequest(spot) { Quick = true, Straight = true }, cancellationToken).ConfigureAwait(false) is not null)
        {
            CombatLog.Line(_logger, $"Stepped out for the nova of {name} {danger.Id.Value}: {(_monsters.OffNow(danger.Id) is { } off ? $"now {off:0} off{(off <= reach ? ", still within its reach" : "")}{(!blinks && _monsters.KeepsUp(danger, context.Player) ? ", as fast as the character" : "")}" : "dead or out of sight by now")}.");
            return TacticResult.Handled;
        }

        CombatLog.Line(_logger, $"The way out of the nova's reach is blocked: {name} {danger.Id.Value} is fought from here.");
        context.Session.DeathNovaSteps = MostSteps;
        return TacticResult.Pass;
    }

    // (Six a fight: a pack of them all dying apart would otherwise keep them stepping instead of shooting.)
    // (Twelve: with the margin the character no longer lands inside the reach and steps again for the same one.)
    private const int MostSteps = 12;

    // How far off the others are looked at: a nova's reach and the margin past it, and a fight's range beyond that.
    private const int CrowdSeen = 45;

    // The walkable spot nearest them at that distance from the monster, round from the way straight away from it; within
    // their shot (FightContext.Reach) of it, so the character shoots on from there, and with no more of the crowd in a fight's range
    // than where the character stands.
    internal static Point? Beyond(MapGrid grid, Point me, Point from, double distance, double shot, IReadOnlyList<(Point At, double Reach)> others,
        IReadOnlyList<Point> crowd, bool onFoot)
    {
        int About(Point p) => crowd.Count(c => p.DistanceTo(c) <= ThreatTracker.FightRange);
        var here = About(me);
        var away = Math.Atan2(me.Y - from.Y, me.X - from.X);
        if (me == from)
            away = 0;
        foreach (var turn in new[] { 0, 20, -20, 40, -40, 60, -60, 90, -90, 120, -120, 180 })
        {
            var angle = away + turn * Math.PI / 180;
            var spot = new Point(from.X + (int)Math.Round(Math.Cos(angle) * distance), from.Y + (int)Math.Round(Math.Sin(angle) * distance));
            if (grid.IsWalkable(spot) && spot.DistanceTo(from) <= Math.Max(shot, distance)
                && others.All(o => spot.DistanceTo(o.At) > o.Reach) && About(spot) <= here && (!onFoot || ShortWalk.To(grid, me, spot) is not null))
                return spot;
        }

        return null;
    }
}
