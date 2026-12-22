using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Town;
using JasperFx.CodeGeneration;
using JasperFx.RuntimeCompiler;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Wolverine;
using Wolverine.Runtime;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>
/// The commands' bus: Wolverine in-process, in its mediator mode, its own <see cref="IMessageBus"/> the one the library
/// sends with, and the middleware of the markers (<see cref="ITellsPanel"/>, <see cref="ITimed"/>, <see cref="IInTown"/>,
/// <see cref="IOutOfTown"/>, <see cref="IProven"/>, <see cref="ILeavesTidy"/>, <see cref="INeedsStash"/>) applied to every
/// command that has them.
/// </summary>
public static class CommandServiceCollectionExtensions
{
    /// <summary>
    /// Registers the bus: the handlers of D2Dotnet.Automation and of <paramref name="assemblies"/>, the middleware of the
    /// markers. <c>AddD2Automation</c> calls it; a second call adds nothing (to take handlers of more assemblies, call it
    /// first). The host starts the bus once, by <see cref="StartCommandsAsync"/>, before the first command.
    /// </summary>
    /// <remarks>Once it has started, the bus stops only asynchronously, so the provider is disposed with <c>await using</c>
    /// (DisposeAsync): a plain <c>using</c> throws when it ends.</remarks>
    /// <param name="services">The services.</param>
    /// <param name="assemblies">More assemblies whose handlers are taken.</param>
    [RequiresUnreferencedCode("The handlers' code is generated and compiled at run time.")]
    [RequiresDynamicCode("The handlers' code is generated and compiled at run time.")]
    public static IServiceCollection AddCommands(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        // (Once: AddD2Automation registers it, and the bus is made once.)
        if (services.Any(d => d.ServiceType == typeof(CommandsStarted)))
            return services;
        // (Wolverine reads the application's name and folder from the host's environment; the game's provider has no host.)
        services.TryAddSingleton<IHostEnvironment>(new HostingEnvironment
        {
            ApplicationName = typeof(ITellsPanel).Assembly.GetName().Name!,
            EnvironmentName = Environments.Development,
            ContentRootPath = AppContext.BaseDirectory,
            ContentRootFileProvider = new NullFileProvider(),
        });
        // (The handlers' code is generated and compiled when the bus starts.)
        services.AddRuntimeCompilation();
        services.AddWolverine(options =>
        {
            options.ApplicationAssembly = typeof(ITellsPanel).Assembly;
            foreach (var assembly in assemblies)
                options.Discovery.IncludeAssembly(assembly);
            options.Durability.Mode = DurabilityMode.MediatorOnly;
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;
            // The outermost first: where the character must be (refused before anything shows), the task of the panel's tree, the
            // proof's moments, the time, then what is left tidy, and the stash opened next to the handler.
            options.Policies.ForMessagesOfType<IInTown>().AddMiddleware(typeof(CommandMiddleware.InTownOnly));
            options.Policies.ForMessagesOfType<IOutOfTown>().AddMiddleware(typeof(CommandMiddleware.OutOfTownOnly));
            options.Policies.ForMessagesOfType<ITellsPanel>().AddMiddleware(typeof(CommandMiddleware.TaskTree));
            options.Policies.ForMessagesOfType<IProven>().AddMiddleware(typeof(CommandMiddleware.Proof));
            options.Policies.ForMessagesOfType<ITimed>().AddMiddleware(typeof(CommandMiddleware.Timing));
            options.Policies.ForMessagesOfType<ILeavesTidy>().AddMiddleware(typeof(TidyMiddleware));
            options.Policies.ForMessagesOfType<INeedsStash>().AddMiddleware(typeof(StashMiddleware));
        });
        // Wolverine's own bus, held by the game's roles, which are singletons: Wolverine registers IMessageBus per scope, and
        // its MessageBus over the runtime is the form for one held long (in mediator mode each InvokeAsync makes its own
        // context). The runtime it is made over is disposed only asynchronously: a provider that made it is disposed with
        // await using.
        services.RemoveAll<IMessageBus>();
        services.AddSingleton<IMessageBus>(sp => new MessageBus(sp.GetRequiredService<IWolverineRuntime>()));
        services.AddSingleton<CommandsStarted>();
        return services;
    }

    /// <summary>Starts the bus registered by <see cref="AddCommands"/> (its handlers found, their code made); once, before the first command.</summary>
    /// <param name="provider">The provider built with it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task StartCommandsAsync(this IServiceProvider provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var started = provider.GetRequiredService<CommandsStarted>();
        if (started.Value)
            return;
        foreach (var hosted in provider.GetServices<IHostedService>())
            await hosted.StartAsync(cancellationToken).ConfigureAwait(false);
        started.Value = true;
    }

    // Whether the bus has started (its hosted services run once per provider).
    private sealed class CommandsStarted
    {
        public bool Value { get; set; }
    }
}
