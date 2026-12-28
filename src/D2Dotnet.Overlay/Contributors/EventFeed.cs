using System.Drawing;
using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Overlay.Contributors;

// Moved from the SampleBot's Overlay (Add, AsEvent, Events, RecentEvents) at stage 68 of the architecture's migration: the lines
// come from the LogWritten events (GoalHost.Run.cs subscribed Overlay.Add to them, the screenshots' lines left out).
// The four recent lines Overlay.Add also kept (Recent, LastLog) are gone: nothing drew or read them.

/// <summary>
/// The last events worth a glance (kills, loot, potions, travel, trouble), from the lines logged: at most five, newest
/// last, each with its kind's colour, shown whole (wrapped, never cut) for two minutes at the bottom left.
/// </summary>
public sealed class EventFeed : IOverlayContributor, IDisposable
{
    internal const int Most = 5;
    private readonly Queue<OverlayEvent> _events = new();
    private readonly Lock _lock = new();
    private readonly TimeProvider _time;
    private readonly IDisposable _subscription;

    /// <summary>A feed of the lines logged on <paramref name="events"/>, timed by <paramref name="time"/>.</summary>
    public EventFeed(IAutomationEvents events, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        _time = time ?? TimeProvider.System;
        _subscription = events.Subscribe<LogWritten>(e => Add(e.Message));
    }

    /// <summary>Takes a logged line in: an event when it is one (<see cref="AsEvent"/>).</summary>
    public void Add(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        // (The screenshots' lines are not the overlay's: GoalHost.Run.cs left them out.)
        if (line.StartsWith("Screenshot:", StringComparison.Ordinal))
            return;
        if (AsEvent(line) is { } happened)
        {
            lock (_lock)
            {
                _events.Enqueue(new OverlayEvent(_time.GetUtcNow().UtcDateTime, happened.Text, happened.Color));
                while (_events.Count > Most)
                    _events.Dequeue();
            }
        }
    }

    /// <summary>The events kept, oldest first.</summary>
    public IReadOnlyList<OverlayEvent> Recent()
    {
        lock (_lock)
            return [.. _events];
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Scene.Events = Recent();
    }

    /// <summary>Stops taking the lines in.</summary>
    public void Dispose() => _subscription.Dispose();

    /// <summary>A logged line as an event: its kind (by colour) and a short text, or null for the rest of the log.</summary>
    public static (string Text, Color Color)? AsEvent(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Contains(": killed after"))
            return (line[..line.IndexOf(':')] is var who ? $"Killed {System.Text.RegularExpressions.Regex.Replace(who, @"\s\d+$", "")}" : line, Color.FromArgb(230, 90, 60));
        if (line.StartsWith("Picked up ") && !line.StartsWith("Picked up Gold"))
            return (line.TrimEnd('.'), Color.FromArgb(224, 184, 90));
        if (line.StartsWith("Sold "))
            // (What each part of a sale took, in brackets after it, is the log's alone.)
            return (Until(line, " (").Replace(" for ", ": ").Replace("Sold Normal ", "Sold ").TrimEnd('.'), Color.FromArgb(224, 184, 90));
        if (line.StartsWith("Opening a "))
            return ("Chest opened", Color.FromArgb(224, 184, 90));
        if (line.Contains("drinking"))
            return (line[(line.IndexOf("drinking", StringComparison.Ordinal))..].TrimEnd('.') is var d ? $"Potion: {d}" : line, Color.FromArgb(196, 60, 60));
        if (line.StartsWith("Teleported "))
            return (line.IndexOf(" on the way", StringComparison.Ordinal) is > 0 and var end ? line[..end] : line, Color.FromArgb(127, 209, 193));
        if (line.StartsWith("Died") || line.Contains("Leaving the game") || line.StartsWith("Unexpected"))
            return (line, Color.White);
        if (line.StartsWith("Identified "))
            // (Its stats, and how the tome was clicked, are the log's alone.)
            return (Until(Until(line, ":"), ",").TrimEnd('.'), Color.FromArgb(160, 180, 230));
        if (line.StartsWith("Bound ") || line.StartsWith("Stashed "))
            return (line.TrimEnd('.'), Color.FromArgb(160, 180, 230));
        return null;
    }

    private static string Until(string line, string mark) => line.IndexOf(mark, StringComparison.Ordinal) is > 0 and var end ? line[..end] : line;
}
