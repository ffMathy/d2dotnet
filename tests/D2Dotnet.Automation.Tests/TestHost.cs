using System.Reflection;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// AddD2Automation over a fake game, with stand-ins for what the host registers (the window, the input...): a role tested
/// as the library composes it, what the test gives in the place of the rest.
/// </summary>
internal static class TestHost
{
    /// <summary>The roles over <paramref name="game"/>; <paramref name="mine"/> registers the test's own first, which win.</summary>
    public static ServiceProvider Over(FakeGame game, Action<IServiceCollection> mine)
    {
        var services = new ServiceCollection();
        mine(services);
        Add(services, game.Reader);
        Add(services, game.Reader.Database);
        Add(services, new ActivityLog(new ActivityReporter(), new AutomationEventBus(), TextWriter.Null));
        // (No act is generated here, and a generator needs the game's tables: one that only stands for it.)
        Add(services, (MapGenerator)RuntimeHelpers.GetUninitializedObject(typeof(MapGenerator)));
        Add(services, FakeGame.Heart(() => game.Player!));
        Add(services, Stand<IGameInput>());
        Add(services, Stand<IClientArea>());
        Add(services, Stand<IScreenAim>());
        Add(services, Stand<IAimCalibration>());
        Add(services, Stand<IUnitTargeter>());
        Add(services, Stand<IUnitClicks>());
        Add(services, Stand<ISkillSelection>());
        Add(services, Stand<IStopKey>());
        Add(services, Stand<IStallWatch>());
        Add(services, Stand<IScreenshots>());
        services.AddD2Automation();
        var provider = services.BuildServiceProvider();
        // (The bus started, as the host starts it: a role tested here may send a command. A provider made here is disposed
        // with await using, as Wolverine's runtime is disposed only asynchronously.)
        provider.StartCommandsAsync().GetAwaiter().GetResult();
        return provider;
    }

    /// <summary>A service nothing is asked of: each call answers nothing.</summary>
    public static T Stand<T>()
        where T : class => DispatchProxy.Create<T, Nothing>();

    private static void Add<T>(ServiceCollection services, T service)
        where T : class
    {
        if (services.All(d => d.ServiceType != typeof(T)))
            services.AddSingleton(service);
    }

    /// <summary>What <see cref="Stand{T}"/> answers: the default of what is asked.</summary>
    public class Nothing : DispatchProxy
    {
        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type)
            : targetMethod.ReturnType == typeof(Task) ? Task.CompletedTask : null;
    }
}
