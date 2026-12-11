using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The third guard: notes when she comes into another area (<see cref="LastArea"/>, <see cref="ArrivedAt"/>) and
/// publishes <see cref="AreaEntered"/> (the proof trail takes its "arrived in" screenshot on it).
/// </summary>
public sealed class AreaArrivalGuard : IHeartbeatGuard
{
    private readonly IAutomationEvents _events;

    /// <summary>A guard publishing on <paramref name="events"/>.</summary>
    public AreaArrivalGuard(IAutomationEvents events)
    {
        ArgumentNullException.ThrowIfNull(events);
        _events = events;
    }

    /// <summary>After the death guard.</summary>
    public const int DefaultOrder = 300;

    /// <inheritdoc />
    public int Order => DefaultOrder;

    /// <summary>The area she was last seen in, or null before the first beat.</summary>
    public AreaId? LastArea { get; private set; }

    /// <summary>
    /// When she came into <see cref="LastArea"/> (the time of the beat that saw it), or null once taken (the SampleBot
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
}
