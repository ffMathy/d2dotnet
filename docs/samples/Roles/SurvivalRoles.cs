using D2Dotnet.Automation.Survival;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class SurvivalRoles
{
    #region IHopRest
    public static Task<bool> BeforeTheHopAsync(IHopRest rest, CancellationToken cancellationToken) =>
        rest.RestBeforeHopAsync(SkillId.Teleport, cancellationToken: cancellationToken);
    #endregion

    #region IBeltRefill
    public static Task RefillAsync(IBeltRefill belt, CancellationToken cancellationToken) => belt.RefillBeltWhenQuietAsync(cancellationToken);
    #endregion

    #region ICorpsePickup
    public static Task GetOwnGearBackAsync(ICorpsePickup corpses, CancellationToken cancellationToken) =>
        corpses.PickUpCorpseAsync(cancellationToken);
    #endregion

    #region IFieldUpkeep
    // In a loop of one's own: the survival check each time round. It may throw (low life, a trip to town).
    public static async Task HoldTheLineAsync(IFieldUpkeep upkeep, Func<MainPlayer> player, Func<bool> done, CancellationToken cancellationToken)
    {
        while (!done())
            await upkeep.DrinkIfNeededAsync(player(), cancellationToken);
    }
    #endregion

    #region IManaTopUp
    // Four fifths of their mana before a fight that needs the teleports.
    public static Task<bool> ReadyForTheMoatAsync(IManaTopUp mana, CancellationToken cancellationToken) =>
        mana.TopUpManaAsync(80, cancellationToken);
    #endregion
}

#region ISurvivalPolicy
// Leaves the game rather than die on Hell; else the library's decision.
public sealed class HardcoreSurvival(DefaultSurvivalPolicy rules) : ISurvivalPolicy
{
    public SurvivalDecision Evaluate(SurvivalContext context) =>
        context.Life < 50 && context.Difficulty == Difficulty.Hell
            ? new SurvivalDecision(SurvivalAction.LeaveGame, "half their life gone in Hell")
            : rules.Evaluate(context);

    public static void Register(IServiceCollection services) => services.AddSingleton<ISurvivalPolicy>(sp =>
        new HardcoreSurvival(new DefaultSurvivalPolicy(new SurvivalOptions(), sp.GetRequiredService<GameDatabase>())));
}
#endregion
