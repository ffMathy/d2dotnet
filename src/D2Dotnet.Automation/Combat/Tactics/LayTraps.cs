using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): a trapper's attack (TrapPlacement): the traps missing at the spot by the
// target laid there, then she waits nearby while they fight, the traps' hits counted as her attacks (the fight is not
// given up for "no shot" while they work). Only for a Trapper build; it comes before AttackTarget, which a trapper
// reaches only without a trap skill she can lay.
// Stage 69 (step 10) of the architecture's migration: the ILegacyFight seam retired; whether she has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>A trapper lays her traps by the target and waits nearby.</summary>
public sealed class LayTraps : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly GameReader _reader;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;

    /// <summary>Lays traps through <paramref name="cast"/>.</summary>
    /// <param name="reader">Her traps standing.</param>
    /// <param name="mana">Whether she has a skill's mana.</param>
    /// <param name="cast">The casts at the spot.</param>
    /// <param name="clock">The wait while the traps fight.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Her style and table (the built-in profiles when none is given).</param>
    public LayTraps(GameReader reader, SkillMana mana, SkillCast cast, IGameClock clock, IActivityReporter reporter, ILogger? logger = null,
        ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        (_reader, _mana, _cast, _clock, _reporter) = (reader, mana, cast, clock, reporter);
        _profiles = profiles ?? CharacterProfileProvider.Default;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 1650;

    /// <summary>How long she waits by her traps between looks (they fight; the fight's checks run between).</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(150);

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => Routines.Do("", cancellationToken => TryCore(context, result, cancellationToken));

    private async Task TryCore(FightContext context, StrongBox<TacticResult> result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var profile = _profiles.For(context.Player);
        if (profile.Style.Kind != CombatKind.Trapper)
            { result.Value = TacticResult.Pass; return; }
        var (player, target, session) = (context.Player, context.Target, context.Session);
        if (TrapPlacement.SkillFrom(profile.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Level > 0
                && _mana.CanCast(player, s, false) && _cast.CanSelect(player, s)) is not { } trap
            || TrapPlacement.Spot(player.Position, target.Position, context.Grid) is not { } spot)
            { result.Value = TacticResult.Pass; return; }
        // (Stage 49: as many as her style lays at a spot, the trap Assassin's two Wake of Fire traps.)
        var missing = TrapPlacement.Missing(trap, spot, _reader.ReadMonsters(), profile.Style.Traps);
        var name = SkillWords.Of(trap);
        if (missing > 0)
        {
            await Runner.Scope.MarkAsync($"laying {name} traps by the {session.Name}", cancellationToken).ConfigureAwait(false);
            var laid = 0;
            while (laid < missing && (await _cast.AtSpotAsync(player, spot, trap, "LayTraps", cancellationToken: cancellationToken).ConfigureAwait(false)))
                laid++;
            // (Stage 49: none laid, the cast refused: the attack's own rules, not an attack counted for nothing, fight after
            // fight.)
            if (laid == 0)
                { result.Value = TacticResult.Pass; return; }
            CombatLog.Line(_logger, $"{session.Name} {session.Id.Value}: {laid} {name} trap{(laid == 1 ? "" : "s")} laid by it.");
        }
        else if (TrapPlacement.HasAttackBesides(profile.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Level > 0
                     && _mana.CanCast(player, s, false) && _cast.CanSelect(player, s)))
        {
            // (Stage 49: her traps all laid, an attack besides them thrown while they work, the trap Assassin's Fire Blast
            // beside her Wake of Fire: AttackTarget's, whose choice leaves the traps out.)
            { result.Value = TacticResult.Pass; return; }
        }
        else
        {
            await Runner.Scope.MarkAsync($"waiting by her {name} traps while they hit the {session.Name}", cancellationToken).ConfigureAwait(false);
            await _clock.DelayAsync(Wait, "LayTraps", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        session.FirstCast ??= (_clock.Time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        { result.Value = TacticResult.Handled; return; }
    }
}
