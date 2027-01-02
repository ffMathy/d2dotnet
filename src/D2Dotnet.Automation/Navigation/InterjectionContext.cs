namespace D2Dotnet.Automation.Navigation;

/// <summary>Where the interjections run: the walk and its step.</summary>
public sealed class InterjectionContext
{
    private readonly Func<bool> _travellingByTeleport;
    private bool? _byTeleport;

    /// <summary>The step of <paramref name="session"/>, walked by <paramref name="walker"/>.</summary>
    /// <param name="walker">The walker (the hit noted on the way).</param>
    /// <param name="session">The walk in progress.</param>
    /// <param name="travellingByTeleport">Whether the character travels by teleport (asked once, when first wanted).</param>
    public InterjectionContext(Walker walker, WalkSession session, Func<bool> travellingByTeleport)
    {
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(travellingByTeleport);
        (Walker, Session, _travellingByTeleport) = (walker, session, travellingByTeleport);
    }

    /// <summary>The walker.</summary>
    public Walker Walker { get; }

    /// <summary>The walk in progress.</summary>
    public WalkSession Session { get; }

    /// <summary>
    /// True when the character travels by teleport (travelling, with the mana for it): no detours to chests, no belt refills
    /// between the hops. Asked once a step, when first wanted (after the pick-up, where the walk asked it), so the
    /// shrines and the belt go by the same answer, as they did in one if/else.
    /// </summary>
    public bool TravellingByTeleport => _byTeleport ??= _travellingByTeleport();

    /// <summary>Keeps the character running along the way walked while each errand is asked whether it is wanted; null: nothing does (by hops, or outside a walk).</summary>
    internal Action? RunOn { get; init; }
}
