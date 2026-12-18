namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The automation's events: published where they happen, handled by their subscribers at once, on the publisher's
/// thread and in the order they subscribed (.claude/rules/roles-and-registration.md).
/// </summary>
/// <remarks>
/// Default <see cref="AutomationEventBus"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IAutomationEvents"/></example>
public interface IAutomationEvents
{
    /// <summary>Hands <paramref name="e"/> to every handler of its type (and of its base types) subscribed now.</summary>
    void Publish<TEvent>(TEvent e) where TEvent : AutomationEvent;

    /// <summary>Calls <paramref name="handler"/> with every <typeparamref name="TEvent"/> published until the result is disposed.</summary>
    IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : AutomationEvent;
}
