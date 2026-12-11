namespace D2Dotnet.Automation.World;

/// <summary>
/// The one sync-over-async allowed (stage 60 of docs/architecture.md), while the automation turns asynchronous from the
/// bottom up: a synchronous caller above a namespace already made asynchronous (World and Steps at stage 60, Movement
/// and Navigation at 61, Combat and Survival at 62, Town, Items, Interaction and Session at 63) runs the asynchronous
/// member through <see cref="Run(Func{Task})"/>, which blocks its thread until the task ends and throws the task's own
/// exception (not an <see cref="AggregateException"/>), so an <see cref="AutomationInterruptedException"/> reaches the
/// caller as before. Deleted at stage 64, once the activities, quests and goals are asynchronous too.
/// </summary>
/// <remarks>
/// <para>
/// Safe because the bot's thread has no <see cref="SynchronizationContext"/>: the awaits inside resume on the thread
/// pool, never on the blocked thread, so nothing waits for itself. A caller that has one (a window's thread) has it set
/// aside for the run, so the same holds there.
/// </para>
/// <para>
/// The heartbeat still beats: the clock's safe point is the flow's (<see cref="IGameClock.BeatOn"/>), so an awaited
/// wait on a pool thread beats the heartbeat of the thread blocked here, and is shown as its wait.
/// </para>
/// <para>
/// <c>GetAwaiter().GetResult()</c> is banned elsewhere in the automation projects and the SampleBot
/// (BannedSymbols.Waits.txt).
/// </para>
/// </remarks>
public static class SyncBridge
{
    /// <summary>Runs <paramref name="work"/> and blocks until it ends; its exception is thrown as it is.</summary>
    public static void Run(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var context = SynchronizationContext.Current;
        if (context is not null)
            SynchronizationContext.SetSynchronizationContext(null);
        try
        {
#pragma warning disable RS0030 // The one sync-over-async allowed (see the type).
            work().GetAwaiter().GetResult();
#pragma warning restore RS0030
        }
        finally
        {
            if (context is not null)
                SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    /// <summary>Runs <paramref name="work"/> and blocks until it ends; its result, or its exception thrown as it is.</summary>
    public static T Run<T>(Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var context = SynchronizationContext.Current;
        if (context is not null)
            SynchronizationContext.SetSynchronizationContext(null);
        try
        {
#pragma warning disable RS0030 // The one sync-over-async allowed (see the type).
            return work().GetAwaiter().GetResult();
#pragma warning restore RS0030
        }
        finally
        {
            if (context is not null)
                SynchronizationContext.SetSynchronizationContext(context);
        }
    }
}
