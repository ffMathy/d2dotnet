using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Navigation;

// The SampleBot's Bot.Timed: times a part of the walk; logs "Slow: <what> took N ms." when it took over 100 ms (where
// the character idles). The time is the clock's TimeProvider (the system's in the bot, so the same as its Stopwatch).
internal readonly struct SlowTimer : IDisposable
{
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _what;
    private readonly long _start;

    public SlowTimer(TimeProvider time, ILogger logger, string what)
    {
        (_time, _logger, _what) = (time, logger, what);
        _start = time.GetTimestamp();
    }

    public void Dispose()
    {
        var ms = _time.GetElapsedTime(_start).TotalMilliseconds;
        if (ms > 100)
            NavigationLog.Line(_logger, $"Slow: {_what} took {ms:F0} ms.");
    }
}

// The walk's lines, in the bot's words.
internal static partial class NavigationLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    public static partial void Line(ILogger logger, string line);
}
