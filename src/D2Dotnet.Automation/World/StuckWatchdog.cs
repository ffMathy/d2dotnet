using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>How <see cref="StuckWatchdog"/> tells the character is stuck (.claude/rules/roles-and-registration.md).</summary>
public sealed record StuckWatchdogOptions
{
    /// <summary>Subtiles either way from where the character settled: 25, 10 tiles across.</summary>
    public int Box { get; init; } = 25;

    /// <summary>How long the character may stay within the box before the automation stops: five minutes.</summary>
    public TimeSpan Limit { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>A gap between two beats longer than this (time out of a game, a new game being made) starts afresh: 30 s.</summary>
    public TimeSpan AwayGap { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// The last guard (Bot.cs's <c>WatchForStuck</c>): within the same 10 by 10 tiles of one level for more than five
/// minutes (a door that will not open, a warp that does not take them, a fight that goes nowhere), it publishes
/// <see cref="CharacterStuck"/> (the SampleBot logs it with a screenshot) and stops with an
/// <see cref="AutomationStoppedException"/>, so the cause is fixed rather than retried for hours. Time out of a game (a
/// new game being made) does not count.
/// </summary>
public sealed class StuckWatchdog : IHeartbeatGuard
{
    private readonly IAutomationEvents _events;
    private readonly IActivityReporter _reporter;
    private readonly StuckWatchdogOptions _options;
    private (AreaId Area, Point At) _settled;
    private DateTime _settledSince;
    private DateTime _lastSeen;

    /// <summary>
    /// A watchdog publishing on <paramref name="events"/>, naming the step of <paramref name="reporter"/>, its first
    /// times from <paramref name="time"/> (the system's when none is given).
    /// </summary>
    public StuckWatchdog(IAutomationEvents events, IActivityReporter reporter, StuckWatchdogOptions? options = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(reporter);
        (_events, _reporter, _options) = (events, reporter, options ?? new StuckWatchdogOptions());
        _settledSince = _lastSeen = (time ?? TimeProvider.System).GetUtcNow().UtcDateTime;
    }

    /// <summary>The last of the default guards.</summary>
    public const int DefaultOrder = 400;

    /// <inheritdoc />
    public int Order => DefaultOrder;

    /// <inheritdoc />
    public void Check(HeartbeatContext context)
    {
        var player = context.Player;
        var now = context.Now.UtcDateTime;
        var away = now - _lastSeen > _options.AwayGap;
        _lastSeen = now;
        if (away || player.Area != _settled.Area
            || Math.Abs(player.Position.X - _settled.At.X) > _options.Box || Math.Abs(player.Position.Y - _settled.At.Y) > _options.Box)
        {
            _settled = (player.Area, player.Position);
            _settledSince = now;
            return;
        }

        if (now - _settledSince <= _options.Limit)
            return;
        var message = $"Stuck: within 10 tiles of {_settled.At} in {player.Area} for {(now - _settledSince).TotalMinutes:F0} minutes (doing: {_reporter.Step}).";
        _settledSince = now; // (the screenshot taken on the event reads the player again)
        _events.Publish(new CharacterStuck(message));
        throw new AutomationStoppedException(message);
    }
}
