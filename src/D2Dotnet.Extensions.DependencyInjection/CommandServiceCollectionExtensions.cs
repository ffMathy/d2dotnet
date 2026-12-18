using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using D2Dotnet.Automation.Steps.Commands;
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
/// The commands' bus (<see cref="ICommands"/>): Wolverine in-process, in its mediator mode, with the middleware of the
/// markers (<see cref="ITellsPanel"/>, <see cref="ITimed"/>) applied to every command that has them.
/// </summary>
public static class CommandServiceCollectionExtensions
{
    /// <summary>
    /// Registers the bus: the handlers of D2Dotnet.Automation and of <paramref name="assemblies"/>, the middleware of the
    /// markers. Started by <see cref="StartCommandsAsync"/> once the provider is built (there is no host to start it).
    /// </summary>
    /// <remarks>The bus stops only asynchronously, so the provider is disposed with <c>await using</c> (DisposeAsync):
    /// a plain <c>using</c> throws when it ends.</remarks>
    /// <param name="services">The services.</param>
    /// <param name="assemblies">More assemblies whose handlers are taken.</param>
    [RequiresUnreferencedCode("The handlers' code is generated and compiled at run time.")]
    [RequiresDynamicCode("The handlers' code is generated and compiled at run time.")]
    public static IServiceCollection AddCommands(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        // (Wolverine reads the application's name and folder from the host's environment; the game's provider has no host.)
        services.TryAddSingleton<IHostEnvironment>(new HostingEnvironment
        {
            ApplicationName = typeof(ICommands).Assembly.GetName().Name!,
            EnvironmentName = Environments.Development,
            ContentRootPath = AppContext.BaseDirectory,
            ContentRootFileProvider = new NullFileProvider(),
        });
        // (The handlers' code is generated and compiled when the bus starts.)
        services.AddRuntimeCompilation();
        services.AddWolverine(options =>
        {
            options.ApplicationAssembly = typeof(ICommands).Assembly;
            foreach (var assembly in assemblies)
                options.Discovery.IncludeAssembly(assembly);
            options.Durability.Mode = DurabilityMode.MediatorOnly;
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;
            // The outermost first: the task of the panel's tree, then the time.
            options.Policies.ForMessagesOfType<ITellsPanel>().AddMiddleware(typeof(CommandMiddleware.TaskTree));
            options.Policies.ForMessagesOfType<ITimed>().AddMiddleware(typeof(CommandMiddleware.Timing));
        });
        services.TryAddSingleton<ICommands, WolverineCommands>();
        return services;
    }

    /// <summary>Starts the bus registered by <see cref="AddCommands"/> (its handlers found, their code made).</summary>
    /// <param name="provider">The provider built with it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task StartCommandsAsync(this IServiceProvider provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        foreach (var hosted in provider.GetServices<IHostedService>())
            await hosted.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    // The bus, sent to in the sender's flow (InvokeAsync: no queue), so the step's scope and an interrupt go with it.
    private sealed class WolverineCommands(IWolverineRuntime runtime) : ICommands
    {
        public Task<T> SendAsync<T>(object command, CancellationToken cancellationToken = default) =>
            new MessageBus(runtime).InvokeAsync<T>(command, cancellationToken);
    }
}
