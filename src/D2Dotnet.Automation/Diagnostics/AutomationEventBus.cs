namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The process's <see cref="IAutomationEvents"/>: a list of handlers copied on each change, so a publish never takes a
/// lock and a handler may subscribe or unsubscribe while it runs. Thread-safe. A handler that throws stops the publish
/// and the exception reaches the publisher, as a direct call would.
/// </summary>
public sealed class AutomationEventBus : IAutomationEvents
{
    private readonly Lock _lock = new();
    private Subscription[] _subscriptions = [];

    /// <inheritdoc />
    public void Publish<TEvent>(TEvent e) where TEvent : AutomationEvent
    {
        ArgumentNullException.ThrowIfNull(e);
        foreach (var subscription in Volatile.Read(ref _subscriptions))
            if (subscription.Type.IsInstanceOfType(e))
                subscription.Handle(e);
    }

    /// <inheritdoc />
    public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : AutomationEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new Subscription(this, typeof(TEvent), e => handler((TEvent)e));
        lock (_lock)
            Volatile.Write(ref _subscriptions, [.. _subscriptions, subscription]);
        return subscription;
    }

    private void Remove(Subscription subscription)
    {
        lock (_lock)
            Volatile.Write(ref _subscriptions, _subscriptions.Where(s => s != subscription).ToArray());
    }

    private sealed class Subscription(AutomationEventBus bus, Type type, Action<AutomationEvent> handle) : IDisposable
    {
        public Type Type { get; } = type;

        public void Handle(AutomationEvent e) => handle(e);

        public void Dispose() => bus.Remove(this);
    }
}
