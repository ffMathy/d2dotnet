using D2Dotnet.Game;

namespace D2Dotnet.Automation.Diagnostics;

// Moved verbatim from the SampleBot's static Bot.Log at stage 69 (step 1) of the architecture's migration: the reporter's
// "a line was logged" (the watchdog reads its time), the line published on the events (the overlay's last events take
// it from there), and the console line, "[HH:mm:ss] message", byte for byte as before (the supervisor and the Idle and
// Slow tooling read it), through the injected writer (the console's, in the bot).

/// <summary>
/// The bot's log: each line noted by the reporter, published as a <see cref="LogWritten"/> and written as
/// <c>[HH:mm:ss] message</c>.
/// </summary>
public sealed class ActivityLog
{
    private readonly IActivityReporter _reporter;
    private readonly IAutomationEvents _events;
    private readonly TextWriter _output;

    /// <summary>A log noting its lines on <paramref name="reporter"/> and <paramref name="events"/>, written to <paramref name="output"/>.</summary>
    /// <param name="reporter">Notes when a line was last logged.</param>
    /// <param name="events">Where each line is published.</param>
    /// <param name="output">Where each line is written (the console, in the bot).</param>
    public ActivityLog(IActivityReporter reporter, IAutomationEvents events, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(output);
        (_reporter, _events, _output) = (reporter, events, output);
    }

    /// <summary>
    /// The class of the character the lines are about, asked at each line (null, the default: none known yet). A line is
    /// written of a woman ("she", "her") and put in a man's words for a male class (<see cref="Pronouns.Say"/>), as the
    /// overlay's texts are.
    /// </summary>
    // (The user, 22 December 2026, of a Druid's log saying "she": "Stop referring to a male character as she.")
    public Func<CharacterClass?> About { get; set; } = () => null;

    /// <summary>Logs <paramref name="message"/>.</summary>
    /// <param name="message">The line, in a player's words.</param>
    public void Write(string message)
    {
        message = Pronouns.Say(message, About());
        // (Stage 14: the time of the line is the reporter's, the overlay takes the line from the event bus.)
        _reporter.Logged();
        _events.Publish(new LogWritten(message));
        _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
    }
}
