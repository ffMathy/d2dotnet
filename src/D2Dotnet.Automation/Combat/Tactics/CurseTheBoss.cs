using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>The build's curse for a boss (<see cref="CharacterProfile.BossCurse"/>) laid on a named one or an act boss whenever it does not lie on it.</summary>
// (The Necromancer's Iron Maiden: the boss's own blows at the golem beside it come back on it. "To fight Act bosses in Normal difficulty,
// curse them with Iron Maiden"; maxroll.gg/d2/guides/necromancer-leveling, read 23 December 2026.)
public sealed class CurseTheBoss : IFightTactic
{
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private (UnitId Id, DateTimeOffset At) _last;

    /// <summary>
    /// The least time between two casts at one boss: a cap for one that takes no curse, under the 12 s a curse lasts at its first level
    /// (skills.txt: 300 frames), so that one run out is seen in the boss's states and laid again.
    /// </summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    /// <summary>Lays the curse through <paramref name="cast"/>.</summary>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which curse, and from which level.</param>
    /// <param name="clock">The time of the last cast.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public CurseTheBoss(SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_mana, _cast, _profiles, _time, _steps) = (mana, cast, profiles, clock.Time, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    // (After the summon beside the boss, 580: a curse of returned blows needs someone struck.)
    public int Order => 590;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, boss) = (context.Player, context.Target);
        if (_profiles.For(player).BossCurse is not { } curse || player.Level < curse.From
            || boss.Type != MonsterType.SuperUnique && !DefaultSurvivalPolicy.ActBosses.Contains(boss.Class)
            || boss.States.Contains(curse.State)
            || _last.Id == boss.Id && _time.GetUtcNow() - _last.At < Every
            || player.Position.DistanceTo(boss.Position) > SummonAtTheBoss.Within
            || !_mana.CanCast(player, curse.Skill) || !_cast.CanSelect(player, curse.Skill))
            return TacticResult.Pass;
        var name = SkillWords.Of(curse.Skill);
        await _steps.MarkAsync($"cursing {context.Session.Said} with {name}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtUnitAsync(player, boss, curse.Skill, "CurseTheBoss", cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        _last = (boss.Id, _time.GetUtcNow());
        CombatLog.Line(_logger, $"{name} cast on {boss.Class} at {boss.LifePercent}% of its life (states on it before: [{string.Join(", ", boss.States)}]).");
        return TacticResult.Handled;
    }
}
