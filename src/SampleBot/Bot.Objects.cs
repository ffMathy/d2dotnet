using D2Dotnet;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // (Stage 31 of docs/architecture.md: OpenDoorInWay and ClosedDoorOnLine, with the doors that would not open
    // (_stuckDoors) and the door being opened (_openingDoor), moved verbatim to the library's Navigation.DoorService.)
    /// <summary>A closed door (one that can still be clicked) within 2 subtiles of the line from a to b, if any.</summary>
    private GameObject? ClosedDoorOnLine(Point a, Point b) => Doors.ClosedDoorOnLine(a, b);

    // ---- Objects and NPCs ----

    // Stage 33 of docs/architecture.md: UseObject and PresetPosition moved verbatim to the library's
    // Interaction.ObjectInteractor, TalkTo, OpenDialog and CloseDialog to its NpcInteractor, UseNearbyObjects (with the
    // objects used, _usedObjects, and the reaches) to its ShrineUser (Bot.Interaction.cs builds them). Forwarders until
    // stage 69.

    /// <summary>Where the player's level places an object (its first preset of that class), in world subtiles; null when it has none.</summary>
    public Point? PresetPosition(ObjectId objectClass, AreaId? area = null) => Objects.PresetPosition(objectClass, area);

    /// <summary>
    /// Walks up to the nearest object of the class (it must be in sight), and clicks it once the game says it is under
    /// the cursor; then waits up to 3 seconds for <paramref name="until"/>. False when there is no such object or it
    /// could not be clicked.
    /// </summary>
    // (Stage 63: the ObjectInteractor's and NpcInteractor's members are asynchronous; the bot's own callers wait for them
    // here until their stages.)
    public bool UseObject(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null) => SyncBridge.Run(() => Objects.UseObjectAsync(objectClass, until, only));

    /// <summary>
    /// Walks up to the NPC and talks to them: opens their dialog, lets any quest speech run for up to
    /// <paramref name="speech"/> seconds, and closes it with Esc. False when the NPC is not in sight or the dialog did
    /// not open.
    /// </summary>
    public bool TalkTo(MonsterId npc, int speech = 2) => SyncBridge.Run(() => Npcs.TalkToAsync(npc, speech));

    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    public bool OpenDialog(MonsterId npc, bool speechIsEnough = false) => SyncBridge.Run(() => Npcs.OpenDialogAsync(npc, speechIsEnough));

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    public void CloseDialog() => SyncBridge.Run(() => Npcs.CloseDialogAsync());

    // ---- Chests and shrines ----

    /// <summary>
    /// Opens the chests within <see cref="ObjectReach"/> when no monster is within 15, and uses the shrines within
    /// <see cref="ShrineReach"/> that help now when no monster is within 8 (with <paramref name="shrinesOnly"/>, the
    /// shrines alone). What a chest drops is picked up after.
    /// </summary>
    public void UseNearbyObjects(bool shrinesOnly = false) => SyncBridge.Run(() => Shrines.UseNearbyObjectsAsync(shrinesOnly));
}
