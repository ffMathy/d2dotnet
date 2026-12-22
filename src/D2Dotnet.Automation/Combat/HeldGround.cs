using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A spot a fight holds: while it is held, the fight's moves towards a target (closer to it, round a wall to it) are not
/// made, and the character casts from where the character stands; the steps out of a danger still are.
/// </summary>
/// <remarks>
/// For an encounter whose ground is its point: the moat trick, where Mephisto stands stuck across the water. Walking
/// closer to them took their round the wall into their Blood Lords and the Council's hydras, and the character died (Durance of Hate
/// Level 3, Hell, 18 December 2026, 07:06:37; 29 tries, then levelling). One holder at a time, the bot's own flow.
/// </remarks>
public sealed class HeldGround
{
    private Held? _held;

    /// <summary>What is held: the spot, how far from it a move may go, and why; null when nothing is.</summary>
    /// <param name="Spot">Where the character stands.</param>
    /// <param name="Radius">How far from it a move towards a target may still go.</param>
    /// <param name="Why">Why, in a player's words ("the moat's far side").</param>
    public sealed record Held(Point Spot, int Radius, string Why);

    /// <summary>What is held now; null when nothing is.</summary>
    public Held? Now => _held;

    /// <summary>Holds <paramref name="spot"/> until the returned handle is disposed (the one held before comes back then).</summary>
    /// <param name="spot">Where the character stands.</param>
    /// <param name="radius">How far from it a move towards a target may still go.</param>
    /// <param name="why">Why, in a player's words.</param>
    public IDisposable Hold(Point spot, int radius, string why)
    {
        ArgumentNullException.ThrowIfNull(why);
        var before = _held;
        _held = new Held(spot, radius, why);
        return new Release(this, before);
    }

    /// <summary>True when a move to <paramref name="to"/> keeps within the ground held (always, when none is).</summary>
    /// <param name="to">Where the move leads.</param>
    public bool Allows(Point to) => _held is not { } held || held.Spot.DistanceTo(to) <= held.Radius;

    private sealed class Release(HeldGround ground, Held? before) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
                return;
            _done = true;
            ground._held = before;
        }
    }
}
