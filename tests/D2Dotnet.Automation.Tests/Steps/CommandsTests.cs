using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>A command broken off at its handler's checkpoint when <see cref="Stop"/> is set.</summary>
    public sealed record Breaker(bool Stop) : IBreakable<string>
    {
        /// <inheritdoc/>
        public string? BreakOff() => Stop ? "told to stop" : null;

        /// <inheritdoc/>
        public string BrokenOff(string why) => $"broken off: {why}";
    }

    /// <summary>The handler of <see cref="Breaker"/>: a checkpoint, then "done".</summary>
    public static class BreakerHandler
    {
        /// <summary>Marks, then gives "done".</summary>
        public static async Task<string> Handle(Breaker breaker, RoutineRunner runner, CancellationToken cancellationToken)
        {
            await runner.Scope.MarkAsync("half way", cancellationToken);
            return "done";
        }
    }

    /// <summary>A click the game takes at the third send.</summary>
    public sealed record Stubborn(int[] Sends) : IRetried<bool>
    {
        /// <inheritdoc/>
        public int MostAttempts => 5;

        /// <inheritdoc/>
        public bool Taken(bool result) => result;
    }

    /// <summary>The handler of <see cref="Stubborn"/>.</summary>
    public static class StubbornHandler
    {
        /// <summary>True from the third send.</summary>
        public static Task<bool> Handle(Stubborn stubborn) => Task.FromResult(++stubborn.Sends[0] >= 3);
    }

    private static async Task<(ICommands Bus, RoutineRunner Runner, ServiceProvider Provider)> BusAsync(bool start = true)
    {
        var runner = new RoutineRunner(new ActivityReporter());
        var provider = new ServiceCollection().AddLogging().AddSingleton(runner).AddSingleton(runner.Scope).AddCommands(typeof(CommandsTests).Assembly)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        if (start)
            await provider.StartCommandsAsync();
        return (provider.GetRequiredService<ICommands>(), runner, provider);
    }

    [Fact]
    public async Task A_breakable_command_runs_in_a_run_of_its_own_and_its_rule_ends_it_with_what_it_gives_then()
    {
        // (Not started by hand: the first send starts the bus.)
        var (bus, _, provider) = await BusAsync(start: false);
        await using var _ = provider;
        Assert.Equal("done", await bus.SendAsync<string>(new Breaker(Stop: false)));
        Assert.Equal("broken off: told to stop", await bus.SendAsync<string>(new Breaker(Stop: true)));
    }

    [Fact]
    public async Task A_retried_command_is_sent_again_until_the_game_took_it()
    {
        var (bus, _, provider) = await BusAsync();
        await using var _ = provider;
        var sends = new int[1];
        Assert.True(await bus.SendAsync<bool>(new Stubborn(sends)));
        Assert.Equal(3, sends[0]);
    }

    [Fact]
    public async Task Without_a_bus_the_work_runs_itself_with_its_break_off()
    {
        var runner = new RoutineRunner(new ActivityReporter());
        var ran = await ((ICommands?)null).SendOr(new Breaker(Stop: true), async ct =>
        {
            await runner.Scope.MarkAsync("half way", ct);
            return "done";
        }, runner.Scope);
        Assert.Equal("broken off: told to stop", ran);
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
                seen = await bus.SendAsync<string>(new Probe(), ct);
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
                await bus.SendAsync<string>(new Probe(Interrupt: true), ct);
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
