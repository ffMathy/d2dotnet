using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/roles-and-registration.md): where she stands to hit a target, one role per combat kind, chosen by the
// profile's style (PositioningFor). Departure from the plan's shape, and why: the members take her, the target and the
// grid as read, not a FightContext, for the same reason as IAttackStrategy's (stage 36): the swing asks them inside the
// attack, outside a fight's tick. RangedPositioning keeps its WayToClearShot (the fight's tactics use it as before) and
// answers these two from it.

/// <summary>Where she stands to hit a target.</summary>
/// <remarks>
/// <see cref="RangedPositioning"/> (a clear line within the cast range), <see cref="MeleePositioning"/> (within reach, the
/// way to it walkable) or <see cref="HammerPositioning"/> (the target on the hammers' spiral, in the open), by the
/// profile's <see cref="Characters.CombatStyle.Kind"/>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IPositioning"/></example>
public interface IPositioning
{
    /// <summary>True when she can hit <paramref name="target"/> from where she stands.</summary>
    bool HasShot(MainPlayer player, Monster target, MapGrid grid);

    /// <summary>The nearest spot she can hit <paramref name="target"/> from (her own when she can already), or null when there is none.</summary>
    Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid);
}
