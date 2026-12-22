using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the check of Bot.Fight's loop between the fire and the curse (Bot.Fight.cs), moved
// verbatim. Not one of the plan's named tactics: it ends the fight where the loop ended it, so it is one of the chain, in
// the same place.
//
// Stage 43: what is done with the immune target is the IImmunityPolicy's (the profile's ImmunityFallback): a skill cast
// at it (a secondary attack, or a curse once a fight), left to the mercenary, or left alone as before. Without a policy,
// or with the built-in profiles (all skip), the fight ends as it did.

/// <summary>A target none of their attacks hurts: the immunity's plan, else the fight ends ("immune to every attack").</summary>
public sealed class ImmuneTarget : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly IImmunityPolicy? _policy;
    private readonly SkillCast? _cast;
    private readonly ILogger _logger;

    /// <summary>Asks <paramref name="monsters"/> whether the target is immune.</summary>
    /// <param name="monsters">Whether it is immune.</param>
    /// <param name="policy">What is done with it (none: it is left alone).</param>
    /// <param name="cast">The casts of the policy's skills (none: it is left alone).</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="swap">The casts from the weapon swap's charges (stage 47: a Wand of Lower Resistance); none: such a plan is left alone.</param>
    /// <param name="marks">Where a curse cast is noted, so its resistances count lower (stage 47); none: not noted.</param>
    public ImmuneTarget(MonsterQueries monsters, IImmunityPolicy? policy = null, SkillCast? cast = null, ILogger? logger = null,
        WeaponSwapCast? swap = null, CurseMarks? marks = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        (_monsters, _policy, _cast, _swap, _marks) = (monsters, policy, cast, swap, marks);
        _logger = logger ?? NullLogger.Instance;
    }

    private readonly WeaponSwapCast? _swap;
    private readonly CurseMarks? _marks;

    /// <inheritdoc/>
    public int Order => 300;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!_monsters.IsImmune(context.Player, context.Target))
            return TacticResult.Pass;
        if (_policy is null)
            return TacticResult.End("immune to every attack");
        var session = context.Session;
        var plan = _policy.Plan(context, context.Target);
        switch (plan.Action)
        {
            case ImmunityAction.Cast when plan.Skill is { } skill && _cast is not null:
                if (plan.IsCurse)
                    session.ImmunityCurses.Add(skill);
                // (Stage 45: a skill at a corpse beside it, Corpse Explosion, goes at the corpse the plan names.)
                // (Stage 47: a curse of the weapon swap's charges, the hands swapped for it and back; the curse noted, so the
                // monster's resistances count lower while it holds.)
                int? level;
                if (plan.OnSwap)
                    level = _swap is null ? null : await _swap.AtUnitAsync(context.Target, skill, "ImmuneTarget", cancellationToken).ConfigureAwait(false);
                else
                    level = await _cast.AtUnitAsync(context.Player, plan.Corpse ?? context.Target, skill, "ImmuneTarget", cancellationToken: cancellationToken).ConfigureAwait(false)
                        ? context.Player.Skills.TryGetValue(skill, out var points) ? points.Level : 1
                        : null;
                if (level is not { } castAt)
                    return TacticResult.End("immune to every attack");
                if (plan.IsCurse)
                    _marks?.Note(context.Target.Id, skill, castAt);
                CombatLog.Line(_logger, $"{session.Name} {session.Id.Value} resists their attacks: {(plan.IsCurse ? "cursed with" : "hit with")} {SkillWords.Of(skill)}"
                    + (plan.Corpse is { } corpse ? $" (a dead {corpse.Class} beside it)." : plan.OnSwap ? " from the wand on their weapon swap." : "."));
                if (!plan.IsCurse)
                {
                    session.Attacks++;
                    session.MovesWithoutAttack = 0;
                }

                return TacticResult.Handled;
            case ImmunityAction.Mercenary:
                CombatLog.Line(_logger, $"{session.Name} {session.Id.Value} resists their attacks: left to the mercenary.");
                return TacticResult.End("left to the mercenary");
            default:
                return TacticResult.End("immune to every attack");
        }
    }
}
