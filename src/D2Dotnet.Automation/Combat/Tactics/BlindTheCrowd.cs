using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>The build's blinding (<see cref="CharacterProfile.CrowdBlind"/>) cast when many monsters shoot or come at the character from beyond arm's length.</summary>
// (Kessra's traps do nothing to a Dark Archer, immune to lightning, and their mercenary nothing to a Ghost, immune to blows; fourteen of both threw them off the
// Countess's floor four times in two minutes, none of them killed: run4419 10:24:27-10:25:33, 29 December 2026. Cloak of Shadows stops "their attacks and casts unless
// they are in melee range", archers "cannot fire", and most "stop moving ... until you get close"; not champions, uniques and bosses:
// diablo2.wiki.fextralife.com/Cloak+of+Shadows, read that day.)
public sealed class BlindTheCrowd : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private DateTimeOffset _last;

    /// <summary>How far off a monster counts, and how many of them that see are worth the cast.</summary>
    // (Within the 30 subtiles of the skill's table, skills.txt's aurarangecalc.)
    public const int Within = 20, Crowd = 4;

    /// <summary>The least time between two casts: what the blinding lasts at its first level (skills.txt: 200 frames), a cap for a crowd that does not take it.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(8);

    /// <summary>Blinds through <paramref name="cast"/>.</summary>
    /// <param name="monsters">The enemies near the character.</param>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which skill, and from which level.</param>
    /// <param name="clock">The time of the last cast.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public BlindTheCrowd(MonsterQueries monsters, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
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
    // (Before the stun of those at arm's length, 555: those further off are more, and it lasts longer.)
    public int Order => 552;

    // Those it can blind that still see: not champions, uniques and bosses, and not those at arm's length, who strike blind too, unless the character is about to go away from them: they
    // do not come after. (Out of their portal with six at arm's length, "none to blind": 1,162 life to 636 in 3 s before the first Cloak of Shadows; run4443 16:44:06-16:44:09, 29 December 2026.)
    internal static List<Monster> Seeing(MonsterQueries monsters, Point from, StateId blinded, bool goingOn = false, int within = Within) =>
        [.. monsters.Enemies(from, within).Where(m => Takes(m) && (goingOn || m.Position.DistanceTo(from) > StunTheCrowd.Close) && !m.States.Contains(blinded))];

    private static bool Takes(Monster m) => m.Type is MonsterType.Normal or MonsterType.Minion && !DefaultSurvivalPolicy.ActBosses.Contains(m.Class);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await BlindAsync(context.Player, goingOn: false, cancellationToken).ConfigureAwait(false) ? TacticResult.Handled : TacticResult.Pass;
    }

    /// <summary>Whether enough of those about see, and the character can blind them now.</summary>
    /// <param name="player">The character, as just read.</param>
    /// <param name="goingOn">Whether they go away from those about, not on fighting them: those at arm's length count as well then.</param>
    public bool IsWanted(MainPlayer player, bool goingOn)
    {
        ArgumentNullException.ThrowIfNull(player);
        return CanTake(player, goingOn, Within);
    }

    // A crowd seen ahead on a run is blinded as they come within reach: this much further off, some two seconds' run.
    private const int StepsOn = 10;

    /// <summary>Whether a pack ahead of a character who goes on past it is blinded in a few steps: each of them takes it, they are a crowd with those beside them, and the character can cast it now.</summary>
    /// <param name="player">The character, as just read.</param>
    /// <param name="pack">Who stands in the way.</param>
    public bool IsWantedSoon(MainPlayer player, IReadOnlyList<Monster> pack)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(pack);
        return pack.All(Takes) && CanTake(player, goingOn: true, Within + StepsOn);
    }

    private bool CanTake(MainPlayer player, bool goingOn, int within) =>
        _profiles.For(player).CrowdBlind is { } blind && player.Level >= blind.From && _time.GetUtcNow() - _last >= Every
        && Seeing(_monsters, player.Position, blind.State, goingOn, within).Count >= Crowd && _mana.CanCast(player, blind.Skill) && _cast.CanSelect(player, blind.Skill);

    /// <summary>Blinds those about when they are enough, in a fight or as the character comes out of a portal among them; true when it was cast.</summary>
    /// <param name="player">The character, as just read.</param>
    /// <param name="goingOn">Whether they go away from those about, not on fighting them: those at arm's length count as well then.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public async ValueTask<bool> BlindAsync(MainPlayer player, bool goingOn, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!IsWanted(player, goingOn) || _profiles.For(player).CrowdBlind is not { } blind || Seeing(_monsters, player.Position, blind.State, goingOn) is not { Count: > 0 } crowd)
            return false;
        var at = crowd.MinBy(m => m.Position.DistanceTo(player.Position))!;
        var name = SkillWords.Of(blind.Skill);
        await _steps.MarkAsync($"blinding the {crowd.Count} monsters about with {name}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtUnitAsync(player, at, blind.Skill, "BlindTheCrowd", cancellationToken).ConfigureAwait(false))
            return false;
        _last = _time.GetUtcNow();
        CombatLog.Line(_logger, $"{name} cast: {crowd.Count} that could see within {Within} of them (life {player.LifePercent}%).");
        return true;
    }
}
