using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A buff that soaks damage (<see cref="Characters.BuffSpec.Soaks"/>: Bone Armor, Cyclone Armor) cast anew in a fight as soon as little of it is left (<see cref="FightBuffs"/>): before the blasts,
/// the walls, a step back and any shot.
/// </summary>
// (It came with a shot at the target only, and a tick any other tactic took had none: of the 31 heaviest blows Osmund took in an afternoon 13 found the character with no armour up, those before
// their death at the Infector of Souls among them; runs 4593-4598, 31 December 2026. At 20 points of synergy a cast of half a second soaks 725, 71 % of their life: no potion gives as much.)
public sealed class ArmourFirst : IFightTactic
{
    // Those this near may strike before the next shot: a bolt's reach.
    private const int Near = 25;

    private readonly FightBuffs _buffs;
    private readonly MonsterQueries _monsters;

    /// <summary>Casts it through <paramref name="buffs"/>.</summary>
    /// <param name="buffs">What is due, and the cast.</param>
    /// <param name="monsters">The enemies near them.</param>
    public ArmourFirst(FightBuffs buffs, MonsterQueries monsters)
    {
        ArgumentNullException.ThrowIfNull(buffs);
        ArgumentNullException.ThrowIfNull(monsters);
        (_buffs, _monsters) = (buffs, monsters);
    }

    /// <inheritdoc/>
    // (After the way out of bars and the steps from a lightning or a death nova, 50 to 150, which are over in a moment.)
    public int Order => 155;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _monsters.Enemies(context.Player.Position, Near).Any() && await _buffs.RenewArmourAsync(context.Player, cancellationToken).ConfigureAwait(false)
            ? TacticResult.Handled : TacticResult.Pass;
    }
}
