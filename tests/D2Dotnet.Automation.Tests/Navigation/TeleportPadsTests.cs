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
