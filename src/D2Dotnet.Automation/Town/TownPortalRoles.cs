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

/// <summary>The roles the town portals ask: her, the act, the clicks, the potions, the panels, the monsters, the fight, the fire.</summary>
public sealed class TownPortalRoles
{
    /// <summary>The commands' bus: the walk back to her portal and the portal's use are sent on it.</summary>
    public required Wolverine.IMessageBus Bus { get; init; }

    /// <summary>The roles the town portals ask.</summary>
    /// <param name="player">Her, read afresh at a safe point (was the seam's Player).</param>
    /// <param name="act">The act's map: its town and the routes between levels (was the seam's Town and RouteLength).</param>
    /// <param name="objects">The click on a portal standing in town (the ObjectInteractor's UseObjectAsync).</param>
    /// <param name="clicks">The click through memory on the portal just opened (was the seam's InteractAsync).</param>
    /// <param name="upkeep">The survival check between the steps (the FieldUpkeep's DrinkIfNeededAsync).</param>
    /// <param name="cursor">The item held on the cursor put back before the cast (the InventoryKeeper's ClearCursorAsync).</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="monsters">The enemies near her (was the seam's Enemies).</param>
    /// <param name="fight">The monsters between her and the portal fought (the AreaClearer's FightNearbyAsync).</param>
    /// <param name="grid">The level's grid round her, for the step clear of an arrival (was the seam's GridHere).</param>
    /// <param name="hazards">The burning ground near her (the HazardService's GroundFire).</param>
    /// <param name="teleport">The teleport to her standing portal (the TeleportMobility's TeleportToAsync).</param>
    /// <param name="aim">The aim at her for the tome's cast.</param>
    /// <param name="proof">The failures and the moments, pictured (was the seam's Failure and Proof).</param>
    /// <param name="walker">The walk back in town to where her portal stands, out of sight from where the visit ended.</param>
    public TownPortalRoles(HeartbeatPlayer player, IActMap act, Lazy<IObjectUse> objects, IUnitClicks clicks, Lazy<IFieldUpkeep> upkeep,
        ICursorClearer cursor, PanelCloser panels, MonsterQueries monsters, Lazy<INearbyFight> fight, IPlayerGrid grid, HazardService hazards,
        Lazy<TeleportMobility> teleport, IScreenAim aim, ProofTrail proof, Lazy<IWalker>? walker = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(teleport);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(proof);
        (Player, Act, Objects, Clicks, Upkeep, Cursor, Panels) = (player, act, objects, clicks, upkeep, cursor, panels);
        (Monsters, Fight, Grid, Hazards, Teleport, Aim, Proof) = (monsters, fight, grid, hazards, teleport, aim, proof);
        Walker = walker;
    }

    /// <summary>The walk back to where her portal stands in town, if given.</summary>
    public Lazy<IWalker>? Walker { get; }

    /// <summary>Her, read afresh at a safe point.</summary>
    public HeartbeatPlayer Player { get; }

    /// <summary>The act's map: its town and the routes between levels.</summary>
    public IActMap Act { get; }

    /// <summary>The click on a portal standing in town.</summary>
    public Lazy<IObjectUse> Objects { get; }

    /// <summary>The click through memory on the portal just opened.</summary>
    public IUnitClicks Clicks { get; }

    /// <summary>The survival check between the steps.</summary>
    public Lazy<IFieldUpkeep> Upkeep { get; }

    /// <summary>The item held on the cursor put back before the cast.</summary>
    public ICursorClearer Cursor { get; }

    /// <summary>The panels closed with Escape.</summary>
    public PanelCloser Panels { get; }

    /// <summary>What the monsters near are to her (null: they are counted).</summary>
    public IThreatAssessment? Threats { get; init; }

    /// <summary>The enemies near her.</summary>
    public MonsterQueries Monsters { get; }

    /// <summary>The monsters between her and the portal fought.</summary>
    public Lazy<INearbyFight> Fight { get; }

    /// <summary>The level's grid round her.</summary>
    public IPlayerGrid Grid { get; }

    /// <summary>The burning ground near her.</summary>
    public HazardService Hazards { get; }

    /// <summary>The teleport to her standing portal.</summary>
    public Lazy<TeleportMobility> Teleport { get; }

    /// <summary>The aim at her for the tome's cast.</summary>
    public IScreenAim Aim { get; }

    /// <summary>The failures and the moments, pictured.</summary>
    public ProofTrail Proof { get; }

    /// <summary>True while the level she is in is cleared from its entrance on (the FieldMode's Clearing); never when not given.</summary>
    public Func<bool> Clearing { get; init; } = static () => false;

    /// <summary>True when a waypoint she has is in the level or in one next to it: the way back over the ground is short; never when not given.</summary>
    public Func<AreaId, bool> WaypointNear { get; init; } = static _ => false;

    /// <summary>Whether a teleport from the first point lands at the second in this window (the TeleportPlanner's Reaches); none does when not given.</summary>
    public Func<Point, Point, bool> Reaches { get; init; } = static (_, _) => false;
}
