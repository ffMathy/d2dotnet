using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the doors, the warps, the seams between levels and the
// exploring of a level (Navigation.DoorService, WarpTraveler, SeamCrosser and LevelExplorer) moved at stage 31, before
// what they call: the act's generated map (Bot.Act, the game's scope at stage 32), the general object click
// (Bot.UseObject, ObjectInteractor at stage 33), the click on a unit through memory or on the screen (Bot.Clicks,
// ClickTargets, the Windows project's at stage 69), the drink and the fight round her while at a warp (Bot.ClearAround,
// stage 34), the retreat flag (Bot.Retreating), the failure's screenshot (Bot.Failure), the mercenary's kind checked in
// each room (TownChores.CheckMercenaryKind, stage 37) and the repairs trip (Bot.LowestDurability, RepairsAffordable and
// _nextRepairTrip, the TownTripCheck of stage 33). Stage 32's travel and waypoints (Navigation.Traveler, its legs and the
// WaypointTraveler) borrow the same, and the NPC dialog closed after a waypoint that did not take her (Bot.CloseDialog,
// NpcInteractor at stage 33). Stage 33: UseObject and CloseDialog are the library's ObjectInteractor and NpcInteractor,
// which the bot forwards to, still reached through this seam (the walk opens doors and the object click walks; the NPCs
// travel and the travel closes dialogs) until the composition root builds them; the repairs trip is the TownTripCheck's,
// forwarded the same way. The SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the doors, warps, seams and exploring still borrow from the SampleBot's bot.</summary>
public interface ILegacyNavigation
{
    /// <summary>The generated map of the act she is in (its levels, rooms, exits, seed and difficulty).</summary>
    GeneratedAct Act { get; }

    /// <summary>True while she runs from danger (a retreat): nothing is fought on the way.</summary>
    bool Retreating { get; }

    /// <summary>
    /// Uses the nearest object of <paramref name="objectClass"/> (<paramref name="only"/> that one, when given): walks up
    /// to it and clicks it, then waits for <paramref name="until"/>. False when it could not.
    /// </summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clicks a unit (through the game's memory with the hook in, else found on the screen); false when it was never
    /// under the cursor.
    /// </summary>
    /// <param name="key">The kind's key for the screen search ("Warp:12", "Object:60").</param>
    /// <param name="type">The unit's type.</param>
    /// <param name="id">The unit.</param>
    /// <param name="position">Where it is, in world subtiles.</param>
    /// <param name="dataPoint">The kind's point from the game data, or null when it has none.</param>
    /// <param name="fallback">Where to start the screen search, in original pixels from the spot.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> ClickUnitAsync(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback, CancellationToken cancellationToken = default);

    /// <summary>Clicks the unit through the game's memory, the cursor aimed <paramref name="aim"/> from its spot.</summary>
    /// <remarks>(Stage 63: asynchronous, as the targeter's click it forwards to is.)</remarks>
    Task InteractAsync(UnitType type, UnitId id, Point position, (int X, int Y) aim, CancellationToken cancellationToken = default);

    /// <summary>A potion when needed, and the monsters close by fought (nothing on a retreat).</summary>
    Task ClearAroundAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task CloseDialogAsync(CancellationToken cancellationToken = default);

    /// <summary>Logs a failure, with a screenshot of it.</summary>
    void Failure(string message);

    /// <summary>The mercenary's kind checked (a room of an exploring walk).</summary>
    void CheckMercenaryKind();

    /// <summary>To town for repairs when her gear is nearly broken and the gold is there (throws the NeedTown).</summary>
    void RepairTripIfDue();
}
