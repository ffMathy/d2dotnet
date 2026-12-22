using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class WorldRoles
{
    #region IActMap
    // The level the character stands in, as the generator laid it out.
    public static string NameTheLevel(IActMap map, IGameState state) =>
        $"{state.Player.Area} of a map with {map.Act.Levels.Count} levels";
    #endregion

    #region IGameClock
    // Waits until the stash is open, at most two seconds; the reason shows in the log when it is slow.
    public static async Task<bool> WaitForStashAsync(IGameClock clock, IGameState state, CancellationToken cancellationToken) =>
        await clock.UntilAsync(() => state.Menus.Stash, TimeSpan.FromSeconds(2), "the stash to open", cancellationToken);
    #endregion

    #region IGameState
    public static bool InDanger(IGameState state)
    {
        var player = state.Player;
        return player.LifePercent < 40 && state.Monsters.Any(m => m.IsEnemy && m.Position.DistanceTo(player.Position) < 10);
    }
    #endregion

    #region IHeartbeat
    // A long computation of one's own: a beat now and then lets the stop key and a death end it.
    public static int CountWalkable(IHeartbeat heartbeat, MapGrid grid, IReadOnlyList<Point> points)
    {
        var open = 0;
        foreach (var chunk in points.Chunk(10_000))
        {
            heartbeat.Beat();
            open += chunk.Count(grid.IsWalkable);
        }

        return open;
    }
    #endregion

    #region IHurtShare
    // Asked of any check: one that does not tell the share counts what it hurts as not resisting.
    public static bool WorthStoppingFor(IHurtCheck check, MainPlayer player, Monster monster) =>
        check.CanHurt(player, monster) && (check is not IHurtShare share || share.Resisted(player, monster) < 75);
    #endregion

    #region ILevelPresets
    // Where the stash stands in their act's town, before it is in sight.
    public static Point? StashIn(ILevelPresets presets, AreaId town) => presets.PresetPosition(town, ObjectId.Bank);
    #endregion

    #region IThreatAssessment
    // Whether the monsters within 15 of their let them stand there and read the map.
    public static bool CanStandHere(IThreatAssessment threats, IGameState state) =>
        threats.Assess(state.Player, state.Player.Position,
            [.. state.Monsters.Where(m => m.IsEnemy && m.Position.DistanceTo(state.Player.Position) < 15)], ThreatStay.Resting).Grade == ThreatGrade.Harmless;
    #endregion

    #region IWalkState
    public static string WhereTo(IWalkState walk, ISpotDescriber describer) =>
        walk.Retreating ? "running for town"
        : walk.CurrentWalk is { } under ? $"walking to {describer.Describe(under.Target)}"
        : "standing";
    #endregion

    #region IWalkableGround
    // Beside the throne rather than on it: the nearest spot the character can stand on.
    public static Point? Beside(IWalkableGround ground, AreaId level, Point seat) =>
        ground.NearestWalkable(level, new Point(seat.X + 10, seat.Y), within: 8);
    #endregion

    #region IPlayerGrid
    public static bool HasClearLine(IPlayerGrid grid, MainPlayer player, Monster target) =>
        grid.GridHere().IsLineClear(player.Position, target.Position);
    #endregion

    #region IWaypointRegistry
    public static bool CanStartAtTheCountess(IWaypointRegistry waypoints, IGameState state) =>
        waypoints.Has(state.Player, AreaId.BlackMarsh);
    #endregion

}

#region IHeartbeatGuard
// Stops a run at level 90; the Heartbeat takes its guards as a fixed list, so this one is added by registering the Heartbeat.
public sealed class LevelCapGuard : IHeartbeatGuard
{
    public int Order => 100;

    public void Check(HeartbeatContext context)
    {
        if (context.Player.Level >= 90)
            throw new AutomationStoppedException("Level 90 reached.");
    }
}
#endregion

#region IHurtCheck
// Counts a monster as hurt when the mercenary can do it, whatever their own skills say.
public sealed class MercenaryCountsToo(SkillTableAttack own, IGameState state) : IHurtCheck
{
    public bool CanHurt(MainPlayer player, Monster monster) =>
        own.CanHurt(player, monster) || state.Monsters.Any(m => m.IsMercenary);

    public static void Register(IServiceCollection services) => services.AddSingleton<IHurtCheck, MercenaryCountsToo>();
}
#endregion

#region IStopKey
// Stops the bot by a file instead of the End key (registered before AddAttachedGame, which keeps what is there).
public sealed class StopFile(string path) : IStopKey
{
    public bool IsPressed => File.Exists(path);
}
#endregion
