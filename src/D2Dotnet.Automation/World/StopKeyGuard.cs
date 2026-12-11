namespace D2Dotnet.Automation.World;

/// <summary>Whether the player asks the automation to stop (the SampleBot: End held down).</summary>
public interface IStopKey
{
    /// <summary>True while the stop is asked for.</summary>
    bool IsPressed { get; }
}

/// <summary>
/// The first guard (the first line of <c>Bot.Player()</c>): the stop key pressed ends the automation with an
/// <see cref="AutomationStoppedException"/> ("End pressed."), before the game is read.
/// </summary>
public sealed class StopKeyGuard : IHeartbeatGuard
{
    private readonly IStopKey _key;

    /// <summary>A guard on <paramref name="key"/>.</summary>
    public StopKeyGuard(IStopKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        _key = key;
    }

    /// <summary>The order of the default guards: the stop key first.</summary>
    public const int DefaultOrder = 100;

    /// <inheritdoc />
    public int Order => DefaultOrder;

    /// <summary>The reason the stop gives.</summary>
    public string Reason { get; init; } = "End pressed.";

    /// <inheritdoc />
    public void Check(HeartbeatContext context)
    {
        if (_key.IsPressed)
            throw new AutomationStoppedException(Reason);
    }
}
