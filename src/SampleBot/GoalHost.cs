using Microsoft.Extensions.Hosting;

/// <summary>
/// The bot's run as the Generic Host's background service (stage 65 of docs/architecture.md, sections 7.3 and 9): it
/// makes the game's provider, enters the game (title screen, offline character, game) and plays the run the options ask for
/// (<see cref="RunAsync"/>, Program.cs's run moved verbatim), then stops the host. Its <see cref="ExitCodeAsync"/> is the
/// process's exit code, as Program.cs returned it: 0 done, 1 not started (no game, another bot running, no hook) or
/// stopped by the host (Ctrl+C), 2 stopped or fled. An exception the run does not handle is thrown again from
/// <see cref="ExitCodeAsync"/>, so the process ends on it as it did before.
/// </summary>
internal sealed partial class GoalHost(BotOptions options, RunningBot running, IHostApplicationLifetime lifetime) : BackgroundService
{
    private readonly TaskCompletionSource<Task<int>> _run = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationToken _stopping;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        // Off the host's start: the run (the game launched, the title screen, a minute or more) goes on the pool, so the
        // host has started (and Ctrl+C is heard) while it plays.
        await Task.Yield();
        var run = RunAsync(stoppingToken);
        _run.TrySetResult(run);
        try
        {
            await run;
        }
        finally
        {
            // The run is over (done, stopped or failed): so is the host.
            lifetime.StopApplication();
        }
    }

    /// <summary>
    /// The run's exit code, once it ended: 1 when the host's stop (Ctrl+C) cancelled it, or when the host stopped before
    /// it began; its exception again when it failed.
    /// </summary>
    public async Task<int> ExitCodeAsync()
    {
        if (!_run.Task.IsCompleted)
            return 1;
        var run = await _run.Task;
        try
        {
            return await run;
        }
        // The host's stop, cancelling the run's token: caught at the scope that owns the token (section 7.2).
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Stopped: the host is stopping.");
            return 1;
        }
    }
}
