using D2Dotnet.Automation.Combat;
using D2Dotnet.Docs.Samples.Roles;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.HowTo;

internal static class AttackStrategies
{
    #region Register
    public static IServiceCollection AddMyAttack(this IServiceCollection services) => services
        .AddSingleton<IAttackStrategy, FinishWithFireBolt>();
    #endregion
}
