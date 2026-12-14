using D2Dotnet.Automation.Diagnostics;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Navigation;

// The SampleBot's Bot.Timed: times a part of the walk; logs "Slow: <what> took N ms." when it took over 100 ms (where
// the character idles), without what was spent on fights, trips and other timed parts inside it, named behind. The time is the clock's TimeProvider (the system's in the bot, so the same as its Stopwatch).
internal readonly struct SlowTimer : IDisposable
{
    private readonly ILogger _logger;
    private readonly string _what;
    private readonly SpentTime _spent;

    public SlowTimer(TimeProvider time, ILogger logger, string what)
    {
        (_logger, _what) = (logger, what);
        _spent = new SpentTime(time, what);
    }

    public void Dispose()
    {
        var ms = _spent.OwnMilliseconds;
        _spent.Dispose();
        if (ms > 100)
            NavigationLog.Line(_logger, $"Slow: {_what} took {ms:F0} ms{_spent.Within()}.");
    }
}

// The walk's lines, in the bot's words.
internal static partial class NavigationLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    public static partial void Line(ILogger logger, string line);
}
