using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 8 of the architecture's migration: the SampleBot's own distance (<c>Bot.Distance</c>) and town test
/// (<c>Bot.Healers.ContainsKey</c>) give way to the library's <see cref="Point.DistanceTo"/> and
/// <see cref="Areas.IsTown"/>. These tests prove the two agree with what they replace: the distance over every point of
/// the recorded moments, the town test over every area.
/// </summary>
public sealed class DistanceAndTownTests
{
    /// <summary><c>Bot.Distance</c> as it was, verbatim: the formula the bot's distances were tuned with.</summary>
    private static double BotDistance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // Every point a moment holds: theirs, the units', the missiles', the warps' and the corpses'.
    private static List<Point> Points(Moment moment)
    {
        var s = moment.Snapshot;
        var points = new List<Point> { moment.Player.Position };
        points.AddRange(s.Monsters.Select(m => m.Position));
        points.AddRange(s.Corpses.Select(m => m.Position));
        points.AddRange(s.Objects.Select(o => o.Position));
        points.AddRange(s.Players.Select(p => p.Position));
        points.AddRange(s.Inventory.Items.Where(i => i.Location == ItemLocation.Ground).Select(i => i.Position));
        points.AddRange(moment.Missiles.Select(m => m.Position));
        points.AddRange(moment.Warps.Select(w => w.Position));
        if (s.Corpse is { } corpse)
            points.Add(corpse.Position);
        return points;
    }

    [GoldenFact]
    public void Point_DistanceTo_agrees_with_the_bots_distance_over_the_recorded_points()
    {
        var pairs = 0;
        foreach (var moment in GoldenMoments.All)
        {
            var points = Points(moment);
            // Each point against each other point of its moment (theirs among them), both ways round.
            foreach (var a in points)
                foreach (var b in points)
                {
                    var expected = BotDistance(a, b);
                    var actual = a.DistanceTo(b);
                    Assert.True(Math.Abs(expected - actual) <= 1e-9, $"{moment}: {a} to {b}: {actual} against {expected}");
                    pairs++;
                }
        }

        Assert.True(pairs > 10_000, $"Only {pairs} pairs of recorded points.");
    }

    [Fact]
    public void Point_DistanceTo_agrees_with_the_bots_distance_far_apart() =>
        // The far corners of the world's subtiles, where squares outgrow an int (the old formula worked in doubles).
        Assert.Equal(BotDistance(new Point(0, 0), new Point(60_000, 60_000)), new Point(0, 0).DistanceTo(new Point(60_000, 60_000)), 1e-9);

    [Fact]
    public void IsTown_is_true_for_the_areas_with_a_healer_and_no_other()
    {
        foreach (var area in Enum.GetValues<AreaId>())
            // (Stage 69, step 5: Bot.Healers, a forwarder to TownNpcs, went with Bot.Tables.cs; the TownHealer reads TownNpcs.)
            Assert.True((TownNpcs.Of(area) is not null) == area.IsTown(), $"{area}: healer {TownNpcs.Of(area)?.Healer}, IsTown {area.IsTown()}");
    }
}
