using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>Whether a walk out of a fight is open: monsters stand in the way of one on foot, who gets past none of them.</summary>
internal static class OpenWay
{
    // How near a monster's middle a way may pass: its body and the character's.
    private const double Body = 2;

    /// <summary>The longest way out of danger that is run while a hop is dear.</summary>
    public const int RunLongest = 8;

    // The life (percent) under which a hop is taken whatever it costs.
    private const int HopsUnder = 50;

    /// <summary>Whether a short way out of danger is run to spare a dear hop's mana: past no monster, and the character's life not low.</summary>
    /// <param name="hopIsDear">Whether a hop is dear for the character (<see cref="SkillMana.IsDearHop"/>).</param>
    /// <param name="player">The character.</param>
    /// <param name="way">The way, from where the character stands.</param>
    /// <param name="monsters">The monsters about.</param>
    public static bool RunsInstead(bool hopIsDear, MainPlayer player, IReadOnlyList<Point> way, IReadOnlyList<Monster> monsters) =>
        hopIsDear && player.LifePercent >= HopsUnder && way.Count - 1 <= RunLongest && Past(way, monsters);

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
