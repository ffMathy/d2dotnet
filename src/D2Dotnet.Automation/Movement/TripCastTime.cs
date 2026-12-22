namespace D2Dotnet.Automation.Movement;

/// <summary>
/// The time a trip's blinks took in casts that moved them, added up hop by hop (<see cref="CastBlinkMobility.TimedHopAsync"/>)
/// for the trip's closing line (<see cref="CastBlinkMobility.EndTrip"/>). One trip's: made by the walk that hops.
/// </summary>
public sealed class TripCastTime
{
    /// <summary>The milliseconds so far.</summary>
    public double Ms { get; private set; }

    /// <summary>Adds a cast's <paramref name="ms"/>.</summary>
    public void Add(double ms) => Ms += ms;
}
