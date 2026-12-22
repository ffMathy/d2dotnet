namespace D2Dotnet.Automation.Tests;

/// <summary>What the bot works out beside their play, done where it is asked; or, while held, not before the test says so.</summary>
public sealed class BesideOwnPlay : TaskScheduler
{
    private readonly List<Task> _waiting = [];

    /// <summary>True: what is asked waits for <see cref="Run"/>.</summary>
    public bool Held { get; set; }

    /// <summary>How much waits.</summary>
    public int Waiting => _waiting.Count;

    /// <summary>Does what waits.</summary>
    public void Run()
    {
        Task[] waiting = [.. _waiting];
        _waiting.Clear();
        Array.ForEach(waiting, t => TryExecuteTask(t));
    }

    /// <inheritdoc/>
    protected override void QueueTask(Task task)
    {
        if (Held)
            _waiting.Add(task);
        else
            TryExecuteTask(task);
    }

    /// <inheritdoc/>
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => !Held && !taskWasPreviouslyQueued && TryExecuteTask(task);

    /// <inheritdoc/>
    protected override IEnumerable<Task>? GetScheduledTasks() => _waiting;
}
