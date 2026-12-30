using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>The build's stun for a crowd (<see cref="CharacterProfile.CrowdStun"/>) cast at those at arm's length once they hem the character in.</summary>
// (Kessra's five traps stood and nine monsters hit them at arm's length while the character waited 3.3 s for a trap to run out: 100 % of
// their life and two rejuvenation potions gone in 4 s, out of the game; run4099 16:00:04-16:00:08, 25 December 2026. "If you are
// overwhelmed by the sheer amount of enemies": Mind Blast; maxroll.gg/d2/guides/lightning-sentry-assassin, read that day.)
public sealed class StunTheCrowd : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private DateTimeOffset _last;

    // The stun whose hold on the champions and the named monsters in its reach is to be looked at, for the log alone: no guide says whether it holds one of them (30 December 2026).
    private StateId? _lookAtNamed;
    private static readonly TimeSpan Settles = TimeSpan.FromMilliseconds(40);

    /// <summary>How near a monster counts, and how many of them, not stunned yet, hem the character in: a champion counts for two.</summary>
    // (Two champion Abyss Knights at 3 and 4 took 48 % of Kessra's life in 2 s: run4099 16:01:43, 25 December 2026.)
    public const int Close = 5, Crowd = 3;

    /// <summary>
    /// The least time between two casts: a cap for a crowd that takes no stun, the 2 s the stun lasts at its first level (Mind Blast's,
    /// Fextralife); one that ran out is seen in the monsters' states.
    /// </summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    // How near one another those are that one cast is counted to stun.
    private const int Together = 4;

    /// <summary>Stuns through <paramref name="cast"/>.</summary>
    /// <param name="monsters">The enemies near the character.</param>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which stun, and from which level.</param>
    /// <param name="clock">The time of the last cast.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public StunTheCrowd(MonsterQueries monsters, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_monsters, _mana, _cast, _profiles, _time, _steps) = (monsters, mana, cast, profiles, clock.Time, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    // (After a hop right out of the crowd, 550, for those that can.)
    public int Order => 555;

    internal static List<Monster> AtArmsLength(MonsterQueries monsters, Point from, StateId stunned) =>
        [.. monsters.Enemies(from, Close).Where(m => m.Type is not (MonsterType.Unique or MonsterType.SuperUnique)
            && !DefaultSurvivalPolicy.ActBosses.Contains(m.Class) && !m.States.Contains(stunned))];

    // (One whose blow takes a tenth of their life is a crowd alone: an extra strong Pit Lord and its leader, 4 off, took 87 % of Kessra's life in 14 s, the character standing by
    // the traps for 5 s of them without a cast, no Mind Blast for one; run4476 00:50:14-00:50:26, 30 December 2026.)
    internal static bool HemsIn(IEnumerable<Monster> crowd, MonsterQueries monsters, MainPlayer player) =>
        crowd.Sum(m => monsters.StrikesHard(player, m) ? Crowd : m.Type == MonsterType.Champion ? 2 : 1) >= Crowd;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        LookAtNamed(context.Player);
        return await CastAsync(context.Player, Every, cancellationToken).ConfigureAwait(false) ? TacticResult.Handled : TacticResult.Pass;
    }

    // Says, once after each cast, which champions and uniques beside the character the stun holds and which it does not.
    // (Looked at from 200 ms on, a step back was always there first, and nothing was ever said; run4485, 30 December 2026.)
    private void LookAtNamed(MainPlayer player)
    {
        if (_lookAtNamed is not { } stunned || _time.GetUtcNow() - _last < Settles)
            return;
        _lookAtNamed = null;
        if (_time.GetUtcNow() - _last > Every)
            return;
        foreach (var named in _monsters.Enemies(player.Position, Together).Where(m => m.Type is MonsterType.Champion or MonsterType.Unique or MonsterType.SuperUnique))
            CombatLog.Line(_logger, $"{(_time.GetUtcNow() - _last).TotalMilliseconds:F0} ms after the stun the {(named.Type == MonsterType.Champion ? "champion" : "unique")} {named.Class} {named.Position.DistanceTo(player.Position):F0} off is {(named.States.Contains(stunned) ? "" : "not ")}stunned, in mode {named.Mode}.");
    }

    /// <summary>
    /// Holds those who hem the character in: true when they stand stunned, by a cast now or by the last one. False when nobody hems the character in, or they
    /// cannot be stunned.
    /// </summary>
    /// <param name="player">The character, as just read.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public async Task<bool> HoldAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_profiles.For(player).CrowdStun is not { } stun)
            return false;
        var free = AtArmsLength(_monsters, player.Position, stun.State);
        // (Those who come up after the last cast are held by another at once: a second after one that held four, sixteen about, the walk clear of them and a portal passed by for them
        // took 57 % to 9 % of Kessra's life; run4487 03:16:51-03:16:54, 30 December 2026.)
        return HemsIn(free, _monsters, player) ? await CastAsync(player, Settles, cancellationToken).ConfigureAwait(false)
            : HemsIn(_monsters.Enemies(player.Position, Close).Where(m => m.States.Contains(stun.State)).Concat(free), _monsters, player);
    }

    private async Task<bool> CastAsync(MainPlayer player, TimeSpan since, CancellationToken cancellationToken)
    {
        if (_profiles.For(player).CrowdStun is not { } stun || player.Level < stun.From || _time.GetUtcNow() - _last < since
            // (Act bosses and named monsters are not counted: a stun does not hold them.)
            || AtArmsLength(_monsters, player.Position, stun.State) is var crowd && !HemsIn(crowd, _monsters, player)
            || !_mana.CanCast(player, stun.Skill) || !_cast.CanSelect(player, stun.Skill))
            return false;
        var at = crowd.MaxBy(m => crowd.Count(o => o.Position.DistanceTo(m.Position) <= Together))!;
        var name = SkillWords.Of(stun.Skill);
        await _steps.MarkAsync($"stunning the {crowd.Count} round them with {name}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtUnitAsync(player, at, stun.Skill, "StunTheCrowd", cancellationToken).ConfigureAwait(false))
            return false;
        (_last, _lookAtNamed) = (_time.GetUtcNow(), stun.State);
        CombatLog.Line(_logger, $"{name} cast at {at.Class}: {crowd.Count} not stunned within {Close} of them (life {player.LifePercent}%).");
        return true;
    }
}
