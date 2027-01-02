using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Town;

// Stage 69 (step 13) of the architecture's migration: what the town portals borrowed from the SampleBot's bot through the
// ILegacyTownPortal seam, now the roles that do it, handed to the TownPortalService together (as WalkerRoles are to the
// walk). The portals sit in a cycle (the survival check goes home by portal, the object click walks, the fight and the
// teleport move): those edges are Lazy, so no role is made before the portals it takes.

/// <summary>The roles the town portals ask: them, the act, the clicks, the potions, the panels, the monsters, the fire.</summary>
public sealed class TownPortalRoles
{
    /// <summary>The commands' bus: the walk back to their portal and the portal's use are sent on it.</summary>
    public required Wolverine.IMessageBus Bus { get; init; }

    /// <summary>The roles the town portals ask.</summary>
    /// <param name="player">Them, read afresh at a safe point (was the seam's Player).</param>
    /// <param name="act">The act's map: its town and the routes between levels (was the seam's Town and RouteLength).</param>
    /// <param name="clicks">The click through memory on the portal just opened (was the seam's InteractAsync).</param>
    /// <param name="upkeep">The survival check between the steps (the FieldUpkeep's DrinkIfNeededAsync).</param>
    /// <param name="cursor">The item held on the cursor put back before the cast (the InventoryKeeper's ClearCursorAsync).</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="monsters">The enemies near them (was the seam's Enemies).</param>
    /// <param name="grid">The level's grid round them, for the step clear of an arrival (was the seam's GridHere).</param>
    /// <param name="hazards">The burning ground near them (the HazardService's GroundFire).</param>
    /// <param name="teleport">The teleport to their standing portal (the TeleportMobility's TeleportToAsync).</param>
    /// <param name="aim">The aim at them for the tome's cast.</param>
    /// <param name="proof">The failures and the moments, pictured (was the seam's Failure and Proof).</param>
    public TownPortalRoles(HeartbeatPlayer player, IActMap act, IUnitClicks clicks, Lazy<IFieldUpkeep> upkeep,
        ICursorClearer cursor, PanelCloser panels, MonsterQueries monsters, IPlayerGrid grid, HazardService hazards,
        Lazy<TeleportMobility> teleport, IScreenAim aim, ProofTrail proof)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(teleport);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(proof);
        (Player, Act, Clicks, Upkeep, Cursor, Panels) = (player, act, clicks, upkeep, cursor, panels);
        (Monsters, Grid, Hazards, Teleport, Aim, Proof) = (monsters, grid, hazards, teleport, aim, proof);
    }

    /// <summary>Them, read afresh at a safe point.</summary>
    public HeartbeatPlayer Player { get; }

    /// <summary>The act's map: its town and the routes between levels.</summary>
    public IActMap Act { get; }

    /// <summary>The click through memory on the portal just opened.</summary>
    public IUnitClicks Clicks { get; }

    /// <summary>The survival check between the steps.</summary>
    public Lazy<IFieldUpkeep> Upkeep { get; }

    /// <summary>The item held on the cursor put back before the cast.</summary>
    public ICursorClearer Cursor { get; }

    /// <summary>The panels closed with Escape.</summary>
    public PanelCloser Panels { get; }

    /// <summary>What the monsters near are to them (null: they are counted).</summary>
    public IThreatAssessment? Threats { get; init; }

    /// <summary>The enemies near them.</summary>
    public MonsterQueries Monsters { get; }

    /// <summary>The level's grid round them.</summary>
    public IPlayerGrid Grid { get; }

    /// <summary>The burning ground near them.</summary>
    public HazardService Hazards { get; }

    /// <summary>The teleport to their standing portal.</summary>
    public Lazy<TeleportMobility> Teleport { get; }

    /// <summary>The aim at them for the tome's cast.</summary>
    public IScreenAim Aim { get; }

    /// <summary>The failures and the moments, pictured.</summary>
    public ProofTrail Proof { get; }

    /// <summary>True while the level the character is in is cleared from its entrance on (the FieldMode's Clearing); never when not given.</summary>
    public Func<bool> Clearing { get; init; } = static () => false;

    /// <summary>How many levels from a waypoint of theirs a level may be for the way back to it over the ground to be short.</summary>
    // (Two: the Throne of Destruction is two from the Worldstone Keep's. Six of the last wave's stood round the portal there, 85 % and
    // 282 % of their life at once by their own reckoning, and the character went back in among them twice, struck out within 3 s each time
    // and then out of the game with all five waves to do again; run3936 17:54:47-17:55:30, 23 December 2026. The walk is a minute or two.)
    public const int WaypointNearBy = 2;

    /// <summary>What the character puts on and calls before they step back out of town (null: nothing).</summary>
    public Func<CancellationToken, Task>? Ready { get; init; }

    /// <summary>True when a waypoint the character has is in the level or within <see cref="WaypointNearBy"/> of it: the way back over the ground is short; never when not given.</summary>
    public Func<AreaId, bool> WaypointNear { get; init; } = static _ => false;

    /// <summary>True when a rejuvenation was drunk within the last seconds: the life the character has is what it gave, not what the fight left (null: never).</summary>
    public Func<bool>? Rejuvenated { get; init; }

    /// <summary>True when the way back to a level over the ground crosses no other: a waypoint the character has is in it, or it lies right outside the town; never when not given.</summary>
    public Func<AreaId, bool> NothingBetween { get; init; } = static _ => false;

    /// <summary>The levels left to walk to one by the waypoint to take towards it from here (the WaypointTraveler's WaypointTowards); null when none is worth it, or not given.</summary>
    public Func<AreaId, int?>? LeftByWaypoint { get; init; }

    /// <summary>Whether the character fights where a boss stands, at arm's length or with hammers round them: then coming out beside one is where they want to be; never when not given.</summary>
    public Func<bool> FightsBesideBosses { get; init; } = static () => false;

    /// <summary>Puts a summon that shields beside a boss (<see cref="Combat.SummonAtTheBoss"/>), when the character has one; not when not given.</summary>
    public Func<D2Dotnet.Game.MainPlayer, D2Dotnet.Game.Monster, CancellationToken, Task>? HoldBoss { get; init; }

    /// <summary>Blinds the monsters about (<see cref="Combat.BlindTheCrowd"/>) as the character comes out of a portal among them, when their build can; not when not given.</summary>
    public Func<CancellationToken, Task>? BlindCrowd { get; init; }

    /// <summary>
    /// Holds those who hem the character in (<see cref="Combat.StunTheCrowd.HoldAsync"/>) before a portal home is opened among them; false when it cannot. Not when not given.
    /// </summary>
    public Func<CancellationToken, Task<bool>>? StunCrowd { get; init; }

    /// <summary>
    /// Teleports there with the charges of a staff on their weapon swap (<see cref="Combat.WeaponSwapCast"/>), onto a portal that monsters keep them from; false when they have none. Not when not given.
    /// </summary>
    public Func<D2Dotnet.Point, CancellationToken, Task<bool>>? HopWithStaff { get; init; }

    /// <summary>Told as the character has teleported clear of the monsters round them, so that the watch on their life forgets what struck them there; null: not told.</summary>
    public Action? LandedClear { get; init; }

    /// <summary>Whether the first traps against a monster are still to be laid (<see cref="Combat.TrapsAtWork.NoneYet"/>): with it running up, the walk brings no portal along, the fight opens one once they stand (null: never).</summary>
    public Func<D2Dotnet.Game.MainPlayer, D2Dotnet.Game.Monster, bool>? TrapsFirst { get; init; }

    /// <summary>Where a hop takes them out of the line of several that shoot at them as they come out of a portal (<see cref="Combat.TakeCover.OutOfSight"/>); null: nowhere, or not given.</summary>
    public Func<D2Dotnet.Game.MainPlayer, Point?>? OutOfSight { get; init; }

    /// <summary>Whether a teleport from the first point lands at the second in this window (the TeleportPlanner's Reaches); none does when not given.</summary>
    public Func<Point, Point, bool> Reaches { get; init; } = static (_, _) => false;

    /// <summary>How far a monster's blows reach them, by the tables (MonsterStrength's Reach); 0, as within a swing, when not given.</summary>
    public Func<D2Dotnet.Game.Monster, int> ReachOf { get; init; } = static _ => 0;
}
