using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): a melee build's place to stand, reach and reachability instead of a line
// of fire. New: a melee build has never been played live (stage 44 proves it on the Paladin).

/// <summary>A melee build's place to stand: within the reach of a swing, with nothing but walkable ground between.</summary>
public sealed class MeleePositioning : IPositioning
{
    private readonly ICharacterProfileProvider _profiles;

    /// <summary>The reach is the profile's (<see cref="CombatStyle.AttackRange"/>; the built-in profiles when none is given).</summary>
    public MeleePositioning(ICharacterProfileProvider? profiles = null) =>
        _profiles = profiles ?? CharacterProfileProvider.Default;

    /// <summary>How far a spot is looked for along the way to the target, in steps.</summary>
    public const int MaxWay = 40;

    /// <summary>Their reach, in subtiles.</summary>
    public int ReachOf(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Math.Max(1, _profiles.For(player).Style.AttackRange);
    }

    /// <inheritdoc/>
    public bool HasShot(MainPlayer player, Monster target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(grid);
        return InReach(player.Position, target.Position, ReachOf(player), grid);
    }

    /// <inheritdoc/>
    public Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(grid);
        var reach = ReachOf(player);
        if (InReach(player.Position, target.Position, reach, grid))
            return player.Position;
        // The nearest walkable spot in reach, by the walk to it (round a wall, not through it).
        return grid.FindPathTo(player.Position, p => InReach(p, target.Position, reach, grid), maxLength: MaxWay) is { Count: > 0 } way
            ? way[^1]
            : null;
    }

    /// <summary>True when a swing from <paramref name="from"/> reaches <paramref name="target"/>: within <paramref name="reach"/>, the ground between walkable.</summary>
    public static bool InReach(Point from, Point target, int reach, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return from.DistanceTo(target) <= reach && grid.IsWalkClear(from, target);
    }
}
