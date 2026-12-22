using System.ComponentModel;
using System.Diagnostics;

namespace D2Dotnet.Automation.Windows;

/// <summary>
/// What the bot's process asks of Windows while it plays (stage 65 of the architecture's migration, .claude/rules/state-lifetimes.md; moved from the
/// SampleBot's Program.cs): the timer's resolution at 1 ms, so its sleeps last as long as asked (the default timer wakes
/// every 15.6 ms: the hover override writes every few, and the bot's waits do not stretch), and no sleep of the system
/// (the computer slept from 22:14 to 09:53 with their mid-walk; the display may still turn off, the game keeps running).
/// And its own threads come before those of what else runs: with the machine busy (builds on every core, 14 December 2026,
/// 13:36), a wait of 50 ms took 516, nothing was pressed for four seconds, and the character died with potions in their belt.
/// All are undone on <see cref="Dispose"/>, as they were when the process ended.
/// </summary>
/// <remarks>
/// The system's state is the calling thread's: Windows drops it when that thread ends. Make one on a thread that lives
/// as long as the bot (the process's main thread), never on a pool thread an <c>await</c> resumed on.
/// </remarks>
public sealed class ProcessTuning : IDisposable
{
    private const uint TimerMilliseconds = 1;
    private readonly ProcessPriorityClass? _before;
    private bool _disposed;

    /// <summary>Sets the timer's resolution to 1 ms, keeps the system awake, from this thread, and puts this process before the others.</summary>
    public ProcessTuning()
    {
        Interop.timeBeginPeriod(TimerMilliseconds);
        Interop.SetThreadExecutionState(Interop.EsContinuous | Interop.EsSystemRequired);
        _before = Prioritize(ProcessPriorityClass.High);
    }

    // This process's priority set; what it was, or null when Windows would not.
    private static ProcessPriorityClass? Prioritize(ProcessPriorityClass priority)
    {
        try
        {
            using var own = Process.GetCurrentProcess();
            var before = own.PriorityClass;
            own.PriorityClass = priority;
            return before;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Gives the timer's resolution back and lets the system sleep again.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Interop.SetThreadExecutionState(Interop.EsContinuous);
        Interop.timeEndPeriod(TimerMilliseconds);
        if (_before is { } before)
            Prioritize(before);
    }
}
