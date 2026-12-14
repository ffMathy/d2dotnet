using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Windows;

// Moved verbatim from the SampleBot's BotHeartbeat.cs at stage 69 (step 3) of docs/architecture.md: the stop key the
// heartbeat's first guard reads (StopKeyGuard), registered by AddWindowsGameInput.

/// <summary>The stop key of the SampleBot: End, held down (read with GetAsyncKeyState, as Bot.Player() read it).</summary>
public sealed class EndKey : IStopKey
{
    /// <inheritdoc />
    public bool IsPressed => Interop.IsKeyDown(Interop.VkEnd);
}
