using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>How much of her attacks a monster resists: beside <see cref="IHurtCheck"/>, which says only whether any hurts it.</summary>
/// <remarks>
/// Default <see cref="D2Dotnet.Automation.Combat.SkillTableAttack"/>. An <see cref="IHurtCheck"/> of your own that implements
/// it too is asked; one that does not counts everything it hurts as not resisting.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IHurtShare"/></example>
public interface IHurtShare
{
    /// <summary>The percent <paramref name="monster"/> resists of the attack of hers it resists least (95 and more: immune).</summary>
    /// <param name="player">Her, with her skills and gear.</param>
    /// <param name="monster">The monster, with its resistances.</param>
    int Resisted(MainPlayer player, Monster monster);
}
