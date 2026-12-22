using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's ICombat (Combat.cs) is the IAttackStrategy, without the
// Bot parameter and without MeteorAt (the IPackOpener's). Departures from the plan's shape, and why: synchronous like every
// step round it (stage 28's departure), so Attack, not AttackAsync; the choice is the skill itself (null for the left
// skill, as ClassCombat.Choose gave it), not an AttackChoice record, as nothing else is chosen yet; and the members take
// them as read, not a FightContext, because the clear of an area (CanHurt through the monster reads) and the walk (the
// pack opener) ask them outside a fight. ResistanceAgainst, Melees and Selected stay, as ICombat had them.

/// <summary>How the character damages one target, once per call.</summary>
/// <remarks>
/// Default <see cref="SkillTableAttack"/>: the class's attack skills, strongest first, the one that can be paid for and is
/// not resisted, cast in a burst at the target held as the hovered unit; the staff without one. The Sorceress's Meteor
/// rules are its <see cref="SorceressMeteorTactics"/>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IAttackStrategy"/></example>
public interface IAttackStrategy
{
    /// <summary>The skills it needs to attack at all (none: without one it attacks with the right skill or the staff).</summary>
    IReadOnlyList<SkillId> RequiredSkills { get; }

    /// <summary>The skill it would attack <paramref name="target"/> with now (none given: any), or null for the left skill.</summary>
    SkillId? Choose(MainPlayer player, Monster? target = null);

    /// <summary>
    /// True when the attack it would make now stops at the first monster it meets (a bolt, a fireball, a melee swing),
    /// so a monster in between takes the hit; false for area and piercing skills (Blizzard, Meteor, Lightning...).
    /// </summary>
    bool StopsAtFirstHit(MainPlayer player);

    /// <summary>
    /// The resistance stat against the attack it would make now (fire for Fire Bolt...), or null for a physical
    /// attack. A monster with 100 or more there is immune to it.
    /// </summary>
    StatId? ResistanceAgainst(MainPlayer player);

    /// <summary>True when one of the character's attacks can hurt the monster.</summary>
    bool CanHurt(MainPlayer player, Monster target);

    /// <summary>True when the attack on the monster now would be the left skill (the staff).</summary>
    bool Melees(MainPlayer player, Monster target);

    /// <summary>Attacks <paramref name="target"/> once (a burst of casts, or a swing).</summary>
    /// <remarks>(Stage 62: asynchronous, as section 5.3 has it; the burst's and the swing's waits awaited.)</remarks>
    Task AttackAsync(MainPlayer player, Monster target, CancellationToken cancellationToken = default);

    /// <summary>The skill selected last, for the log.</summary>
    SkillId? Selected { get; }
}

/// <summary>An attack that knows its skill by the target: a Meteor falls on one behind its pack, a bolt at its neighbour does not.</summary>
/// <remarks>Default <see cref="SkillTableAttack"/>. Beside an <see cref="IAttackStrategy"/>; one without it is asked of any target.</remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IAttackByTarget"/></example>
public interface IAttackByTarget
{
    /// <summary><see cref="IAttackStrategy.StopsAtFirstHit"/> of the attack it would make at <paramref name="target"/> now.</summary>
    /// <param name="player">Them.</param>
    /// <param name="target">The monster.</param>
    bool StopsAtFirstHit(MainPlayer player, Monster target);
}

/// <summary>What is asked of any <see cref="IAttackStrategy"/>, by the target where it can tell.</summary>
public static class AttackStrategyExtensions
{
    /// <summary>Whether the attack at <paramref name="target"/> now stops at the first monster it meets.</summary>
    /// <param name="attack">The attack.</param>
    /// <param name="player">Them.</param>
    /// <param name="target">The monster.</param>
    public static bool StopsAtFirstHit(this IAttackStrategy attack, MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(attack);
        return (attack as IAttackByTarget)?.StopsAtFirstHit(player, target) ?? attack.StopsAtFirstHit(player);
    }
}

/// <summary>Opens on a pack at a spot before the character lands there (a Meteor where a teleport lands).</summary>
/// <remarks>
/// Default <see cref="SorceressMeteorTactics"/>: a Meteor at the spot, for who has it. <see cref="NoPackOpener"/>
/// opens on none. One of your own, registered before <c>AddD2Automation</c>, reaches what asks for the interface;
/// the services that use more of the class keep the library's, unless that class is registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IPackOpener"/></example>
public interface IPackOpener
{
    /// <summary>Opens on the pack at <paramref name="at"/>; false when nothing was cast.</summary>
    Task<bool> OpenOnPackAsync(MainPlayer player, Point at, CancellationToken cancellationToken = default);
}

/// <summary>Opens on no pack (a class without a skill for it).</summary>
public sealed class NoPackOpener : IPackOpener
{
    /// <inheritdoc/>
    public Task<bool> OpenOnPackAsync(MainPlayer player, Point at, CancellationToken cancellationToken = default) => Task.FromResult(false);
}

/// <summary>
/// A class's own rules round the skill table's attack: a skill held back at a target it does not fit, and a cast before
/// the aim (the Sorceress's Meteor at a pack standing still, at their own feet, at their mercenary's pack).
/// </summary>
/// <remarks>
/// A hook of <see cref="SkillTableAttack"/>, not a decorator round it as the plan drew it: the Meteor's rule acts inside the
/// choice (the skill taken out of the usable ones, before the pack's and the weak target's picks), where a decorator
/// cannot reach.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IAttackTactics"/></example>
public interface IAttackTactics
{
    /// <summary>False when <paramref name="skill"/> is held back at <paramref name="target"/> (it is not chosen).</summary>
    bool Allows(SkillId skill, Monster? target);

    /// <summary>Before the aim of an attack: a cast of its own (true), or nothing (false).</summary>
    Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default);
}

/// <summary>A class's rule for the skill at a target before all others (a Meteor at one that stands still).</summary>
/// <remarks>Default <see cref="SorceressMeteorTactics"/>. Beside an <see cref="IAttackTactics"/>; one without it prefers none.</remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IAttackPreference"/></example>
public interface IAttackPreference
{
    /// <summary>The skill wanted at <paramref name="target"/> before all others, when it can be cast now; null: none.</summary>
    /// <param name="player">Them.</param>
    /// <param name="target">The monster.</param>
    SkillId? Prefers(MainPlayer player, Monster target);
}
