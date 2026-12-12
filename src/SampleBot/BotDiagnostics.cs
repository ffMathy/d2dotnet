using D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The process singletons of D2Dotnet.Automation.Diagnostics the bot's static members forward to (Bot.Step, Why,
/// Because, Where, Log, InputCount and LastInputAt; stage 14 of docs/architecture.md): the composition root registers
/// these same instances, so what is resolved from it and what the forwarders reach is one state. The forwarders go at
/// stage 69, and these with them.
/// </summary>
internal static class BotDiagnostics
{
    /// <summary>What she is doing, where and why, and when a line was last logged.</summary>
    public static ActivityReporter Reporter { get; } = new();

    /// <summary>The inputs sent to the game, and when the last went.</summary>
    public static InputStats Inputs { get; } = new();

    /// <summary>The bot's events (a line logged: the overlay shows it).</summary>
    public static AutomationEventBus Events { get; } = new();

    /// <summary>
    /// The bot's log (stage 69: the library's ActivityLog, Bot.Log's body): the reporter's and the events' above, the
    /// console's lines.
    /// </summary>
    public static ActivityLog Log { get; } = new(Reporter, Events, Console.Out);

    /// <summary>
    /// The overlay's last frame (stage 68: was the static Overlay.Frame()), laid over the screenshots, which the game's
    /// capture takes without it.
    /// </summary>
    public static D2Dotnet.Overlay.OverlayImageStore OverlayImages { get; } = new();
}
