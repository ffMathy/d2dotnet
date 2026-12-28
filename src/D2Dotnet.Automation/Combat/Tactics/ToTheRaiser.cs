using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// One to kill first (one that raises the others, or curses them), with its pack or a wall between or too far off: a hop to where it can be shot, clear of the
/// pack. Only a walk was thought of before, and a walk into a pack is not taken: in Tal Rasha's Tomb six fights with an
/// Unraveler ended with no shot at it, and it raised its Burning Dead meanwhile.
/// </summary>
public sealed class ToTheRaiser : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly RaiserReach _reach;
    private readonly IAttackStrategy _attack;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Which way each monster goes: one out of reach that comes to the character by itself is not hopped to (null: not asked).</summary>
    // (Talic, an Ancient with an aura, run up to them all the while: three hops towards them of 18 s, one of them to 9 from Korlic, who teleports, and struck there from 92 to
    // 56 % within 2 s; run4272 18:58:34-18:58:43, 27 December 2026.)
    public MonsterMotionTracker? Motion { get; init; }

    /// <summary>Whether the character holds cover from those that shoot at them: no hop out of it, which is into their lines again (null: never in cover).</summary>
    // (Behind a wall from four of the High Council at 71 % life, "holding it 5 s", and within the same second out again for a shot at one that heals the others: 73 % to 30 %, and
    // out of the game; run4308 04:46:16-04:46:20, 28 December 2026.)
    public Func<MainPlayer, bool>? InCover { get; init; }

    /// <summary>The ground a fight holds: no landing beyond it (null: none is held).</summary>
    public HeldGround? Ground { get; init; }

    // The hops one fight with it takes at most (it moves on, or another steps between again).
    private const int MostHops = 3;

    /// <summary>Hops through <paramref name="movement"/> to the landings of <paramref name="reach"/>.</summary>
    /// <param name="monsters">Which monsters raise others.</param>
    /// <param name="reach">Where it can be shot from.</param>
    /// <param name="attack">Whether their attack stops at the first it meets (a Meteor needs no free line).</param>
    /// <param name="movement">The hop.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    public ToTheRaiser(MonsterQueries monsters, RaiserReach reach, IAttackStrategy attack, IMovement movement, IActivityReporter reporter, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(reach);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _reach, _attack, _movement, _reporter) = (monsters, reach, attack, movement, reporter);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 950;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, raiser, grid, session) = (context.Player, context.Target, context.Grid, context.Session);
        // (Every one the target's choice puts first through this reach (MonsterQueries.KillFirstRank: makers, and those that curse
        // them), not only summoners: an Oblivion Knight 27 off was picked again and again, Approach would not walk to it with a
        // Doom Knight in range, and no hop was taken; cursed, 100 % to 57 %, the Chaos Sanctuary, run3588 22:46:40-22:46:43.)
        if (session.RaiserHops >= MostHops || _monsters.KillFirstRank(raiser) == 0 || _monsters.IsImmune(player, raiser) || _reach.ShotFrom(player, raiser, grid))
            return TacticResult.Pass;
        var inRange = player.Position.DistanceTo(raiser.Position) <= context.Reach && grid.IsLineClear(player.Position, raiser.Position, RangedPositioning.MissileHalfWidth);
        if (!inRange && Motion?.ComesCloser(raiser, player.Position) == true)
            return TacticResult.Pass;
        if (inRange && !_attack.StopsAtFirstHit(player, raiser) || InCover?.Invoke(player) == true || _reach.Landing(player, raiser, grid) is not { } to || Ground?.Allows(to) == false)
            return TacticResult.Pass;
        session.RaiserHops++;
        // (How far the nearest of the others was from the landing, as it was chosen and as the character stood on it: Lord De Seis's Doom Knights were 2 to 4
        // from the character right after one, chosen 7 clear of where they would be by then; run4042 00:09:48, 25 December 2026.)
        double Nearest() => _monsters.Enemies(to, 45).Where(m => m.Id != raiser.Id).Select(m => (double)m.Position.DistanceTo(to)).DefaultIfEmpty(45).Min();
        var nearest = Nearest();
        var why = _monsters.MakerRank(raiser) > 0 || _monsters.IsSummoner(raiser) ? "which raises the others" : MonsterQueries.SpreadsAura(raiser) && !_monsters.LaysCurses(raiser) ? "whose aura is on them"
            : _monsters.HealsOthers(raiser) && !_monsters.LaysCurses(raiser) ? "which heals the others" : "which curses them";
        await Steps.MarkAsync($"hopping to where the character can shoot {session.Said}, {why}", cancellationToken).ConfigureAwait(false);
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            return TacticResult.Pass;
        CombatLog.Line(_logger, $"Hopped to {to} for a shot at {session.Name} {session.Id.Value}, {why} ({(inRange ? "one of them stood between" : "it was out of reach")}, {player.Position.DistanceTo(raiser.Position):0} away): {to.DistanceTo(raiser.Position):0} from it now, the nearest other {nearest:0} from there before, {Nearest():0} on landing.");
        return TacticResult.Handled;
    }
}
