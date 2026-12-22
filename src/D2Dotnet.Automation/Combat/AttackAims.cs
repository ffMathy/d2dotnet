using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Tells where the character aims each attack (<see cref="AttackAimed"/>), for the overlay's lines to their targets: the one place every
/// attack's aim is told through (the skill table's bursts and blows, the area skill laid on a pack, a cast at a unit), its
/// kind read from the game's tables (skills.txt and missiles.txt, <see cref="SkillTrait"/>).
/// </summary>
public sealed class AttackAims
{
    private readonly IAutomationEvents _events;
    private readonly Func<SkillTraits?> _traits;

    /// <summary>Aims told on <paramref name="events"/>, their kinds from <paramref name="traits"/>.</summary>
    public AttackAims(IAutomationEvents events, Func<SkillTraits?> traits)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(traits);
        (_events, _traits) = (events, traits);
    }

    /// <summary>
    /// Tells that <paramref name="skill"/> (<see cref="SkillId.None"/>: their weapon's plain attack) is aimed at
    /// <paramref name="target"/>; a skill that is no attack (a curse, a summon: no missile and no blow) is not told.
    /// </summary>
    /// <param name="skill">The skill cast.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="blow">True when it is struck with their weapon (a melee build's swing, the plain attack).</param>
    public void Aimed(SkillId skill, Point target, bool blow = false)
    {
        if (KindOf(blow || skill == SkillId.None ? null : _traits()?.Find(skill), blow || skill == SkillId.None) is { } kind)
            _events.Publish(new AttackAimed(kind, skill, target));
    }

    /// <summary>
    /// The kind of an attack: a blow when struck with their weapon, a blast when its missiles hit all round where they land
    /// (<see cref="SkillTrait.Area"/>), a bolt when it sends a missile; null for a skill with neither (a curse).
    /// </summary>
    public static AttackKind? KindOf(SkillTrait? trait, bool blow) =>
        blow ? AttackKind.Melee : trait is null ? null : trait.Area ? AttackKind.Area : trait.Missiles.Count > 0 ? AttackKind.Bolt : null;
}
