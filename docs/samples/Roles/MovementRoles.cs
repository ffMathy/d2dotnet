using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class MovementRoles
{
    #region IMovement
    // Out of the fire: a blink when she has one and the mana for it, else a straight run.
    public static Task<bool> DodgeAsync(IMovement movement, MainPlayer player, CancellationToken cancellationToken) =>
        movement.EscapeAsync(new Point(player.Position.X + 8, player.Position.Y + 8), cancellationToken);
    #endregion

    #region IStraightWalk
    public static Task<bool> StepAsideAsync(IStraightWalk walk, MainPlayer player, CancellationToken cancellationToken) =>
        walk.MoveToAsync(new Point(player.Position.X + 4, player.Position.Y), cancellationToken);
    #endregion

    #region IAreaTransitionWaiter
    public static Task<bool> ArrivedAsync(IAreaTransitionWaiter areas, CancellationToken cancellationToken) =>
        areas.WaitForAreaAsync(AreaId.DurielsLair, seconds: 10, cancellationToken);
    #endregion

    #region ILevelExplorer
    // Room by room until a superunique is in sight.
    public static Task FindBossAsync(ILevelExplorer explorer, IGameState state, CancellationToken cancellationToken) =>
        explorer.ExploreAsync(until: () => state.Monsters.Any(m => m.IsEnemy && m.Type == MonsterType.SuperUnique), cancellationToken);
    #endregion

    #region ILevelExplorerSteps
    // The level explored until a waypoint is in sight, then a word, as one routine nested in whatever runs it.
    public static Routine ExploreForTheWaypoint(ILevelExplorer explorer, Func<bool> waypointSeen) =>
        Explorations.Of(explorer, waypointSeen).Then(Routines.Do("the waypoint is in sight", _ => Task.CompletedTask));
    #endregion

    #region ITraveler
    // By waypoint, portal, warps and seams, as its legs decide; what is in the way is fought.
    public static Task ToTheCountessAsync(ITraveler traveler, CancellationToken cancellationToken) =>
        traveler.TravelToAsync(AreaId.TowerCellarLevel5, cancellationToken: cancellationToken);
    #endregion

    #region ITravelerSteps
    // To the Countess and a word on arrival, as one routine: "going to …" and each hop show under whatever nests it.
    public static Routine ToTheCountessThenSay(ITraveler traveler) =>
        Journeys.To(traveler, AreaId.TowerCellarLevel5).Then(Routines.Do("at the Countess's floor", _ => Task.CompletedTask));
    #endregion

    #region IWaypointActivationSteps
    // The Cold Plains' waypoint taken on the way, and what came of it told: the walk to it and its click show on the panel.
    public static Routine TakeTheWaypoint(ITraveler traveler, IWaypointActivation waypoints, StrongBox<bool> activated) =>
        Journeys.To(traveler, AreaId.ColdPlains).Then(WaypointActivations.Activate(waypoints, force: false, activated));
    #endregion

    #region IWalker
    public static Task WalkUpAsync(IWalker walker, IPlayerGrid grid, Point spot, CancellationToken cancellationToken) =>
        walker.WalkToAsync(grid.GridHere(), spot, arriveWithin: 3, fight: true, what: "the chest", cancellationToken: cancellationToken);
    #endregion

    #region IWalkerSteps
    // The walk up to a chest and the click, as one routine: the walk's marks come through, so the panel shows each round.
    public static Routine WalkUpAndOpen(IWalker walker, IPlayerGrid grid, IObjectUse objects, Point spot) =>
        Walks.To(walker, grid.GridHere(), spot, arriveWithin: 3, fight: true, what: "the chest")
            .Then(Routines.Do("opening the chest", cancellationToken => objects.UseObjectAsync(ObjectId.LargeChestRight, cancellationToken: cancellationToken)));
    #endregion

    #region IWaypointActivation
    public static Task TakeWaypointAsync(IWaypointActivation waypoints, CancellationToken cancellationToken) =>
        waypoints.ActivateWaypointHereAsync(cancellationToken);
    #endregion
}

#region IMobility
// Never teleports on less than half her mana. The list replaces the library's, so the other ways are named again.
public sealed class ThriftyTeleport(TeleportMobility teleport) : IMobility
{
    public MobilityKind Kind => teleport.Kind;
    public IReadOnlyList<SkillId> RequiredSkills => teleport.RequiredSkills;
    public bool CanCrossHiddenWalls => teleport.CanCrossHiddenWalls;
    public bool CanUse(MoveContext context) => context.Player.ManaPercent >= 50 && teleport.CanUse(context);
    public bool Has(MainPlayer player) => teleport.Has(player);
    public double Score(MoveContext context, Point to) => teleport.Score(context, to);
    public Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default) =>
        teleport.MoveToAsync(context, to, cancellationToken);

    public static void Register(IServiceCollection services) => services.AddSingleton<IReadOnlyList<IMobility>>(sp =>
        [new ThriftyTeleport(sp.GetRequiredService<TeleportMobility>()), sp.GetRequiredService<BladeWarpMobility>(),
            sp.GetRequiredService<LeapMobility>(), sp.GetRequiredService<WalkMobility>()]);
}
#endregion

#region IInterjectionSteps
// The same errand as a routine: the panel shows "waiting for the mercenary" under the walk, and the walk can end at its mark.
public sealed class WaitForMercenarySteps(IGameState state, IGameClock clock) : IInterjectionSteps
{
    public int Priority => 10;

