using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.Tests.Diagnostics;

/// <summary>
/// The <see cref="ActivityReporter"/>, keeping every step the panel was told: a routine's runner puts back the step from
/// before it when it ends (.claude/rules/flow-and-interrupts.md), so a test asks what was shown, not what is left.
/// </summary>
internal sealed class TellingReporter(TimeProvider? time = null) : IActivityReporter
{
    private readonly ActivityReporter _inner = new(time);

    /// <summary>Every step told, in order.</summary>
    public List<string> Told { get; } = [];

    public string Step
    {
        get => _inner.Step;
        set
        {
            Told.Add(value);
            _inner.Step = value;
        }
    }

    public string Where { get => _inner.Where; set => _inner.Where = value; }

    public IDisposable Because(string reason) => _inner.Because(reason);

    public IReadOnlyList<string> Reasons => _inner.Reasons;

    public string Why => _inner.Why;

    public DateTime LastLogAt { get => _inner.LastLogAt; set => _inner.LastLogAt = value; }

    public void Logged() => _inner.Logged();
}
