namespace D2Dotnet.Automation.World;

/// <summary>
/// Starts a thread, a timer or pool work off the calling flow (stage 60 of the architecture's migration): with the execution
/// context's flow suppressed, so what it runs does not carry the flow's safe point (<see cref="IGameClock.BeatOn"/>) and
/// its clock waits never beat the bot's heartbeat from another thread (a guard's exception there would end a timer's
/// callback, not the bot's step).
/// </summary>
public static class DetachedStart
{
    /// <summary>Runs <paramref name="start"/> (which starts the thread, timer or task) with the flow suppressed.</summary>
    public static void Run(Action start)
    {
        ArgumentNullException.ThrowIfNull(start);
        if (ExecutionContext.IsFlowSuppressed())
        {
            start();
            return;
        }

        using (ExecutionContext.SuppressFlow())
            start();
    }

    /// <summary>Runs <paramref name="start"/> (which starts the thread, timer or task) with the flow suppressed; what it returns.</summary>
    public static T Run<T>(Func<T> start)
    {
        ArgumentNullException.ThrowIfNull(start);
        if (ExecutionContext.IsFlowSuppressed())
            return start();
        using (ExecutionContext.SuppressFlow())
            return start();
    }
}
