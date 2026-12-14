using System.Collections.Frozen;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.HowTo;

#region Tactic
/// <summary>The Countess fought with her mana full: the fight is short, and her Firewall makes a second one cost.</summary>
public sealed class FullManaForTheCountess(IManaTopUp mana, IBossTactic plain) : IBossTactic
{
    public int Priority => 30;      // asked before the library's two (10 and 0)

    public bool CanUse(BossContext context) => context.Player.Area == AreaId.TowerCellarLevel5;

    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        await mana.TopUpManaAsync(90, cancellationToken);
        return await plain.FightAsync(context, cancellationToken);
    }
}
#endregion

internal static class BossTactics
{
    #region Register
    // The BossFighter takes its tactics as a list, so it is registered whole: yours, then the library's two.
    public static IServiceCollection AddMyBossTactics(this IServiceCollection services) => services.AddSingleton(sp =>
    {
        T Get<T>() where T : notnull => sp.GetRequiredService<T>();
        var plain = new PlainBossTactic(Get<GameReader>(), Get<MonsterQueries>(), Get<HeartbeatPlayer>(), Get<IPlayerGrid>(),
            Get<IMonsterFight>(), Get<ProofTrail>(), Get<IWalker>(), Get<IGameClock>());
        var portalFirst = new PortalFirstBossTactic(Get<GameReader>(), Get<MonsterQueries>(), Get<HeartbeatPlayer>(), Get<IPlayerGrid>(),
            Get<IMonsterFight>(), Get<ProofTrail>(), Get<IWalker>(), Get<ITownPortalHere>(), Get<RetreatOptions>().HitAndRunAreas.ToFrozenSet(),
                Get<IGameClock>());
        return new BossFighter(Get<HeartbeatPlayer>(), [new FullManaForTheCountess(Get<IManaTopUp>(), plain), portalFirst, plain],
            Get<IBuffStrategy>(), Get<ISummonStrategy>());
    });
    #endregion
}
