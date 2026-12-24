using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/roles-and-registration.md): what to do with a monster none of their attacks hurts, from the profile's
// ImmunityFallback, in the section's order: a secondary skill, a curse that breaks the immunity, the mercenary, skip.
// Departures, and why: the curse is cast once a fight whatever the monster's resistance after it (the game's curse
// strength on an immune monster is not read yet: one try, then the next answer); the new game for a required boss
// immune to everything stays the boss fight's (BossRounds leaves it for another game, as before), as a fight's tick does
// not know which monsters are required. Every built-in profile skips, as every class did before.
// Stage 45: a skill at a corpse beside it (ImmunityFallback.AtCorpse, the Bone Necromancer's Corpse Explosion), after the
// secondary skill: the plan names the corpse, which ImmuneTarget casts at instead of the target.

/// <summary>What is done with a monster the character cannot hurt.</summary>
public enum ImmunityAction
{
    /// <summary>Left alone: the fight ends.</summary>
    Skip,

    /// <summary>A skill cast at it: a secondary attack, or a curse that breaks the immunity.</summary>
    Cast,

    /// <summary>Left to the mercenary: the character goes on, they kill it.</summary>
    Mercenary,
}

/// <summary>What is done with a monster the character cannot hurt, and with which skill.</summary>
/// <param name="Action">Skip, cast, or the mercenary.</param>
/// <param name="Skill">The skill cast, for <see cref="ImmunityAction.Cast"/>.</param>
/// <param name="IsCurse">True when the skill is a curse (cast once a fight), false for a secondary attack.</param>
public sealed record ImmunityPlan(ImmunityAction Action, SkillId? Skill = null, bool IsCurse = false)
{
    // (Stage 45 of the architecture's migration: the Bone Necromancer's Corpse Explosion, cast at a corpse beside the target.)

    /// <summary>The corpse the skill is cast at (<see cref="ImmunityFallback.AtCorpse"/>), or none: at the target itself.</summary>
    public Monster? Corpse { get; init; }

    // (Stage 47 of the architecture's migration: the Amazon's Wand of Lower Resistance, worn on the weapon swap.)

    /// <summary>True when the skill is cast from the weapon swap's charges (the hands swapped for the cast, then back).</summary>
    public bool OnSwap { get; init; }

    /// <summary>Left alone.</summary>
    public static ImmunityPlan Skip { get; } = new(ImmunityAction.Skip);

    /// <summary>Left to the mercenary.</summary>
    public static ImmunityPlan Mercenary { get; } = new(ImmunityAction.Mercenary);
}

/// <summary>What to do with a monster the character cannot hurt.</summary>
/// <remarks>
/// Default <see cref="ProfileImmunityPolicy"/>: the profile's
/// <see cref="D2Dotnet.Automation.Characters.ImmunityFallback"/> (another skill, a curse, the mercenary, or left
/// alone). Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IImmunityPolicy"/></example>
public interface IImmunityPolicy
{
    /// <summary>The plan for <paramref name="target"/>, which none of their attacks hurts, at this tick of <paramref name="context"/>.</summary>
    ImmunityPlan Plan(FightContext context, Monster target);
}

/// <summary>
/// The profile's <see cref="ImmunityFallback"/>, in order: a secondary skill, a skill at a corpse beside it, a curse not yet
/// cast this fight, the mercenary, skip.
/// </summary>
public sealed class ProfileImmunityPolicy : IImmunityPolicy
{
    private readonly ICharacterProfileProvider _profiles;
    private readonly Func<MainPlayer, SkillId, bool> _canCast;
    private readonly Func<MainPlayer, Monster, Monster?> _corpseNear;

    /// <summary>Reads the profile of their class; a skill is used when <paramref name="canCast"/> says the character can pay for it.</summary>
    /// <param name="canCast">Whether the character has the skill's mana now (the bot's CanCast); none: always.</param>
    /// <param name="profiles">The profiles (the built-in ones when none is given).</param>
    /// <param name="corpseNear">
    /// A corpse beside the target to cast <see cref="ImmunityFallback.AtCorpse"/> at, taken (not offered again), or none
    /// (<see cref="CorpseExplosionFollowUp.TakeCorpseNear"/>); none given: no corpse, the next answer.
    /// </param>
    /// <param name="onSwap">
    /// Whether the weapon swap holds charges of a curse the character has no points in (stage 47: a Wand of Lower Resistance); none:
    /// no swap is asked, as before.
    /// </param>
    public ProfileImmunityPolicy(Func<MainPlayer, SkillId, bool>? canCast = null, ICharacterProfileProvider? profiles = null,
        Func<MainPlayer, Monster, Monster?>? corpseNear = null, Func<MainPlayer, SkillId, bool>? onSwap = null)
    {
        _canCast = canCast ?? ((_, _) => true);
        _profiles = profiles ?? CharacterProfileProvider.Default;
        _corpseNear = corpseNear ?? ((_, _) => null);
        _onSwap = onSwap ?? ((_, _) => false);
    }

    private readonly Func<MainPlayer, SkillId, bool> _onSwap;

    /// <inheritdoc/>
    public ImmunityPlan Plan(FightContext context, Monster target)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);
        var player = context.Player;
        var fallback = _profiles.For(player).Immunity;
        bool Usable(SkillId skill) => player.Skills.TryGetValue(skill, out var points) && points.Learned > 0 && _canCast(player, skill);
        if (fallback.Secondary is { } secondary && Usable(secondary))
            return new ImmunityPlan(ImmunityAction.Cast, secondary);
        // (Stage 45: a corpse beside it blown up, the Bone Necromancer's Corpse Explosion at a magic immune.)
        if (fallback.AtCorpse is { } atCorpse && Usable(atCorpse) && _corpseNear(player, target) is { } corpse)
            return new ImmunityPlan(ImmunityAction.Cast, atCorpse) { Corpse = corpse };
        foreach (var curse in fallback.Curses ?? [])
        {
            if (!context.Session.ImmunityCurses.Contains(curse) && Usable(curse))
                return new ImmunityPlan(ImmunityAction.Cast, curse, IsCurse: true);
            // (Stage 47: a curse of the weapon swap's charges, the Amazon's Lower Resist from a wand.)
            if (!context.Session.ImmunityCurses.Contains(curse) && !Usable(curse) && _onSwap(player, curse))
                return new ImmunityPlan(ImmunityAction.Cast, curse, IsCurse: true) { OnSwap = true };
        }

        if (fallback.Mercenary)
            return ImmunityPlan.Mercenary;
        return ImmunityPlan.Skip;
    }
}
