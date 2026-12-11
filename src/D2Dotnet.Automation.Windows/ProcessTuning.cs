namespace D2Dotnet.Automation.Windows;

/// <summary>
/// What the bot's process asks of Windows while it plays (stage 65 of docs/architecture.md, section 8.1; moved from the
/// SampleBot's Program.cs): the timer's resolution at 1 ms, so its sleeps last as long as asked (the default timer wakes
/// every 15.6 ms: the hover override writes every few, and the bot's waits do not stretch), and no sleep of the system
/// (the computer slept from 22:14 to 09:53 with her mid-walk; the display may still turn off, the game keeps running).
/// Both are undone on <see cref="Dispose"/>, as they were when the process ended.
/// </summary>
/// <remarks>
/// The system's state is the calling thread's: Windows drops it when that thread ends. Make one on a thread that lives
/// as long as the bot (the process's main thread), never on a pool thread an <c>await</c> resumed on.
/// </remarks>
public sealed class ProcessTuning : IDisposable
{
    private const uint TimerMilliseconds = 1;
    private bool _disposed;

    /// <summary>Sets the timer's resolution to 1 ms and keeps the system awake, from this thread.</summary>
    public ProcessTuning()
    {
        Interop.timeBeginPeriod(TimerMilliseconds);
        Interop.SetThreadExecutionState(Interop.EsContinuous | Interop.EsSystemRequired);
    }

    /// <summary>Gives the timer's resolution back and lets the system sleep again.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Interop.SetThreadExecutionState(Interop.EsContinuous);
        Interop.timeEndPeriod(TimerMilliseconds);
    }
}
