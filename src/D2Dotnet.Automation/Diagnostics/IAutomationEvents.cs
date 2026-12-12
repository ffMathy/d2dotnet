namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The automation's events: published where they happen, handled by their subscribers at once, on the publisher's
/// thread and in the order they subscribed (docs/architecture.md, section 5.7).
/// </summary>
public interface IAutomationEvents
{
    /// <summary>Hands <paramref name="e"/> to every handler of its type (and of its base types) subscribed now.</summary>
    void Publish<TEvent>(TEvent e) where TEvent : AutomationEvent;

    /// <summary>Calls <paramref name="handler"/> with every <typeparamref name="TEvent"/> published until the result is disposed.</summary>
    IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : AutomationEvent;
}
