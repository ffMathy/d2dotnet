using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Goals;
using Microsoft.Extensions.DependencyInjection;

namespace SampleBot;

/// <summary>
/// D2_LET_THROUGH: one quest let through every level gate for this run only (a watched try the person asked for); every other
/// activity keeps the registered policy's level. Its tries are still counted.
/// </summary>
internal sealed class LetThroughPolicy(IRequiredLevelPolicy inner, string quest) : IRequiredLevelPolicy
{
    public int RequiredLevel(IActivity activity, ActivityContext context) =>
        activity is IQuestActivity q && string.Equals(q.Quest.ToString(), quest, StringComparison.OrdinalIgnoreCase) ? 0 : inner.RequiredLevel(activity, context);

    public void Record(IActivity activity, TryOutcome outcome) => inner.Record(activity, outcome);

    /// <summary>Wraps the registered policy with one that lets <paramref name="quest"/> through; nothing with none.</summary>
    public static IServiceCollection Add(IServiceCollection services, string? quest)
    {
        if (quest is not { Length: > 0 } || services.LastOrDefault(d => d.ServiceType == typeof(IRequiredLevelPolicy)) is not { ImplementationFactory: { } made } found)
            return services;
        services.Remove(found);
        return services.AddSingleton<IRequiredLevelPolicy>(sp => new LetThroughPolicy((IRequiredLevelPolicy)made(sp), quest));
    }
}
