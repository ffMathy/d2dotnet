using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 69 of the architecture's migration (step 9): the ILegacyCombat seam's CanHurt, which the SampleBot's Bot answered with
// the class's attack (Combat.CanHurt: the SkillTableAttack). The monster reads are L1 and the attack L3, so the reads ask
// it through this role, the only way MonsterQueries knows about the fight; the SkillTableAttack implements it.

/// <summary>Whether one of their attacks can hurt a monster (its immunities against their skills and their weapon).</summary>
/// <remarks>
/// Default <see cref="D2Dotnet.Automation.Combat.SkillTableAttack"/>: registered beside the
/// <see cref="D2Dotnet.Automation.Combat.IAttackStrategy"/>, so a strategy of your own brings its own check.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IHurtCheck"/></example>
public interface IHurtCheck
{
    /// <summary>True when one of their attacks can hurt <paramref name="monster"/>.</summary>
    /// <param name="player">Them, with their skills and gear.</param>
    /// <param name="monster">The monster, with its resistances.</param>
    bool CanHurt(MainPlayer player, Monster monster);
}
