namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// Something that happened in the automation, published on <see cref="IAutomationEvents"/> for whoever shows or keeps
/// it (the overlay, the proof trail, the log): library code never draws or takes a screenshot itself (docs/architecture.md,
/// principle 12).
/// </summary>
public abstract record AutomationEvent;

/// <summary>A line was logged (the bot's log: what the overlay's recent lines and events are made of).</summary>
/// <param name="Message">The line, without its time.</param>
public sealed record LogWritten(string Message) : AutomationEvent;
