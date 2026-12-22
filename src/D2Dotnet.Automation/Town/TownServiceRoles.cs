using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 69 (step 14) of the architecture's migration: what the town's services (the gold, the stash, the cube, the restock, the
// repairs, the identify, the mercenary) and the items' (the runewords made, the base hunt) borrowed from the SampleBot's
// bot through the ILegacyTownServices seam, now the roles that do it, handed to them together (as TownPortalRoles are to
// the town portals). The object click, the NPC's dialog and the pick-up walk (and the walk comes back to the town): those
// edges are Lazy, so no role is made before the services it takes.

/// <summary>The roles the town's services ask: them, the act's town, the field's mode, what the character carries, the cursor, the panels, the clicks, the pictures.</summary>
public sealed class TownServiceRoles
{
    /// <summary>The roles the town's services ask.</summary>
    /// <param name="player">Them, read afresh at a safe point (was the seam's Player).</param>
    /// <param name="act">The act's map, for its town (was the seam's Town: the Traveler's town, over the same map).</param>
    /// <param name="field">The field's mode: gold farming buys no potion (was the seam's NoPotions).</param>
    /// <param name="carried">What the character carries and how worn their gear is (the InventoryKeeper's HasItem, KeysCarried, TownPortals, LowestDurability).</param>
    /// <param name="cursor">An item held on the cursor put back (the InventoryKeeper's ClearCursorAsync).</param>
    /// <param name="room">What the character carries, and what goes first when room is made (<see cref="InventoryKeeper.GivenUpFor"/>; the room itself is the command <see cref="MakeRoom"/>).</param>
    /// <param name="panels">The panels closed with Escape (was the seam's ClosePanels).</param>
    /// <param name="stower">The town chores' close: the cursor's item stowed, then the panels closed (was the seam's StowCursorAndClosePanelsAsync).</param>
    /// <param name="objects">The stash and other objects used (the ObjectInteractor's UseObjectAsync).</param>
    /// <param name="dialogs">An NPC's dialog or shop closed (the NpcInteractor's CloseDialogAsync).</param>
    /// <param name="loot">What the cube dropped picked up, a stray item left lying (the LootCollector's PickUpNearbyAsync and Ignore).</param>
    /// <param name="proof">The failures and the moments, pictured (was the seam's Failure and Proof).</param>
    /// <param name="bus">The commands' bus: one service's action sent by another (the gold fetched for a repair, the loot sold).</param>
    public TownServiceRoles(HeartbeatPlayer player, IActMap act, FieldMode field, ICarriedItems carried, ICursorClearer cursor, InventoryKeeper room,
        PanelCloser panels, CursorStower stower, Lazy<IObjectUse> objects, Lazy<INpcDialogOpener> dialogs, Lazy<LootCollector> loot, ProofTrail proof,
        Wolverine.IMessageBus bus)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(carried);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(stower);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(bus);
        (Player, Act, Field, Carried, Cursor, Room) = (player, act, field, carried, cursor, room);
        (Panels, Stower, Objects, Dialogs, Loot, Proof, Bus) = (panels, stower, objects, dialogs, loot, proof, bus);
    }

    /// <summary>Them, read afresh at a safe point.</summary>
    public HeartbeatPlayer Player { get; }

    /// <summary>The act's map.</summary>
    public IActMap Act { get; }

    /// <summary>The town of the act the character is in: the act's first town level (the Traveler's rule, which Bot.Town forwarded to).</summary>
    public AreaId Town => Act.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <summary>The field's mode: gold farming buys no potion but the cheapest for the belt.</summary>
    public FieldMode Field { get; }

    /// <summary>What the character carries and how worn their gear is.</summary>
    public ICarriedItems Carried { get; }

    /// <summary>An item held on the cursor put back.</summary>
    public ICursorClearer Cursor { get; }

    /// <summary>What the character carries, and what goes first when room is made.</summary>
    public InventoryKeeper Room { get; }

    /// <summary>The panels closed with Escape.</summary>
    public PanelCloser Panels { get; }

    /// <summary>The town chores' close: the cursor's item stowed, then the panels closed.</summary>
    public CursorStower Stower { get; }

    /// <summary>The stash and other objects used.</summary>
    public Lazy<IObjectUse> Objects { get; }

    /// <summary>An NPC's dialog or shop closed.</summary>
    public Lazy<INpcDialogOpener> Dialogs { get; }

    /// <summary>What lies near picked up, and a stray item left lying.</summary>
    public Lazy<LootCollector> Loot { get; }

    /// <summary>The failures and the moments, pictured.</summary>
    public ProofTrail Proof { get; }

    /// <summary>The commands' bus: one service's action sent by another.</summary>
    public Wolverine.IMessageBus Bus { get; }
}
