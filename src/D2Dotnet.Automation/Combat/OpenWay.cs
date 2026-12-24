using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>Whether a walk out of a fight is open: monsters stand in the way of one on foot, who gets past none of them.</summary>
internal static class OpenWay
{
    // How near a monster's middle a way may pass: its body and the character's.
    private const double Body = 2;

    /// <summary>True when the way leads up against none of the monsters (one already beside the character may be walked off from).</summary>
    /// <param name="way">The way, from where the character stands.</param>
    /// <param name="monsters">The monsters about.</param>
    public static bool Past(IReadOnlyList<Point> way, IReadOnlyList<Monster> monsters)
    {
        if (way.Count == 0)
            return true;
        var from = way[0];
        return way.Skip(1).All(p => monsters.All(m => p.DistanceTo(m.Position) is var off && (off > Body || off >= from.DistanceTo(m.Position))));
    }
}
