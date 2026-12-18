using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Steps.Routines;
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
/// The commands' bus (<see cref="ICommands"/>): Wolverine in-process, in its mediator mode, with the middleware of the
/// markers (<see cref="ITellsPanel"/>, <see cref="ITimed"/>, <see cref="IInTown"/>, <see cref="IOutOfTown"/>,
/// <see cref="IProven"/>, <see cref="ILeavesTidy"/>, <see cref="INeedsStash"/>) applied to every command that has them, and
/// <see cref="CommandRuns"/> round each send.
/// </summary>
public static class CommandServiceCollectionExtensions
{
    /// <summary>
    /// Registers the bus: the handlers of D2Dotnet.Automation and of <paramref name="assemblies"/>, the middleware of the
    /// markers. <c>AddD2Automation</c> calls it; a second call adds nothing (to take handlers of more assemblies, call it
    /// first). The bus starts on the first command sent, or by <see cref="StartCommandsAsync"/>.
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
        if (services.Any(d => d.ServiceType == typeof(WolverineCommands)))
            return services;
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
            // The outermost first: where she must be (refused before anything shows), the task of the panel's tree, the
            // proof's moments, the time, then what is left tidy, and the stash opened next to the handler.
            options.Policies.ForMessagesOfType<IInTown>().AddMiddleware(typeof(CommandMiddleware.InTownOnly));
            options.Policies.ForMessagesOfType<IOutOfTown>().AddMiddleware(typeof(CommandMiddleware.OutOfTownOnly));
            options.Policies.ForMessagesOfType<ITellsPanel>().AddMiddleware(typeof(CommandMiddleware.TaskTree));
            options.Policies.ForMessagesOfType<IProven>().AddMiddleware(typeof(CommandMiddleware.Proof));
            options.Policies.ForMessagesOfType<ITimed>().AddMiddleware(typeof(CommandMiddleware.Timing));
            options.Policies.ForMessagesOfType<ILeavesTidy>().AddMiddleware(typeof(TidyMiddleware));
            options.Policies.ForMessagesOfType<INeedsStash>().AddMiddleware(typeof(StashMiddleware));
        });
        services.TryAddSingleton<WolverineCommands>();
        services.TryAddSingleton<ICommands>(sp => sp.GetRequiredService<WolverineCommands>());
        return services;
    }

    /// <summary>Starts the bus registered by <see cref="AddCommands"/> (its handlers found, their code made) ahead of the first send, which would otherwise start it.</summary>
    /// <param name="provider">The provider built with it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task StartCommandsAsync(this IServiceProvider provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        await provider.GetRequiredService<WolverineCommands>().StartAsync(cancellationToken).ConfigureAwait(false);
    }

    // The bus, sent to in the sender's flow (InvokeAsync: no queue), so the step's scope and an interrupt go with it; the
    // break-off and the retries round each send (CommandRuns). Started on the first send when nobody started it before; the
    // runtime is asked for only then, so a provider whose bus never sent is disposed as any other (the runtime is disposed
    // only asynchronously).
    private sealed class WolverineCommands(IServiceProvider services, StepScope scope) : ICommands
    {
        private IWolverineRuntime Runtime => services.GetRequiredService<IWolverineRuntime>();

        private readonly SemaphoreSlim _starting = new(1, 1);
        private volatile bool _started;

        public async Task<T> SendAsync<T>(object command, CancellationToken cancellationToken = default)
        {
            await StartAsync(cancellationToken).ConfigureAwait(false);
            return await CommandRuns.RunAsync(command, ct => new MessageBus(Runtime).InvokeAsync<T>(command, ct), scope, cancellationToken).ConfigureAwait(false);
        }

        public async Task DoAsync(object command, CancellationToken cancellationToken = default)
        {
            await StartAsync(cancellationToken).ConfigureAwait(false);
            await CommandRuns.RunAsync(command, async ct =>
            {
                await new MessageBus(Runtime).InvokeAsync(command, ct).ConfigureAwait(false);
                return Done.Value;
            }, scope, cancellationToken).ConfigureAwait(false);
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (_started)
                return;
            await _starting.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_started)
                    return;
                foreach (var hosted in services.GetServices<IHostedService>())
                    await hosted.StartAsync(cancellationToken).ConfigureAwait(false);
                _started = true;
            }
            finally
            {
                _starting.Release();
            }
        }
    }
}
