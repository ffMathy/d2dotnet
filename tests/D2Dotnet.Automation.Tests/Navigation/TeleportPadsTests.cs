using D2Dotnet.Automation.Navigation;
using D2Dotnet.Maps;
using Xunit;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>Whether a teleportation pad carried the character: told by the map, as the nearest two stand 6 apart.</summary>
public class TeleportPadsTests
{
    // Two platforms with a gap across the whole level at y 101 to 104.
    private static MapGrid Platforms(bool gap)
    {
        var cells = new ushort[200 * 200];
        if (gap)
            for (var y = 101; y <= 104; y++)
                for (var x = 0; x < 200; x++)
                    cells[y * 200 + x] = 1;
        return new MapGrid(new MapLevel { Id = AreaId.ArcaneSanctuary, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    // Four platforms side by side, none joined on foot: the target's (x 150 on) is reached from the first by its far pad over the
    // second, while the pad nearest the target leads to the third, an end.
    private static readonly (ObjectId Kind, Point At)[] Pads =
    [
        (ObjectId.TeleportationPad1, new(10, 10)), (ObjectId.TeleportationPad1, new(60, 100)),
        (ObjectId.TeleportationPad3, new(40, 100)), (ObjectId.TeleportationPad3, new(110, 100)),
        (ObjectId.TeleportationPad1, new(90, 10)), (ObjectId.TeleportationPad1, new(160, 10)),
    ];

    private static MapGrid FourPlatforms()
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            foreach (var x in new[] { 48, 49, 98, 99, 148, 149 })
                cells[y * 200 + x] = 1;
        return new MapGrid(new MapLevel { Id = AreaId.ArcaneSanctuary, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    [Fact]
    public void The_way_over_the_pads_goes_by_what_they_join_not_by_the_nearest_to_the_target()
    {
        var (grid, target, none) = (FourPlatforms(), new Point(190, 100), new HashSet<Point>());
        Assert.Equal(new Point(40, 100), TeleportPads.Choose(grid, Pads, new Point(20, 100), target, none)?.At);
        Assert.Equal(new Point(10, 10), TeleportPads.Route(grid, Pads, new Point(20, 100), target, none)?.At);
        Assert.Equal(new Point(90, 10), TeleportPads.Route(grid, Pads, new Point(60, 100), target, none)?.At);
        // Out of the end again by the pad the character stands on.
        Assert.Equal(new Point(110, 100), TeleportPads.Route(grid, Pads, new Point(110, 100), target, none)?.At);
        // A pad that did not carry them is not on the way, and there is no other.
        Assert.Null(TeleportPads.Route(grid, Pads, new Point(20, 100), target, new HashSet<Point> { new(90, 10) }));
        // Pads not in pairs: no way worked out.
        Assert.Null(TeleportPads.Route(grid, Pads[..5], new Point(20, 100), target, none));
    }

    [Theory]
    [InlineData(true, 106, true)] // The sanctuary's nearest two: 6 apart, and no walk back.
    [InlineData(true, 98, false)] // Still beside the pad.
    [InlineData(false, 106, false)] // Knocked or walked 6 aside on one platform.
    [InlineData(false, 140, true)] // Far off at once, wherever a walk leads.
    public void The_character_was_carried_when_off_the_pad_with_no_short_walk_back(bool gap, int y, bool carried)
    {
        Assert.Equal(carried, TeleportPads.Carried(Platforms(gap), new Point(100, 99), new Point(100, 100), new Point(100, y)));
    }
}
