namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The process's <see cref="IActivityReporter"/>. The step, the place and the time of the last line are volatile (read
/// by the watchdog, the hang probe and the idle log on their own threads); the reasons are a stack under their own
/// lock. Moved from the SampleBot's Bot.Diagnostics at stage 14 of the architecture's migration, verbatim but for the statics.
/// </summary>
public sealed class ActivityReporter : IActivityReporter
{
    private readonly TimeProvider _time;
    private volatile string _step = "starting";
    private volatile string _where = "";
    private long _lastLogTicks;

    // Why the character does what the character does now: reasons nested as the work goes (the quest, a town trip in it, a chore in that).
    private readonly List<string> _reasons = [];

    /// <summary>A reporter whose times come from <paramref name="time"/> (the system's when none is given).</summary>
    public ActivityReporter(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _lastLogTicks = _time.GetUtcNow().UtcDateTime.Ticks;
    }

    /// <inheritdoc />
    public string Step
    {
        get => _step;
        set => _step = value;
    }

    /// <inheritdoc />
    public string Where
    {
        get => _where;
        set => _where = value;
    }

    /// <inheritdoc />
    public DateTime LastLogAt
    {
        get => new(Interlocked.Read(ref _lastLogTicks), DateTimeKind.Utc);
        set => Interlocked.Exchange(ref _lastLogTicks, value.ToUniversalTime().Ticks);
    }

    /// <inheritdoc />
    public void Logged() => LastLogAt = _time.GetUtcNow().UtcDateTime;

    /// <inheritdoc />
    public IReadOnlyList<string> Reasons
    {
        get
        {
            lock (_reasons)
                return [.. _reasons];
        }
    }

    /// <inheritdoc />
    public string Why
    {
        get
        {
            lock (_reasons)
                return _reasons.Count switch
                {
                    0 => "",
                    1 => _reasons[0],
                    _ => $"{_reasons[^1]}  ·  {_reasons[0]}",
                };
        }
    }

    /// <inheritdoc />
    public IDisposable Because(string reason)
    {
        lock (_reasons)
            _reasons.Add(reason);
        return new Reason(_reasons, reason);
    }

    private sealed class Reason(List<string> reasons, string why) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
                return;
            _done = true;
            lock (reasons)
            {
                var at = reasons.LastIndexOf(why);
                if (at >= 0)
                    reasons.RemoveRange(at, reasons.Count - at);
            }
        }
    }
}
