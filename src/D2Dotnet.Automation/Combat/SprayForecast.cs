using D2Dotnet.Data;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// How many of the missiles another sends out on its way reach one that stands somewhere: a Frozen Orb's bolts. Its own
/// missile does no harm; it sends out a bolt a frame, each turned from the one before so they go evenly all round, and bursts
/// into 16 at its end. How far each flies and how fast are the tables' (missiles.txt), the share of them that meets the target
/// is the angle it fills as seen from where the bolt leaves.
/// </summary>
/// <remarks>
/// The 16 of the burst and that each bolt does the skill's damage: https://d2emu.com/db/skill/frozen-orb and
/// https://lurkerlounge.com/forums/printthread.php?tid=9374, which agree with the table. No guide has the hits on one target.
/// </remarks>
public static class SprayForecast
{
    // Half of a target and half of a bolt, in subtiles: what a bolt may pass it by and still hit.
    private const double Reach = 1.5;

    // Inside the target, the bolts of one side leave it without a hit: half of them count.
    private const double Inside = 0.5;

    /// <summary>The hits still to come, on average, on one at <paramref name="target"/>.</summary>
    /// <param name="spray">What is sent out, and how.</param>
    /// <param name="from">Where the missile left.</param>
    /// <param name="toward">Where it was aimed: it flies on past it to the end of its way.</param>
    /// <param name="target">Where the monster stands.</param>
    /// <param name="since">How long ago it left: what has reached the target by then is not counted.</param>
    /// <param name="burst">How long after it left it burst, when it has; null: at the end of its way.</param>
    public static double Hits(MissileSpray spray, Point from, Point toward, Point target, TimeSpan since, TimeSpan? burst = null)
    {
        ArgumentNullException.ThrowIfNull(spray);
        var length = Math.Max(1e-6, from.DistanceTo(toward));
        var (dx, dy) = ((toward.X - from.X) / length, (toward.Y - from.Y) / length);
        var now = since.TotalSeconds;
        var end = Math.Min(spray.Frames / 25.0, burst?.TotalSeconds ?? double.PositiveInfinity);

        double Share(double leaves, int velocity, int frames)
        {
            var gone = spray.Velocity * ShotLead.SubtilesPerVelocity * leaves;
            var off = Math.Sqrt(Math.Pow(target.X - from.X - dx * gone, 2) + Math.Pow(target.Y - from.Y - dy * gone, 2));
            var speed = velocity * ShotLead.SubtilesPerVelocity;
            if (off > speed * frames / 25.0 + Reach || leaves + off / speed < now)
                return 0;
            return off <= Reach ? Inside : Math.Min(Inside, Math.Asin(Reach / off) / Math.PI);
        }

        var hits = 0.0;
        for (var frame = 0; frame / 25.0 <= end; frame += spray.Every)
            hits += Share(frame / 25.0, spray.BoltVelocity, spray.BoltFrames);
        return hits + spray.Burst * Share(end, spray.BurstVelocity, spray.BurstFrames);
    }

    /// <summary>How long after the burst the last of them still fly.</summary>
    public static TimeSpan After(MissileSpray spray)
    {
        ArgumentNullException.ThrowIfNull(spray);
        return TimeSpan.FromSeconds(Math.Max(spray.BoltFrames, spray.BurstFrames) / 25.0);
    }
}