    public bool Wants(InterjectionContext context) =>
        state.Monsters.FirstOrDefault(m => m.IsMercenary) is { } him && him.Position.DistanceTo(state.Player.Position) > 30;

    public Routine Run(InterjectionContext context) =>
        Routines.Do("waiting for the mercenary", cancellationToken =>
            clock.UntilAsync(() => !Wants(context), TimeSpan.FromSeconds(3), "the mercenary to catch up", cancellationToken).AsTask());

    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default) =>
        new RoutineRunner().RunAsync(Run(context), cancellationToken: cancellationToken);
}
#endregion

#region IInterjection
// Waits for the mercenary when he has fallen behind (one of the Walker's list: register a Walker to add it).
public sealed class WaitForMercenary(IGameState state, IGameClock clock) : IInterjection
{
    public int Priority => 10;

    public bool Wants(InterjectionContext context) =>
        state.Monsters.FirstOrDefault(m => m.IsMercenary) is { } him && him.Position.DistanceTo(state.Player.Position) > 30;

    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default) =>
        await clock.UntilAsync(() => !Wants(context), TimeSpan.FromSeconds(3), "the mercenary to catch up", cancellationToken);
}
#endregion

#region IStuckHandlerSteps
// The same hop as a routine: "hopping out of a stall" shows under the walk while it is tried.
public sealed class BlinkStuckSteps(IMovement movement) : IStuckHandlerSteps
{
    public int Order => 50;

    public Routine Try(StuckContext context, StrongBox<StuckResolution> resolution) => !movement.Can(MobilityKind.Blink)
        ? _ => AsyncEnumerable.Empty<RoutineMark>()
        : Routines.Do("hopping out of a stall", async cancellationToken =>
            resolution.Value = await movement.EscapeAsync(context.Target, cancellationToken) ? StuckResolution.Handled : StuckResolution.NotMine);

    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default) =>
        StuckHandlerSteps.RunAsync(this, context, cancellationToken);
}
#endregion

#region IStuckHandler
// A hop out of the stall, when she can.
public sealed class BlinkStuckHandler(IMovement movement) : IStuckHandler
{
    public int Order => 50;

    public async Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default) =>
        movement.Can(MobilityKind.Blink) && await movement.EscapeAsync(context.Target, cancellationToken)
            ? StuckResolution.Handled
            : StuckResolution.NotMine;
}
#endregion

#region ITravelLeg
// A way of one's own between two areas: the Cow Level by the portal in the Rogue Encampment.
public sealed class CowLevelLeg(IObjectUse objects, IGameState state) : ITravelLeg
{
    public int Order => 5;

    public Task<bool> TryTravelAsync(TravelState travel, CancellationToken cancellationToken = default) =>
        travel is { Here: AreaId.RogueEncampment, Area: AreaId.MooMooFarm }
            ? objects.UseObjectAsync(ObjectId.PermanentTownPortal, until: () => state.Player.Area == AreaId.MooMooFarm, cancellationToken: cancellationToken)
            : Task.FromResult(false);
}
#endregion

#region ITravelLegSteps
// The same leg as a routine: a mark before each step, so the journey can be ended between two and the panel shows it.
public sealed class CowLevelSteps(IObjectUse objects, IGameState state) : ITravelLegSteps
{
    public int Order => 5;

    public Task<bool> TryTravelAsync(TravelState travel, CancellationToken cancellationToken = default) =>
        TravelLegSteps.RunAsync(this, travel, cancellationToken);

    public Routine Take(TravelState travel, StrongBox<bool> took) => travel.Area != AreaId.MooMooFarm
        ? _ => AsyncEnumerable.Empty<RoutineMark>() // not this leg's journey: the next leg is tried
        : travel.Here != AreaId.RogueEncampment
            ? travel.TravelFirstTo(AreaId.RogueEncampment).Then(Routines.Do("", _ => Task.FromResult(took.Value = true)))
            : Routines.Do("taking the portal to the Cow Level", async cancellationToken =>
                took.Value = await objects.UseObjectAsync(ObjectId.PermanentTownPortal,
                    until: () => state.Player.Area == AreaId.MooMooFarm, cancellationToken: cancellationToken));
}
#endregion

#region IWarpObstacleHandlerSteps
// The same fight as a routine: "fighting what stands on the stairs" shows under the way into the level.
public sealed class GuardedWarpSteps(INearbyFight fight) : IWarpObstacleHandlerSteps
{
    public int Order => 10;

    public bool Applies(WarpContext context) => context.Attempt > 0;

    public Routine Clear(WarpContext context, StrongBox<WarpObstacleOutcome> outcome) =>
        Routines.Do("fighting what stands on the stairs", cancellationToken => fight.FightNearbyAsync(10, cancellationToken: cancellationToken));

    public Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default) =>
        WarpObstacleSteps.RunAsync(this, context, cancellationToken);
}
#endregion

#region IWarpObstacleHandler
// Monsters on the stairs: fought before the click.
public sealed class GuardedWarp(INearbyFight fight) : IWarpObstacleHandler
{
    public int Order => 10;

    public bool Applies(WarpContext context) => context.Attempt > 0;

    public async Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default)
    {
        await fight.FightNearbyAsync(10, cancellationToken: cancellationToken);
        return WarpObstacleOutcome.Cleared;
    }
}
#endregion
