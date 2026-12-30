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

    /// <summary>
    /// How lately a champion, unique or boss must have been brought lower than ever before for the character to be fighting it, and not stuck, however long: a minute.
    /// </summary>
    public TimeSpan Fighting { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// The last guard (Bot.cs's <c>WatchForStuck</c>): within the same 10 by 10 tiles of one level for more than five
/// minutes (a door that will not open, a warp that does not take them, a fight that goes nowhere), it publishes
/// <see cref="CharacterStuck"/> (the SampleBot logs it with a screenshot) and stops with an
/// <see cref="AutomationStoppedException"/>, so the cause is fixed rather than retried for hours. Time out of a game (a
/// new game being made) does not count, and a long fight that a boss is losing is no standstill.
/// </summary>
public sealed class StuckWatchdog : IHeartbeatGuard
{
    private readonly IAutomationEvents _events;
    private readonly IActivityReporter _reporter;
    private readonly StuckWatchdogOptions _options;
    private (AreaId Area, Point At) _settled;
    private DateTime _settledSince;
    private DateTime _lastSeen;
    private DateTime _hurtAt = DateTime.MinValue;
    private readonly Dictionary<UnitId, long> _lowest = [];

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
            ForgetGame();
            return;
        }

        // (Looked at in the last stretch alone: a read of the monsters at every beat for nothing otherwise.)
        if (now - _settledSince <= _options.Limit - _options.Fighting)
            return;
        // (Madawc, the last of the Ancients, held in one place and brought from 100 % to 11 % in four and a half minutes, was left there as "stuck", Korlic and Talic dead: whole again,
        // all three; run4548 22:05:13-22:10:44, 30 December 2026.)
        if (BroughtLower(context.State.Monsters))
            _hurtAt = now;
        if (now - _settledSince <= _options.Limit || now - _hurtAt <= _options.Fighting)
            return;
        var message = $"Stuck: within 10 tiles of {_settled.At} in {player.Area} for {(now - _settledSince).TotalMinutes:F0} minutes (doing: {_reporter.Step}).";
        _settledSince = now; // (the screenshot taken on the event reads the player again)
        _events.Publish(new CharacterStuck(message));
        throw new AutomationStoppedException(message);
    }

    /// <summary>Forgets whom the character was fighting: unit ids are those of one game only.</summary>
    public void ForgetGame()
    {
        _hurtAt = DateTime.MinValue;
        _lowest.Clear();
    }

    // Whether one that is no ordinary monster has less life than at any look before: one that heals as fast as it is hurt is not.
    private bool BroughtLower(IReadOnlyList<Monster> monsters)
    {
        var lower = false;
        foreach (var monster in monsters.Where(m => m.IsElite && m.IsEnemy))
        {
            var life = (long)(monster.GetStat(StatId.Life) ?? 0);
            var known = _lowest.TryGetValue(monster.Id, out var lowest);
            if (known && life >= lowest)
                continue;
            _lowest[monster.Id] = life;
            lower |= known;
        }

        return lower;
    }
}
