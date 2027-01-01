using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Windows;

/// <summary>Registers what keeps the computer and its screen awake (<see cref="KeepAwake"/>).</summary>
public static class KeepAwakeServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="KeepAwake"/> on the attached game's container, and its key among the <see cref="IHotkey"/>s the overlay lists. It begins
    /// when it is first asked for, on or off as <paramref name="startsOn"/> says, and ends with the container.
    /// </summary>
    /// <param name="services">The container of the attached game.</param>
    /// <param name="startsOn">Whether it is on until the key is pressed.</param>
    public static IServiceCollection AddKeepAwake(this IServiceCollection services, bool startsOn = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new KeepAwake(sp.GetRequiredService<GameWindow>(), startsOn, sp.GetService<ILogger<KeepAwake>>()));
        services.AddSingleton<IHotkey>(sp => sp.GetRequiredService<KeepAwake>());
        return services;
    }
}
