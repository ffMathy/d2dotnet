using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// A long pure computation (a path search) run on a pool thread while the bot's flow waits for it through the clock, so the
/// heartbeat (their life, the stop key, a death) beats through it. The searches round monsters took up to 1.3 s with no look at
/// their life among 18 of them (run2735 05:40:16 "walking to their mercenary (finding the path)", 05:45:24 "walking to
/// DoomKnight"). The computation only reads what it is given and sends no input; when a beat ends the wait (an interrupt), it
/// runs out unread.
/// </summary>
internal static class BesideTheFlow
{
    // How often the flow looks in while the computation runs.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(10);

    /// <summary>What <paramref name="compute"/> gives of <paramref name="input"/>, computed beside the flow, which does <paramref name="meanwhile"/> at every look.</summary>
    public static async Task<TResult> BesideTheFlowAsync<TInput, TResult>(this IGameClock clock, TInput input, Func<TInput, TResult> compute,
        Action? meanwhile, CancellationToken cancellationToken)
    {
        var task = Task.Run(() => compute(input), CancellationToken.None);
        while (!task.IsCompleted)
        {
            meanwhile?.Invoke();
            await clock.DelayAsync(Look, "Walker.PathSearch", cancellationToken).ConfigureAwait(false);
        }

        return await task.ConfigureAwait(false);
    }
}
