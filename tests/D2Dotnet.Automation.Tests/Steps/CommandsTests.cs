using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// The commands' bus (the spike of the proposal to send her actions as commands, 18 December 2026): the handler runs in
/// the sender's flow, the markers' middleware runs around it, and an interrupt reaches the sender as thrown.
/// </summary>
public sealed class CommandsTests
{
    /// <summary>A command that tells the panel, and gives back the tasks open while its handler ran.</summary>
    public sealed record Probe(bool Interrupt = false) : ITellsPanel, ITimed
    {
        /// <inheritdoc/>
        public string Doing => "probing the bus";

        /// <inheritdoc/>
        public TimeSpan Budget => TimeSpan.FromSeconds(1);
    }

    /// <summary>The handler of <see cref="Probe"/>.</summary>
    public static class ProbeHandler
    {
        /// <summary>The tasks open as it runs; an interrupt when asked.</summary>
        public static string Handle(Probe probe, RoutineRunner runner) =>
            probe.Interrupt ? throw new AutomationInterruptedException("low life") : string.Join(" / ", runner.Scope.Tasks);
    }

    private static async Task<(IMessageBus Bus, RoutineRunner Runner, ServiceProvider Provider)> BusAsync()
    {
        var runner = new RoutineRunner(new ActivityReporter());
        var provider = new ServiceCollection().AddLogging().AddSingleton(runner).AddSingleton(runner.Scope).AddCommands(typeof(CommandsTests).Assembly)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await provider.StartCommandsAsync();
        return (provider.GetRequiredService<IMessageBus>(), runner, provider);
    }

    [Fact]
    public async Task A_command_runs_in_the_senders_run_as_a_task_of_the_panels_tree_and_an_interrupt_comes_through()
    {
        var (bus, runner, provider) = await BusAsync();
        await using var _ = provider;
        var seen = "";
        await runner.Scope.RunAsync(async ct =>
        {
            using (runner.Scope.Task("the town chores"))
                seen = await bus.InvokeAsync<string>(new Probe(), ct);
        });
        // (The sender's task, then the command's, opened by its middleware in the run the sender is in.)
        Assert.Equal("the town chores / probing the bus", seen);
        Assert.Empty(runner.Scope.Tasks);

        // An interrupt is the sender's to see, the command's task closed on the way out; nothing retried it.
        var tasksAfter = "";
        var thrown = await Assert.ThrowsAsync<AutomationInterruptedException>(() => runner.Scope.RunAsync(async ct =>
        {
            try
            {
                await bus.InvokeAsync<string>(new Probe(Interrupt: true), ct);
            }
            finally
            {
                tasksAfter = string.Join(" / ", runner.Scope.Tasks);
            }
        }));
        Assert.Equal("low life", thrown.Message);
        Assert.Equal("", tasksAfter);
    }
}
