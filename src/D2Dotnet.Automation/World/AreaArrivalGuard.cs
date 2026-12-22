using D2Dotnet.Automation.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The third guard: notes when the character comes into another area (<see cref="LastArea"/>, <see cref="ArrivedAt"/>) and
/// publishes <see cref="AreaEntered"/> (the proof trail takes its "arrived in" screenshot on it).
/// </summary>
public sealed partial class AreaArrivalGuard : IHeartbeatGuard
{
    private readonly IAutomationEvents _events;
    private readonly ILogger _logger;

    /// <summary>A guard publishing on <paramref name="events"/>.</summary>
    public AreaArrivalGuard(IAutomationEvents events)
        : this(events, null)
    {
    }

    /// <summary>A guard publishing on <paramref name="events"/>, logging the first move in an area on <paramref name="logger"/>.</summary>
    /// <param name="events">Where <see cref="AreaEntered"/> is published.</param>
    /// <param name="logger">The line of <see cref="NoteFirstMove"/> (none when null).</param>
    public AreaArrivalGuard(IAutomationEvents events, ILogger<AreaArrivalGuard>? logger)
    {
        ArgumentNullException.ThrowIfNull(events);
        _events = events;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>After the death guard.</summary>
    public const int DefaultOrder = 300;

    /// <inheritdoc />
    public int Order => DefaultOrder;

    /// <summary>The area the character was last seen in, or null before the first beat.</summary>
    public AreaId? LastArea { get; private set; }

    /// <summary>
    /// When the character came into <see cref="LastArea"/> (the time of the beat that saw it), or null once taken (the SampleBot
    /// logs how long the first move there took, once an area, and clears it).
    /// </summary>
    public DateTime? ArrivedAt { get; set; }

    /// <inheritdoc />
    public void Check(HeartbeatContext context)
    {
        var player = context.Player;
        if (player.Area != LastArea)
        {
            LastArea = player.Area;
            ArrivedAt = context.Now.UtcDateTime;
            _events.Publish(new AreaEntered(player.Area));
        }
    }

    // Stage 69 (step 3) of the architecture's migration: the SampleBot's Bot.NoteFirstMove (Bot.Diagnostics.cs), moved here
    // verbatim, its line through ILogger in the same words.

    /// <summary>
    /// The time from arriving in an area to their first move there (a walk step or a teleport), logged once an area: the
    /// first call after an arrival logs it and clears <see cref="ArrivedAt"/>.
    /// </summary>
    /// <param name="area">The area the character moves in.</param>
    /// <param name="how">How the character moves ("walking", "teleporting"...).</param>
    public void NoteFirstMove(AreaId area, string how)
    {
        if (ArrivedAt is not { } arrived)
            return;
        LogFirstMove(_logger, $"Moving ({how}) {(DateTime.UtcNow - arrived).TotalSeconds:F1} s after arriving in {area}.");
        ArrivedAt = null;
    }

    // (The line made as Bot.Log's was, its number in the current culture.)
    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void LogFirstMove(ILogger logger, string line);
}
