using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of docs/architecture.md, section 5.3: what to do with a monster none of her attacks hurts, from the profile's
// ImmunityFallback, in the section's order: a secondary skill, a curse that breaks the immunity, the mercenary, skip.
// Departures, and why: the curse is cast once a fight whatever the monster's resistance after it (the game's curse
// strength on an immune monster is not read yet: one try, then the next answer); the new game for a required boss
// immune to everything stays the boss fight's (BossRounds leaves it for another game, as before), as a fight's tick does
// not know which monsters are required. Every built-in profile skips, as every class did before.

/// <summary>What is done with a monster she cannot hurt.</summary>
public enum ImmunityAction
{
    /// <summary>Left alone: the fight ends.</summary>
    Skip,

    /// <summary>A skill cast at it: a secondary attack, or a curse that breaks the immunity.</summary>
    Cast,

    /// <summary>Left to the mercenary: she goes on, he kills it.</summary>
    Mercenary,
}

/// <summary>What is done with a monster she cannot hurt, and with which skill.</summary>
/// <param name="Action">Skip, cast, or the mercenary.</param>
/// <param name="Skill">The skill cast, for <see cref="ImmunityAction.Cast"/>.</param>
/// <param name="IsCurse">True when the skill is a curse (cast once a fight), false for a secondary attack.</param>
public sealed record ImmunityPlan(ImmunityAction Action, SkillId? Skill = null, bool IsCurse = false)
{
    /// <summary>Left alone.</summary>
    public static ImmunityPlan Skip { get; } = new(ImmunityAction.Skip);

    /// <summary>Left to the mercenary.</summary>
    public static ImmunityPlan Mercenary { get; } = new(ImmunityAction.Mercenary);
}

/// <summary>What to do with a monster she cannot hurt.</summary>
public interface IImmunityPolicy
{
    /// <summary>The plan for <paramref name="target"/>, which none of her attacks hurts, at this tick of <paramref name="context"/>.</summary>
    ImmunityPlan Plan(FightContext context, Monster target);
}

/// <summary>The profile's <see cref="ImmunityFallback"/>, in order: a secondary skill, a curse not yet cast this fight, the mercenary, skip.</summary>
public sealed class ProfileImmunityPolicy : IImmunityPolicy
{
    private readonly ICharacterProfileProvider _profiles;
    private readonly Func<MainPlayer, SkillId, bool> _canCast;

    /// <summary>Reads the profile of her class; a skill is used when <paramref name="canCast"/> says she can pay for it.</summary>
    /// <param name="canCast">Whether she has the skill's mana now (the bot's CanCast); none: always.</param>
    /// <param name="profiles">The profiles (the built-in ones when none is given).</param>
    public ProfileImmunityPolicy(Func<MainPlayer, SkillId, bool>? canCast = null, ICharacterProfileProvider? profiles = null)
    {
        _canCast = canCast ?? ((_, _) => true);
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    /// <inheritdoc/>
    public ImmunityPlan Plan(FightContext context, Monster target)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);
        var player = context.Player;
        var fallback = _profiles.For(player).Immunity;
        bool Usable(SkillId skill) => player.Skills.TryGetValue(skill, out var points) && points.Level > 0 && _canCast(player, skill);
        if (fallback.Secondary is { } secondary && Usable(secondary))
            return new ImmunityPlan(ImmunityAction.Cast, secondary);
        foreach (var curse in fallback.Curses ?? [])
        {
            if (!context.Session.ImmunityCurses.Contains(curse) && Usable(curse))
                return new ImmunityPlan(ImmunityAction.Cast, curse, IsCurse: true);
        }

        if (fallback.Mercenary)
            return ImmunityPlan.Mercenary;
        return ImmunityPlan.Skip;
    }
}
