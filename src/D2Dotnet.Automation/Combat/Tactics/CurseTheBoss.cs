using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The build's curse for a boss (<see cref="CharacterProfile.BossCurse"/>) laid on a named one or an act boss whenever it does not lie on it; of
/// several, on those near the character first.
/// </summary>
// (The Necromancer's Iron Maiden: the boss's own blows at the golem beside it come back on it. "To fight Act bosses in Normal difficulty,
// curse them with Iron Maiden"; maxroll.gg/d2/guides/necromancer-leveling, read 23 December 2026.)
public sealed class CurseTheBoss : IFightTactic
{
    private readonly GameReader _reader;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private readonly List<(UnitId Id, DateTimeOffset At)> _last = [];

    /// <summary>
    /// The least time between two casts at one boss: a cap for one that takes no curse, under the 12 s a curse lasts at its first level
    /// (skills.txt: 300 frames), so that one run out is seen in the boss's states and laid again.
    /// </summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    /// <summary>Lays the curse through <paramref name="cast"/>.</summary>
    /// <param name="reader">The other bosses about.</param>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which curse, and from which level.</param>
    /// <param name="clock">The time of the last cast.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public CurseTheBoss(GameReader reader, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_reader, _mana, _cast, _profiles, _time, _steps) = (reader, mana, cast, profiles, clock.Time, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    // (After the summon beside the boss, 580: a curse of returned blows needs someone struck.)
    public int Order => 590;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        static bool Named(Monster m) => m.Type == MonsterType.SuperUnique || DefaultSurvivalPolicy.ActBosses.Contains(m.Class);
        var player = context.Player;
        if (_profiles.For(player).BossCurse is not { } curse || player.Level < curse.From || !Named(context.Target))
            return TacticResult.Pass;
        _last.RemoveAll(l => _time.GetUtcNow() - l.At >= Every);
        if (SummonAtTheBoss.Pressing(_reader, context, Named).FirstOrDefault(m => !m.States.Contains(curse.State) && _last.All(l => l.Id != m.Id)) is not { } boss
            || player.Position.DistanceTo(boss.Position) > context.Reach
            || !_mana.CanCast(player, curse.Skill) || !_cast.CanSelect(player, curse.Skill))
            return TacticResult.Pass;
        var name = SkillWords.Of(curse.Skill);
        await _steps.MarkAsync($"cursing {(boss.Id == context.Target.Id ? context.Session.Said : NameWords.Of(boss.Class.ToString()))} with {name}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtUnitAsync(player, boss, curse.Skill, "CurseTheBoss", cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        _last.Add((boss.Id, _time.GetUtcNow()));
        CombatLog.Line(_logger, $"{name} cast on {boss.Class} at {boss.LifePercent}% of its life (states on it before: [{string.Join(", ", boss.States)}]).");
        return TacticResult.Handled;
    }
}
