using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;

/// <summary>
/// The bot's game state and heartbeat (stage 16 of docs/architecture.md): what <c>Bot.Player()</c> did, cut in order
/// into the guards of D2Dotnet.Automation.World (<see cref="StopKeyGuard"/>, <see cref="DeathGuard"/>,
/// <see cref="AreaArrivalGuard"/>, <see cref="StuckWatchdog"/>), its read into a <see cref="CachedGameState"/> on the
/// process's generation (<see cref="BotClock.Generation"/>), and its screenshots into the <see cref="ProofTrail"/>, which
/// takes them on the guards' events. One for each <see cref="Bot"/>, with a bus of its own: the trail and the reaction
/// to being stuck were each bot's, and stay so (the bots of the title screen and the character selection never see
/// the main bot's events). The game-scoped bus of section 7.3 takes its place once the bot is resolved from a game scope.
/// </summary>
internal sealed class BotHeartbeat
{
    public BotHeartbeat(Bot bot)
    {
        State = new CachedGameState(bot.Reader, Generation);
        Death = new DeathGuard(Events);
        Arrival = new AreaArrivalGuard(Events);
        Stuck = new StuckWatchdog(Events, BotDiagnostics.Reporter, new StuckWatchdogOptions { Limit = Bot.StuckLimit });
        Stop = new StopKeyGuard(new EndKey());
        Heartbeat = new Heartbeat([Stop, Death, Arrival, Stuck], State);
        AtWaits = new WaitHeartbeat(Heartbeat, State, Death, Stop);
        Trail = new ProofTrail(bot, Events);
        // Stuck: logged with a screenshot (in the trail when one runs), before the stop (Bot.cs's WatchForStuck).
        Events.Subscribe<CharacterStuck>(e => bot.Failure(e.Message));
    }

    /// <summary>The bot's events: the guards', the key moments of <see cref="Bot.Proof"/>.</summary>
    public AutomationEventBus Events { get; } = new();

    /// <summary>The game as the bot reads it, cached for a generation.</summary>
    public CachedGameState State { get; }

    /// <summary>The guards in order: End, death, arrival, stuck.</summary>
    public Heartbeat Heartbeat { get; }

    /// <summary>
    /// The heartbeat the clock's waits on the bot's thread beat (stage 23): <see cref="Heartbeat"/>, but out of a game,
    /// and while a death is being handled, the stop key alone.
    /// </summary>
    public WaitHeartbeat AtWaits { get; }

    /// <summary>The stop key's guard (End).</summary>
    public StopKeyGuard Stop { get; }

    /// <summary>The death guard (suspended while she is brought back to life).</summary>
    public DeathGuard Death { get; }

    /// <summary>The arrival guard (the area she is in, and when she came into it).</summary>
    public AreaArrivalGuard Arrival { get; }

    /// <summary>The stuck watchdog.</summary>
    public StuckWatchdog Stuck { get; }

    /// <summary>The screenshot trail of the run, when one runs.</summary>
    public ProofTrail Trail { get; }
}

/// <summary>The stop key of the SampleBot: End, held down (read with GetAsyncKeyState, as Bot.Player() read it).</summary>
internal sealed class EndKey : IStopKey
{
    public bool IsPressed => Interop.IsKeyDown(Interop.VkEnd);
}
