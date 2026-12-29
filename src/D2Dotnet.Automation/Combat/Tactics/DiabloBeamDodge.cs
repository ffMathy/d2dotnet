using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: Diablo's rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its comments.
// How fast their life falls is the survival check's VitalsHistory (stage 25), read through it (section 8.3), the time the
// clock's. Stage 41: the dodge is a blink of the movement's (IMovement.Can(Blink), then Move with only a blink), not a
// Teleport asked of the seam by name.
// Stage 69 (step 10): the ILegacyFight seam retired; the picture is the ProofTrail's (Bot.Proof forwarded to it).

/// <summary>Diablo's Red Lightning Hose: the moment they cast it, or when the character's life falls fast near them, sideways off their line: a teleport, else a few steps.</summary>
public sealed class DiabloBeamDodge : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly HazardService _hazards;
    private readonly VitalsHistory _vitals;
    private readonly ProofTrail _proof;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Dodges Diablo's beam when <paramref name="vitals"/> shows their life falling fast.</summary>
    /// <param name="hazards">The fire on the ground (not landed in).</param>
    /// <param name="vitals">Their life of the last seconds.</param>
    /// <param name="proof">The picture in the trail.</param>
    /// <param name="movement">The blink aside (a teleport) and whether the character can.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The pace of the dodges.</param>
    /// <param name="logger">The log lines.</param>
    public DiabloBeamDodge(HazardService hazards, VitalsHistory vitals, ProofTrail proof, IMovement movement, IActivityReporter reporter,
        IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(vitals);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_hazards, _vitals, _proof, _movement, _reporter, _time) = (hazards, vitals, proof, movement, reporter, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Where their own town portal stands here (null: none known): on foot, a spot beside it goes before any other.</summary>
    public Func<AreaId, Point?>? Portal { get; init; }

    /// <inheritdoc/>
    // (Before the share of a boss's life, ShareOfABossFirst: cast on at Diablo through their lightning, the character lost two thirds of their life; run4042.)
    public int Order => 540;

    // The mode of a monster's cast; Diablo's lightning alone is cast in it (monstats.txt: Skill1 DiabLight, Sk1mode SC).
    private const int Casting = 7;

    /// <summary>Whether <paramref name="monster"/> is Diablo, breathing their lightning.</summary>
    internal static bool Breathes(Monster monster) => IsDiablo(monster.Class) && monster.Mode == Casting;

    internal static bool IsDiablo(MonsterId who) => who is MonsterId.Diablo or MonsterId.DiabloClone or MonsterId.UberDiablo;

    private void Log(string line) => CombatLog.Line(_logger, line);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var player = context.Player;
        var monster = context.Target;
        var (id, name) = (session.Id, session.Name);
        // Diablo's Red Lightning Hose: a beam along the line from them to them that takes most of their life in two
        // seconds (76% to 24% in four, standing in it). When their life falls fast near them, a teleport sideways, off
        // that line (not along it, where the beam still reaches): 6 or more from the line, 14 to 24 from them.
        // (On foot too, a few steps aside: without Teleport the character stood in it, the red lightning taking 83 % to 34 % in 2 s, and
        // every try at Diablo ended with them at 14 % to 39 %, Sereth (an Amazon), run3778-3779 12:22-12:59, 21 December 2026.
        // The guides: "keep circling the boss", the hose goes where they face; SegmentNext's and Gamer Guides' Diablo guides.)
        var blink = _movement.Can(MobilityKind.Blink, new MoveContext(player));
        var aSide = blink ? 22 : 10;
        // (On foot only for one who shoots from 14 or more, as the spots aside are: a melee build fights them at their side.)
        var farthest = blink ? 24 : Math.Min(24, context.Reach);
        // As they begin to cast it, not once the life is lost: all 16 of the big blows Diablo struck in runs 39xx to 4042 came in this mode, 40 to 66 % of
        // the character's life within a second. Once a cast: from off the line the character shoots on.
        var casts = Breathes(monster);
        // One whose spell reaches a few steps only stays beside them, and goes round to their flank: the beam runs on the way it was cast.
        // (From 3 away it struck all the same: 76 % to 36 %, the Oak Sage dead in it, and the character on the way to the portal through it; run4396 02:51:12, 29 December 2026.)
        var inside = !blink && CastReach.GoesInside(context.Reach, monster);
        if (!casts)
            session.BeamDodged = false;
        var begins = casts && !session.BeamDodged;
        // Off the line from Diablo to them, in range with a clear shot, and out of the fire.
        bool OffTheLine(Point p, Maps.MapGrid ground, IReadOnlyList<Point> burning) => inside
            ? HazardService.FromRay(monster.Position, player.Position, p) >= 3 && p.DistanceTo(monster.Position) is >= 2 and <= CastReach.InsideTheBeam
                && p.DistanceTo(player.Position) >= 4 && !HazardService.InFire(p, burning)
            : HazardService.FromRay(monster.Position, player.Position, p) >= 6
            && p.DistanceTo(monster.Position) >= 14 && p.DistanceTo(monster.Position) <= farthest && p.DistanceTo(player.Position) <= aSide
            && !HazardService.InFire(p, burning) && ground.IsLineClear(p, monster.Position, RangedPositioning.MissileHalfWidth);
        if (IsDiablo(monster.Class) && (blink || inside || context.Reach >= 14) && session.BeamDodges < 30 && (begins || !inside && Now() - session.LastBeamDodge > TimeSpan.FromSeconds(1))
            && player.Position.DistanceTo(monster.Position) <= 40
            && (begins || _vitals.Seen.Where(l => Now() - l.At <= TimeSpan.FromMilliseconds(1000)).Select(l => l.Life)
                .DefaultIfEmpty(0).Max() - (player.LifePercent ?? 100) >= 6)
            && context.Grid is var grid
            // (Read once: asked for each spot of the search, it read all the game's missiles again for every one.)
            && _hazards.GroundFire() is var fire
            && (blink ? null : Portal?.Invoke(player.Area)) is var portal
            && ((portal is { } home ? grid.FindPathTo(player.Position, p => p.DistanceTo(home) <= BossKite.BesidePortal && OffTheLine(p, grid, fire), maxLength: 20) : null)
                ?? grid.FindPathTo(player.Position, p => OffTheLine(p, grid, fire), maxLength: 40)) is { Count: > 1 } aside)
        {
            session.BeamDodges++;
            session.BeamDodged = casts;
            session.LastBeamDodge = Now();
            var lost = _vitals.HighestWithin(Now(), TimeSpan.FromSeconds(3), 0) - (player.LifePercent ?? 100);
            Log($"Diablo's lightning{(begins ? ", as they cast it" : "")}: life {player.LifePercent}% (down {lost} lately): {(blink ? "teleporting" : "walking")} aside to {aside[^1]}, {HazardService.FromRay(monster.Position, player.Position, aside[^1]):F0} off their line.");
            await Steps.MarkAsync($"out of {name}'s lightning", cancellationToken).ConfigureAwait(false);
            if (session.BeamDodges == 1)
                _proof.Proof("out of Diablo's lightning", log: true);
            if (blink)
                await _movement.MoveAsync(new MoveRequest(aside[^1]) { Only = MobilityKind.Blink, Quick = true, Fleeing = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
            else
                await _movement.EscapeAsync(aside[^1], cancellationToken: cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }
}
