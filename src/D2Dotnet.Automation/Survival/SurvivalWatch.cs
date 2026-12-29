using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// Their life looked at on a thread of its own, every <see cref="SurvivalCheck.AtLeastEvery"/>, whenever the bot's own flow has
/// not beaten its heart for longer than <see cref="Stale"/> (a path searched, a level's map made: nothing waited for, so no
/// beat). It drinks from the belt at once; a flight out of the game it starts by opening the game's menu, which stops a
/// single-player game at once, and holds the flow's other sends back until the flow takes the flight at its next beat
/// (<see cref="SurvivalGuard"/>); a flight to town is only kept for it. While the flow beats, it does nothing: the heartbeat's
/// own check looks then (.claude/rules/flow-and-interrupts.md).
/// </summary>
/// <param name="check">The survival check (its lock shared with the flow's checks).</param>
/// <param name="heartbeat">The flow's heartbeat, whose last beat tells whether the flow looks itself.</param>
/// <param name="reader">The game's memory, read anew on this thread.</param>
/// <param name="input">The input: one send at a time, the flow's or this watch's.</param>
/// <param name="clock">The waits between two looks.</param>
/// <param name="logger">The log line of each act.</param>
// (run2948 01:31:57: full life to dead in 4.3 s at the Countess; runs 2948 to 2950: between two looks at their life up to 924 ms
// while the bot searched a path, 1 pack in 100 over 559 ms.)
public sealed class SurvivalWatch(Lazy<SurvivalCheck> check, Heartbeat heartbeat, GameReader reader, Lazy<InstrumentedGameInput?> input, IGameClock clock,
    ILogger<SurvivalWatch>? logger = null) : GameWatcher
{
    /// <summary>How long the flow may go without a beat before the watch looks for it: two of the checks' spacing.</summary>
    public static readonly TimeSpan Stale = SurvivalCheck.AtLeastEvery * 2;

    /// <summary>How long at most the flow's sends are held back after the game's menu was opened for a flight.</summary>
    // (A cap: the flow takes the flight at its next beat, which a path search delays by a second at most, runs 2948-2950.)
    public static readonly TimeSpan HoldAtMost = TimeSpan.FromSeconds(5);

    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;

    /// <summary>The looks made, and the acts (a drink, a flight) among them.</summary>
    public (int Looks, int Acts) Counts => (Volatile.Read(ref _looks), Volatile.Read(ref _acts));

    private int _looks, _acts;

    /// <inheritdoc />
    public override void Start()
    {
        var stopping = Stopping;
        var thread = new Thread(() =>
        {
            Heartbeat.WatchOnThisThread();
            while (!stopping.IsCancellationRequested)
            {
                clock.Sleep(SurvivalCheck.AtLeastEvery, "SurvivalWatch");
                try
                {
                    Look();
                }
                catch (Exception error) when (error is not AutomationInterruptedException || error is NotInGameException)
                {
                    // (A read torn by a load or a game left: the next look reads anew. The level's map asked for as the character leaves the game says so by an interrupt, which ended
                    // the process from this thread; run4411 08:28:39, 29 December 2026. No other comes here: a beat on
                    // this thread runs no guard, Heartbeat.WatchOnThisThread.)
                    _logger.LogDebug(error, "The survival watch's look failed");
                }
            }
        }) { IsBackground = true, Name = "Survival watch" };
        DetachedStart.Run(thread.Start);
    }

    /// <summary>One look: nothing while the flow beats, or the character is not in the field.</summary>
    public void Look()
    {
        if (DateTimeOffset.UtcNow - heartbeat.LastBeat < Stale)
            return;
        var menus = reader.ReadMenus();
        if (menus.LoadingScreen || menus.QuitMenu || reader.ReadMainPlayer() is not { } character || character.Area == AreaId.None || character.Area.IsTown()
            || DeathGuard.IsDead(character))
            return;
        Interlocked.Increment(ref _looks);
        if (check.Value.CheckOffThread(character) is not { } acted)
            return;
        Interlocked.Increment(ref _acts);
        try
        {
            if (acted.Action == SurvivalAction.LeaveGame && input.Value is { } sends)
            {
                // The game stopped at once: the menu up, with nothing of the flow sent onto it till it leaves through it.
                sends.SendThenHold(i => i.PressKey(VirtualKeys.Escape), HoldAtMost);
                _logger.LogInformation("The game's menu opened while the bot was busy: the game stands still until the character leaves it.");
            }
        }
        finally
        {
            // (Only now the flow sees the flight: had it seen it first, it would open the menu itself, and the Escape above
            // close it again.)
            check.Value.PublishFlight();
        }
    }
}
