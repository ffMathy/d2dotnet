using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Tests.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.World;

// Stage 69 (step 3) of the architecture's migration: the heartbeat as AddD2Automation registers it, BotHeartbeat's assembly in
// the same order: the guards one ordered list (End, the death, the arrival, the stuck watchdog at five minutes), the
// game state and the heartbeat the IGameState and IHeartbeat, the beat at waits over them, and the stuck watchdog's stop
// logged with a picture; and the arrival guard's first move in an area, logged once (was Bot.NoteFirstMove).
public sealed partial class HeartbeatTests
{
    private sealed class Lines : ILoggerProvider, ILogger
    {
        public List<string> Logged { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Logged)
                Logged.Add(formatter(state, exception));
        }
    }

    private static (ServiceProvider Provider, ProofTrailTests.RecordingScreenshots Shots, Lines Lines, Key Key) Registered(MainPlayer? player)
    {
        // (As NewState makes them: the replayed parts never reach the game data.)
        var data = (D2Dotnet.Data.GameDatabase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(D2Dotnet.Data.GameDatabase));
        var reader = new GameReader(new GameProcess(new NoMemory()), data, default(GameOffsets)) { Source = new PartsSource { Player = player } };
        var generation = new GameStateGeneration();
        var shots = new ProofTrailTests.RecordingScreenshots(Path.GetTempPath());
        var lines = new Lines();
        var key = new Key();
        var provider = new ServiceCollection()
            .AddSingleton(reader)
            .AddSingleton(generation)
            .AddSingleton<IStopKey>(key)
            .AddSingleton<IScreenshots>(shots)
            .AddSingleton<ILoggerProvider>(lines)
            .AddD2Automation()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        return (provider, shots, lines, key);
    }

    [Fact]
    public void AddD2Automation_RegistersTheHeartbeat_InBotPlayersOrder()
    {
        var (provider, _, _, key) = Registered(Alive());
        using var owned = provider;
        var heartbeat = provider.GetRequiredService<Heartbeat>();
        Assert.Equal([typeof(StopKeyGuard), typeof(DeathGuard), typeof(AreaArrivalGuard), typeof(StuckWatchdog), typeof(WalkedGround)],
            heartbeat.Guards.Select(g => g.GetType()));
        Assert.Same(provider.GetRequiredService<StopKeyGuard>(), heartbeat.Guards[0]);
        Assert.Same(provider.GetRequiredService<DeathGuard>(), heartbeat.Guards[1]);
        Assert.Same(provider.GetRequiredService<AreaArrivalGuard>(), heartbeat.Guards[2]);
        Assert.Same(provider.GetRequiredService<StuckWatchdog>(), heartbeat.Guards[3]);
        Assert.Same(heartbeat, provider.GetRequiredService<IHeartbeat>());
        Assert.Same(provider.GetRequiredService<CachedGameState>(), provider.GetRequiredService<IGameState>());
        Assert.Equal(TimeSpan.FromMinutes(5), provider.GetRequiredService<StuckWatchdogOptions>().Limit);
        Assert.NotNull(provider.GetRequiredService<WaitHeartbeat>());

        // A beat notes the area on the guard the trail reads, and End stops it.
        heartbeat.Beat();
        Assert.Equal(AreaId.BloodMoor, provider.GetRequiredService<AreaArrivalGuard>().LastArea);
        key.IsPressed = true;
        Assert.Equal("End pressed.", Assert.Throws<AutomationStoppedException>(heartbeat.Beat).Message);
    }

    [Fact]
    public void TheStuckStop_IsLoggedWithAPicture_ThroughTheRegisteredTrail()
    {
        var (provider, shots, lines, _) = Registered(Alive());
        using var owned = provider;
        _ = provider.GetRequiredService<Heartbeat>();
        provider.GetRequiredService<IAutomationEvents>().Publish(new CharacterStuck("Stuck in the Blood Moor for 5 minutes."));
        // (Taken in the background, in the screenshots' own folder: ScreenshotLater.)
        Assert.Single(shots.Calls, c => c.StartsWith("Save . ", StringComparison.Ordinal) && c.EndsWith(" Stuck in the Blood Moor for 5 minutes. True", StringComparison.Ordinal));
        Assert.Contains("Stuck in the Blood Moor for 5 minutes.", lines.Logged);
    }

    [Fact]
    public void TheFirstMoveInAnArea_IsLoggedOnce()
    {
        var (provider, _, lines, _) = Registered(Alive());
        using var owned = provider;
        var arrival = provider.GetRequiredService<AreaArrivalGuard>();
        arrival.NoteFirstMove(AreaId.BloodMoor, "walking"); // no arrival seen yet: nothing
        provider.GetRequiredService<Heartbeat>().Beat();
        Assert.NotNull(arrival.ArrivedAt);
        arrival.NoteFirstMove(AreaId.BloodMoor, "teleporting");
        arrival.NoteFirstMove(AreaId.BloodMoor, "walking");
        Assert.Null(arrival.ArrivedAt);
        var moved = Assert.Single(lines.Logged, l => l.StartsWith("Moving", StringComparison.Ordinal));
        Assert.Matches(@"^Moving \(teleporting\) \d+[.,]\d s after arriving in BloodMoor\.$", moved);
    }
}
