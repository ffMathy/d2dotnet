using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of docs/architecture.md: the check of Bot.Fight's loop between the fire and the curse (Bot.Fight.cs), moved
// verbatim. Not one of the plan's named tactics: it ends the fight where the loop ended it, so it is one of the chain, in
// the same place.

/// <summary>A target none of her attacks hurts: the fight ends ("immune to every attack").</summary>
public sealed class ImmuneTarget : IFightTactic
{
    private readonly MonsterQueries _monsters;

    /// <summary>Asks <paramref name="monsters"/> whether the target is immune.</summary>
    public ImmuneTarget(MonsterQueries monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        _monsters = monsters;
    }

    /// <inheritdoc/>
    public int Order => 300;

    /// <inheritdoc/>
    public TacticResult Try(FightContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _monsters.IsImmune(context.Player, context.Target) ? TacticResult.End("immune to every attack") : TacticResult.Pass;
    }
}
