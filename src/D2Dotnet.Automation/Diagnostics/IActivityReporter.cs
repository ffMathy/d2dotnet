namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// What the character is doing and why, for the panel, the watchdog and the log (replaces the static Bot.Step, Why, Because,
/// Reasons, Where and _lastLog of the SampleBot; .claude/rules/roles-and-registration.md). Thread-safe.
/// </summary>
/// <remarks>
/// Default <see cref="ActivityReporter"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IActivityReporter"/></example>
public interface IActivityReporter
{
    /// <summary>What the character is doing now (the panel shows it; the watchdog names it when nothing moves).</summary>
    string Step { get; set; }

    /// <summary>Where in the walk or the potion checks the character is (for the hang probe: the step alone did not say).</summary>
    string Where { get; set; }

    /// <summary>A reason for what follows, until the returned scope is disposed (see <see cref="Why"/>).</summary>
    IDisposable Because(string reason);

    /// <summary>The reasons now, outermost (the quest) first.</summary>
    IReadOnlyList<string> Reasons { get; }

    /// <summary>Why the character does what the character does now: the innermost reason, and the outermost (the quest) when it is another.</summary>
    string Why { get; }

    /// <summary>When a line was last logged (UTC), or the watchdog last let a quiet stretch pass.</summary>
    DateTime LastLogAt { get; set; }

    /// <summary>Notes that a line was logged now.</summary>
    void Logged();
}
