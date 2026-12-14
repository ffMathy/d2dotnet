namespace D2Dotnet.Automation.Windows;

/// <summary>How the game is attached (<see cref="GameAttachment.Attach"/>).</summary>
public sealed record GameAttachmentOptions
{
    /// <summary>
    /// The program's name: one of a name at a time plays (its mutex is <c>Local\D2Dotnet.&lt;name&gt;</c>), and a second
    /// one is told so by it.
    /// </summary>
    public required string InstanceName { get; init; }

    /// <summary>
    /// A look that sends no input: it may run beside a bot, the game is not started, and no hook is installed (its input
    /// refuses every send).
    /// </summary>
    public bool ReadOnly { get; init; }

    /// <summary>Whether a game that is not running is started (through the Battle.net app); on by default.</summary>
    public bool LaunchIfNotRunning { get; init; } = true;

    /// <summary>How long a started game may take to open its window: 3 minutes unless set.</summary>
    public TimeSpan LaunchTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Whether what is read of the game and the input sent are written down
    /// (<see cref="D2Dotnet.Automation.Diagnostics.Recording.SnapshotRecorder"/>), for replaying in tests.
    /// </summary>
    public bool Record { get; init; }
}
