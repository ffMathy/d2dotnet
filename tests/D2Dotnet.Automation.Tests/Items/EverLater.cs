namespace D2Dotnet.Automation.Tests.Items;

/// <summary>A clock three seconds on at each look: what a test has changed is read anew, nothing kept from the moment before.</summary>
internal sealed class EverLater : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now += TimeSpan.FromSeconds(3);
}
