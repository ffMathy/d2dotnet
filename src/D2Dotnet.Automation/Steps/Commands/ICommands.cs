namespace D2Dotnet.Automation.Steps.Commands;

/// <summary>
/// Sends a command: an action of hers a player would name ("opening the stash"), run by its one handler, with what its
/// markers ask for done around it by middleware written once (<see cref="ITellsPanel"/>, <see cref="ITimed"/>).
/// </summary>
/// <remarks>
/// The default is Wolverine's in-process bus (D2Dotnet.Extensions.DependencyInjection's <c>AddCommands</c>), in its
/// mediator mode: no queue, no transport, the handler run in the sender's flow, so the step's scope and the host's token
/// go with it and an interrupt reaches the sender as thrown. A class that sends commands runs the action itself when none
/// is registered. (A spike of .claude/rules/flow-and-interrupts.md's proposal, 18 December 2026.)
/// </remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="ICommands"/></example>
public interface ICommands
{
    /// <summary>Runs <paramref name="command"/> by its handler, with its middleware, and gives back what the handler gives.</summary>
    /// <typeparam name="T">What the handler gives.</typeparam>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">The host's token.</param>
    Task<T> SendAsync<T>(object command, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="command"/>, one that gives nothing, by its handler, with its middleware.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">The host's token.</param>
    Task DoAsync(object command, CancellationToken cancellationToken = default);
}

/// <summary>A command that is a task of the panel's tree while it runs: its words, as a player says them.</summary>
/// <remarks>Its middleware, <see cref="CommandMiddleware.TaskTree"/>, opens the task before the handler and closes it after, however it ends. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="ITellsPanel"/></example>
public interface ITellsPanel
{
    /// <summary>What she does, in a player's words ("opening the stash").</summary>
    string Doing { get; }
}

/// <summary>A command whose time is measured: one that takes longer than its budget says so in the log, with its words.</summary>
/// <remarks>Its middleware, <see cref="CommandMiddleware.Timing"/>, measures the handler and its middleware inside. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="ITimed"/></example>
public interface ITimed
{
    /// <summary>How long it may take before it is called slow.</summary>
    TimeSpan Budget { get; }
}
