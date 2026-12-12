using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The bot's game state and heartbeat (stage 16 of docs/architecture.md): what <c>Bot.Player()</c> did, cut in order
/// into the guards of D2Dotnet.Automation.World (<see cref="StopKeyGuard"/>, <see cref="DeathGuard"/>,
/// <see cref="AreaArrivalGuard"/>, <see cref="StuckWatchdog"/>), its read into a <see cref="CachedGameState"/> on the
/// process's generation (<see cref="BotClock.Generation"/>), and its screenshots into the <see cref="ProofTrail"/>, which
/// takes them on the guards' events.
/// </summary>
/// <remarks>
/// Stage 69 (step 3): their assembly (in the same order, the guards one ordered list, the stuck watchdog's stop logged
/// with a picture) is <c>AddD2Automation</c>'s, the stop key (End) <c>AddWindowsGameInput</c>'s; this is the bot's
/// view of the instances its provider resolves, a forwarder while the seams and the SampleBot's files reach them through
/// <see cref="Bot.Heart"/>. Their events are the provider's (one bot a provider: the title screen and the character
/// selection have no bot of their own since step 1).
/// </remarks>
internal sealed class BotHeartbeat(IServiceProvider services)
{
    /// <summary>The bot's events: the guards', the key moments of <see cref="Bot.Proof"/>.</summary>
    public IAutomationEvents Events { get; } = services.GetRequiredService<IAutomationEvents>();

    /// <summary>The game as the bot reads it, cached for a generation.</summary>
    public CachedGameState State { get; } = services.GetRequiredService<CachedGameState>();

    /// <summary>The guards in order: End, death, arrival, stuck.</summary>
    public Heartbeat Heartbeat { get; } = services.GetRequiredService<Heartbeat>();

    /// <summary>
    /// The heartbeat the clock's waits on the bot's thread beat (stage 23): <see cref="Heartbeat"/>, but out of a game,
    /// and while a death is being handled, the stop key alone.
    /// </summary>
    public WaitHeartbeat AtWaits { get; } = services.GetRequiredService<WaitHeartbeat>();

    /// <summary>The stop key's guard (End).</summary>
    public StopKeyGuard Stop { get; } = services.GetRequiredService<StopKeyGuard>();

    /// <summary>The death guard (suspended while she is brought back to life).</summary>
    public DeathGuard Death { get; } = services.GetRequiredService<DeathGuard>();

    /// <summary>The arrival guard (the area she is in, and when she came into it).</summary>
    public AreaArrivalGuard Arrival { get; } = services.GetRequiredService<AreaArrivalGuard>();

    /// <summary>The stuck watchdog.</summary>
    public StuckWatchdog Stuck { get; } = services.GetRequiredService<StuckWatchdog>();

    /// <summary>The screenshot trail of the run, when one runs.</summary>
    public ProofTrail Trail { get; } = services.GetRequiredService<ProofTrail>();
}
