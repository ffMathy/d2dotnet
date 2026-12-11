using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of docs/architecture.md: the SampleBot's Bot.WayToClearShot, CastRange and MissileHalfWidth (Bot.Fight.cs),
// moved verbatim with their comments. The fire on the ground is the HazardService's, the monster in the way the
// MonsterQueries', the difficulty the act's as last generated (Bot._act), through the seam. Not yet an IPositioning
// (section 5.4): that takes stage 35's FightContext; the cast range from the profile comes with the profiles (stage 40).

/// <summary>Where a caster stands to hit a target: a clear line within the cast range, off the pack and out of fire.</summary>
public sealed class RangedPositioning : IPositioning
{
    private readonly HazardService _hazards;
    private readonly ILegacyCombat _legacy;
    private readonly MonsterQueries? _monsters;

    /// <summary>The clear shot, kept out of the fire <paramref name="hazards"/> sees.</summary>
    /// <param name="hazards">The fire on the ground.</param>
    /// <param name="legacy">Her read and the act's difficulty.</param>
    /// <param name="monsters">The enemies near her, for <see cref="IPositioning"/> (none given: no other monster is in the way).</param>
    public RangedPositioning(HazardService hazards, ILegacyCombat legacy, MonsterQueries? monsters = null)
    {
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(legacy);
        (_hazards, _legacy, _monsters) = (hazards, legacy, monsters);
    }

    // (Stage 43 of docs/architecture.md: the IPositioning of a ranged build, answered from the clear shot below; the
    // fight's tactics still ask WayToClearShot itself.)

    private IReadOnlyList<Monster> EnemiesNear(MainPlayer player) =>
        _monsters?.Enemies(player.Position, CastRange + 10).ToList() ?? [];

    /// <inheritdoc/>
    public bool HasShot(MainPlayer player, Monster target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(grid);
        var others = EnemiesNear(player).Where(e => e.Id != target.Id).ToList();
        return player.Position.DistanceTo(target.Position) <= CastRange && grid.IsLineClear(player.Position, target.Position, MissileHalfWidth)
            && MonsterQueries.InTheWay(player.Position, target, others) is null;
    }

    /// <inheritdoc/>
    public Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid)
    {
        if (HasShot(player, target, grid))
            return player.Position;
        return WayToClearShot(grid, target, EnemiesNear(player)) is { Count: > 0 } way ? way[^1] : null;
    }

    /// <summary>
    /// How far a bolt is cast from, in subtiles: Fire Bolt and the like fade out further away, and an aim much further
    /// is off the screen.
    /// </summary>
    public const int CastRange = 20;

    /// <summary>Half a missile's width, in subtiles: a bolt clips a wall's end or corner the thin line between centres misses.</summary>
    public const float MissileHalfWidth = 0.75f;

    /// <summary>
    /// The way to the nearest place from which the target can be shot (no wall and no other monster in the line, no
    /// monster within 3 subtiles, within <paramref name="castRange"/> of it), at most 15 steps; null when there is none.
    /// </summary>
    public IReadOnlyList<Point>? WayToClearShot(MapGrid grid, Monster target, IReadOnlyList<Monster> enemies, int castRange = CastRange - 1)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(enemies);
        var others = enemies.Where(e => e.Id != target.Id).ToList();
        var fire = _hazards.GroundFire();
        // Past Normal, not into the pack: 3 from the others let her walk 12 steps into a unique Dark Shaman's seven, and
        // she went from 51% to dead in two seconds of fireballs (Catacombs 2, Nightmare).
        var hard = _legacy.KnownAct?.Difficulty is Difficulty.Nightmare or Difficulty.Hell;
        var packed = others.Any(e => e.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique) || target.Type is MonsterType.Unique or MonsterType.SuperUnique;
        var keep = !hard ? 3 : packed ? 8 : 6;
        return grid.FindPathTo(_legacy.Player().Position, p =>
            p.DistanceTo(target.Position) is var d && d <= castRange && d >= (hard ? 10 : 8)
            && others.All(e => p.DistanceTo(e.Position) >= keep) && !HazardService.InFire(p, fire)
            && grid.IsLineClear(p, target.Position, MissileHalfWidth)
            && MonsterQueries.InTheWay(p, target, others) is null, maxLength: 15);
    }
}
