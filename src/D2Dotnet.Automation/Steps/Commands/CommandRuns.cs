using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Steps.Commands;

/// <summary>
/// What goes round a command's send rather than inside its pipeline, as it must catch or repeat the handler: a run of its own
/// for an <see cref="IBreakable{T}"/>, the sends again of an <see cref="IRetried{T}"/>. The bus's <see cref="ICommands"/> sends
/// through it, and so does a service without a bus (<see cref="SendOr"/>).
/// </summary>
public static class CommandRuns
{
    /// <summary>Sends <paramref name="command"/> by <paramref name="send"/>, with its break-off and its retries.</summary>
    /// <typeparam name="T">What it gives.</typeparam>
    /// <param name="command">The command.</param>
    /// <param name="send">One send (the bus's, or the work itself).</param>
    /// <param name="scope">The step scope its run is opened in, for an <see cref="IBreakable{T}"/>.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task<T> RunAsync<T>(object command, Func<CancellationToken, Task<T>> send, StepScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(scope);
        var attempts = command is IRetried<T> retried ? Math.Max(1, retried.MostAttempts) : 1;
        var result = default(T)!;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            result = await OnceAsync(command, send, scope, cancellationToken).ConfigureAwait(false);
            if (command is not IRetried<T> again || again.Taken(result))
                break;
        }

        return result;
    }

    /// <summary>
    /// Sends <paramref name="command"/> through <paramref name="commands"/>, or with none (a service built by hand) runs
    /// <paramref name="work"/> itself, with the break-off and retries but without the bus's middleware.
    /// </summary>
    /// <typeparam name="T">What it gives.</typeparam>
    /// <param name="commands">The bus, or null.</param>
    /// <param name="command">The command.</param>
    /// <param name="work">The action itself (what its handler runs).</param>
    /// <param name="scope">The step scope, for a run of its own.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<T> SendOr<T>(this ICommands? commands, object command, Func<CancellationToken, Task<T>> work, StepScope scope, CancellationToken cancellationToken = default) =>
        commands is not null ? commands.SendAsync<T>(command, cancellationToken) : RunAsync(command, work, scope, cancellationToken);

    /// <summary>As <see cref="SendOr{T}"/>, for a command that gives nothing (its handler returns a <see cref="Task"/>).</summary>
    /// <param name="commands">The bus, or null.</param>
    /// <param name="command">The command.</param>
    /// <param name="work">The action itself.</param>
    /// <param name="scope">The step scope.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task SendOrDo(this ICommands? commands, object command, Func<CancellationToken, Task> work, StepScope scope, CancellationToken cancellationToken = default) =>
        commands is not null ? commands.DoAsync(command, cancellationToken)
            : RunAsync(command, async ct => { await work(ct).ConfigureAwait(false); return Done.Value; }, scope, cancellationToken);

    private static async Task<T> OnceAsync<T>(object command, Func<CancellationToken, Task<T>> send, StepScope scope, CancellationToken cancellationToken)
    {
        if (command is not IBreakable<T> breakable)
            return await send(cancellationToken).ConfigureAwait(false);
        var run = await scope.RunForAsync(send, breakable.BreakOff, cancellationToken).ConfigureAwait(false);
        return run.Result.BrokenOff ? breakable.BrokenOff(run.Result.Why ?? "") : run.Value!;
    }
}

/// <summary>What a command that gives nothing gives.</summary>
public sealed record Done
{
    private Done()
    {
    }

    /// <summary>The one value.</summary>
    public static Done Value { get; } = new();
}
