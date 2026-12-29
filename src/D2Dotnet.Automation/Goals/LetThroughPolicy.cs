using D2Dotnet.Automation.Activities;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Goals;

/// <summary>
/// One quest (a <see cref="QuestId"/> by name) let through every level gate for one run (a watched try the person asked for);
/// every other activity keeps the registered policy's level. Its tries are still counted. The SampleBot's D2_LET_THROUGH.
/// </summary>
/// <param name="inner">The level policy for everything else.</param>
/// <param name="quest">The quest let through.</param>
public sealed class LetThroughPolicy(IRequiredLevelPolicy inner, string quest) : IRequiredLevelPolicy, ICountsTries
{
    /// <inheritdoc/>
    public int RequiredLevel(IActivity activity, ActivityContext context) =>
        activity is IQuestActivity q && string.Equals(q.Quest.ToString(), quest, StringComparison.OrdinalIgnoreCase) ? 0 : inner.RequiredLevel(activity, context);

    int ICountsTries.DrivenOut(IActivity activity) => (inner as ICountsTries)?.DrivenOut(activity) ?? 0;

    /// <inheritdoc/>
    public void Record(IActivity activity, TryOutcome outcome) => inner.Record(activity, outcome);
}

/// <summary>Registers <see cref="LetThroughPolicy"/>.</summary>
public static class LetThroughServices
{
    /// <summary>Wraps the registered level policy with one that lets <paramref name="quest"/> through; nothing with none.</summary>
    /// <param name="services">The services, the level policy registered.</param>
    /// <param name="quest">The quest, or null.</param>
    public static IServiceCollection LetThrough(this IServiceCollection services, string? quest)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (quest is not { Length: > 0 } || services.LastOrDefault(d => d.ServiceType == typeof(IRequiredLevelPolicy)) is not { ImplementationFactory: { } made } found)
            return services;
        services.Remove(found);
        return services.AddSingleton<IRequiredLevelPolicy>(sp => new LetThroughPolicy((IRequiredLevelPolicy)made(sp), quest));
    }
}
