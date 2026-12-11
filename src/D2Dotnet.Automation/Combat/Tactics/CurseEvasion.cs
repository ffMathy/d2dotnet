using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of docs/architecture.md: the curse's rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its
// comments; when the curse came is this tactic's (the bot's _cursedSince, section 8.3), kept across fights as it was. The
// curses are the survival policy's (DefaultSurvivalPolicy.DangerousCurses, as Bot.DangerousCurses was), the town the
// act's (as the Traveler's Town reads it), the time the clock's. Stage 41: the hops away are blinks of the movement's
// (IMovement.Can(Blink) fleeing, then Move with only a blink, no walk after it as before), not a Teleport by name.

/// <summary>
/// Cursed with one that multiplies what she takes: out of reach by Teleport and no casting until it wears off (up to
/// 12 s, 8 hops a fight); without Teleport or the mana for it, the fight goes on.
/// </summary>
public sealed class CurseEvasion : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly HazardService _hazards;
    private readonly ILegacyCombat _combat;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly IGameClock _clock;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private DateTime _cursedSince = DateTime.MinValue;

    /// <summary>Waits out or teleports away from a dangerous curse.</summary>
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="hazards">The fire on the ground (not hopped into).</param>
    /// <param name="combat">The act (its town).</param>
    /// <param name="movement">The blink away (a teleport) and whether she can.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The curse's time, and the wait.</param>
    /// <param name="logger">The log lines.</param>
    public CurseEvasion(MonsterQueries monsters, HazardService hazards, ILegacyCombat combat, IMovement movement, IActivityReporter reporter,
        IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(combat);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _hazards, _combat, _movement, _reporter, _clock, _time) = (monsters, hazards, combat, movement, reporter, clock, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 400;

    /// <summary>When the curse on her came (DateTime.MinValue when none is).</summary>
    public DateTime CursedSince => _cursedSince;

    private void Log(string line) => CombatLog.Line(_logger, line);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    private AreaId Town => _combat.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var player = context.Player;
        var (id, name) = (session.Id, session.Name);
        // Cursed with one that multiplies what she takes (the Oblivion Knights' Lower Resist, Amplify Damage and
        // Decrepify: her resistances below zero, physical damage doubled): out of reach by Teleport and no casting
        // until it wears off (up to 12 s a fight, 8 hops); without Teleport or the mana for it, the fight goes on.
        // (One window per curse, not per fight: Lower Resist lasts long, and fight after fight of hops at 25% mana
        // got nothing killed in the Chaos Sanctuary.)
        if (player.States.Where(DefaultSurvivalPolicy.DangerousCurses.Contains).ToList() is { Count: > 0 } curses && player.Area != Town)
        {
            if (_cursedSince == DateTime.MinValue)
                _cursedSince = Now();
            if (Now() - _cursedSince < TimeSpan.FromSeconds(12))
            {
                var closeBy = _monsters.Enemies(player.Position, 14).ToList();
                if (closeBy.Count == 0)
                {
                    _reporter.Step = $"waiting out {string.Join(", ", curses)} (fighting {name} {id.Value})";
                    (session.LastAttackAt, session.Started) = (Now(), session.Attacks == 0 ? Now() : session.Started);
                    await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "Fight", cancellationToken: cancellationToken).ConfigureAwait(false);
                    return TacticResult.Handled;
                }

                var grid = context.Grid;
                if (session.CurseHops < 8 && _movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true))
                    && _monsters.Enemies(player.Position, 40).ToList() is var curseRing
                    && grid.FindPathTo(player.Position, p => curseRing.All(m => p.DistanceTo(m.Position) >= 16) && !HazardService.InFire(p, _hazards.GroundFire()), maxLength: 35) is { Count: > 1 } safe)
                {
                    session.CurseHops++;
                    Log($"Cursed ({string.Join(", ", curses)}) with {closeBy.Count} monsters within 14: teleporting away until it wears off.");
                    _reporter.Step = $"teleporting away from {string.Join(", ", curses)}";
                    // (A hop reaches about 18 steps: the path's 30th step left her where she stood, half the time.)
                    await _movement.MoveAsync(new MoveRequest(safe[Math.Min(safe.Count - 1, 18)]) { Only = MobilityKind.Blink, Quick = true, Fleeing = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
                    (session.LastAttackAt, session.Started) = (Now(), session.Attacks == 0 ? Now() : session.Started);
                    return TacticResult.Handled;
                }
            }
        }
        else if (_cursedSince != DateTime.MinValue)
        {
            Log($"The curse has worn off after {(Now() - _cursedSince).TotalSeconds:F0} s: fighting again.");
            _cursedSince = DateTime.MinValue;
        }

        return TacticResult.Pass;
    }
}
