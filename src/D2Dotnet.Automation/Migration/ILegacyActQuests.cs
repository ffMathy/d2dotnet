using D2Dotnet.Automation.Characters;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the quests of Act 1 (Quests.Act1, the ClearAreaQuest and
// TravelEast shapes, and the activities of every act's rewards, waypoints and Akara's respec) moved at stage 54, before
// the services they call are reachable from the library as one agent: the game's data and her difficulty and profile,
// the level's NPC presets (the act's map is the bot's), a walk without a fight (Travel East's portal), an object clicked
// by its unit, a new game (GameSessionManager), the acts she has been in and her waypoints (WaypointRegistry, the
// WaypointTraveler), the cinematics (Interaction.Cinematics), the NPC menu (ShopService over NpcDialog), a key, the
// dialog's close, the failure's screenshot, the quest log's picture and the anvil's clicks (the inventory panel's, the SampleBot's). The SampleBot's Bot implements it
// (Bot.Quests.cs), each member the call the old quests made; it goes when the GameAgent of stage 59 reaches these.
// Stage 55 (Act 2, Quests.Act2) added the act she is in and the levels of its map (the true tomb), a fight with one
// monster by its unit (the Summoner, Duriel), her town portal opened here and taken back (Duriel's lair), and the panels
// the orifice's staff goes through (the inventory's, the ImbuePanel the bot holds, the panels closed and the cursor
// cleared).
// Stage 56 (Act 3, Quests.Act3) added the mana topped up before the moat's teleports (Bot.TopUpMana) and a right click on
// an item of the inventory shown (the Potion of Life drunk).
// Stage 58 (Act 5, Quests.Act5) added every placement of an object in a level (the Frigid Highlands' cages), a fight that
// passes some monsters over (Baal on his throne), the enemies about a spot, the nearest open ground of the level she is in,
// the inputs sent so far (a fight going on), whether she is in a game or at the character selection, the end cinematic
// skipped, and a game started on the next difficulty (TheEnd, NextDifficulty).

/// <summary>What the moved quests of the acts still borrow from the SampleBot, beyond the quests' services (<see cref="Quests.QuestServices"/>).</summary>
public interface ILegacyActQuests
{
    /// <summary>The game's data (levels, monsters, super uniques).</summary>
    GameDatabase Data { get; }

    /// <summary>The difficulty of the game she is in.</summary>
    Difficulty Difficulty { get; }

    /// <summary>Her profile (her build, its respec rule).</summary>
    CharacterProfile Profile { get; }

    /// <summary>The menus and panels open (no safe point).</summary>
    OpenMenus ReadMenus();

    /// <summary>The NPC presets of the level she is in: monstats.txt's row (or its row count plus a super unique's) and where, in the world.</summary>
    IReadOnlyList<(int ClassId, Point Position)> NpcPresets();

    /// <summary>Walks to <paramref name="target"/> without fighting, until within <paramref name="arriveWithin"/> or <paramref name="until"/> holds.</summary>
    Task WalkWithoutFightingAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default);

    /// <summary>Clicks the object <paramref name="only"/> (of <paramref name="objectClass"/>) until <paramref name="until"/> holds; false when it never did.</summary>
    Task<bool> UseObjectUnitAsync(ObjectId objectClass, UnitId only, Func<bool>? until = null, CancellationToken cancellationToken = default);

    /// <summary>Leaves the game and starts a new one on the same difficulty.</summary>
    Task NewGameAsync(CancellationToken cancellationToken = default);

    /// <summary>True when she has been in <paramref name="act"/> (a waypoint of it on record, or she stands in it).</summary>
    bool HasBeenInAct(ActId act);

    /// <summary>Waits up to <paramref name="seconds"/> through a cinematic until she stands in <paramref name="area"/>, skipping it; true when she does.</summary>
    Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds, CancellationToken cancellationToken = default);

    /// <summary>The cinematics on arrival in a new act skipped.</summary>
    Task SkipArrivalAsync(CancellationToken cancellationToken = default);

    /// <summary>Picks the NPC's menu row <paramref name="option"/>, by the keys, else by clicks, until <paramref name="done"/> holds; false when it never did.</summary>
    Task<bool> ChooseOptionAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken = default);

    /// <summary>Picks the NPC's menu row <paramref name="option"/> (0 is the first) with the keys, until <paramref name="done"/> holds.</summary>
    Task<bool> ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken = default);

    /// <summary>Presses the key <paramref name="virtualKey"/> (a window message to the game).</summary>
    void PressKey(int virtualKey);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    Task CloseDialogAsync(CancellationToken cancellationToken = default);

    /// <summary>Logs a failure with a screenshot of it (in the trail when one runs).</summary>
    void Failure(string message);

    /// <summary>Opens the quest log, pictures it for the trail, and closes it.</summary>
    void ProofQuestLog(string moment);

    /// <summary>The waypoints of <paramref name="act"/>, in its order.</summary>
    IReadOnlyList<AreaId> WaypointsOf(ActId act);

    /// <summary>True when <paramref name="player"/> has the waypoint of <paramref name="area"/>.</summary>
    bool HasWaypoint(MainPlayer player, AreaId area);

    /// <summary>The waypoint where she stands activated (<paramref name="force"/>: even when it is on record); false when it could not be.</summary>
    Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default);

    /// <summary>
    /// An item she can wear that <paramref name="fits"/> handed to <paramref name="giver"/>'s anvil and accepted for the
    /// reward of <paramref name="quest"/> (<paramref name="what"/>: Charsi's imbue, Larzuk's sockets, Anya's
    /// personalizing); false when it could not be.
    /// </summary>
    Task<bool> AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default);

    /// <summary>The act whose map she is in.</summary>
    ActId CurrentAct { get; }

    /// <summary>True when <paramref name="area"/>, a level of the act she is in, places an object of <paramref name="objectClass"/>.</summary>
    bool LevelPlaces(AreaId area, ObjectId objectClass);

    /// <summary>Fights the monster <paramref name="monster"/> for up to <paramref name="seconds"/> or until it is dead.</summary>
    Task FightAsync(UnitId monster, int seconds, CancellationToken cancellationToken = default);

    /// <summary>Opens a town portal where she stands; false when none opened.</summary>
    Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default);

    /// <summary>From town, back through her portal to <paramref name="area"/> when it leads there; false when she did not go.</summary>
    Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default);

    /// <summary>Opens the inventory panel.</summary>
    Task OpenInventoryAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes every panel open.</summary>
    void ClosePanels();

    /// <summary>Puts down what is on the cursor (into the inventory, else at her feet).</summary>
    Task ClearCursorAsync(CancellationToken cancellationToken = default);

    /// <summary>True while the panel an object opens to take an item (the Horadric Orifice's) is shown.</summary>
    bool ImbuePanelOpen();

    /// <summary>Picks <paramref name="item"/> up from the inventory shown with that panel (<paramref name="why"/>: the wait's name).</summary>
    Task ImbuePickUpAsync(Item item, string why, CancellationToken cancellationToken = default);

    /// <summary>Drops the item on the cursor into that panel's region.</summary>
    Task ImbueDropAsync(string why, CancellationToken cancellationToken = default);

    /// <summary>Presses that panel's button.</summary>
    Task ImbueAcceptAsync(string why, CancellationToken cancellationToken = default);

    /// <summary>
    /// Mana up to <paramref name="percent"/> before something that needs a lot of it (the moat's teleports): potions
    /// drunk, else waited for; true when it got there.
    /// </summary>
    Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default);

    /// <summary>Right-clicks <paramref name="item"/> in the inventory panel shown (a potion drunk).</summary>
    void RightClickInInventory(Item item);

    /// <summary>Every place <paramref name="area"/> (a level of the act she is in) puts an object of <paramref name="objectClass"/>, in the world.</summary>
    IReadOnlyList<Point> PresetPositions(AreaId area, ObjectId objectClass);

    /// <summary>Fights the monsters within <paramref name="range"/> of her that <paramref name="worth"/> picks.</summary>
    Task FightNearbyAsync(int range, Func<Monster, bool> worth, CancellationToken cancellationToken = default);

    /// <summary>The enemies within <paramref name="range"/> of <paramref name="from"/>, the nearest first (no safe point).</summary>
    IReadOnlyList<Monster> Enemies(Point from, int range);

    /// <summary>The open ground of the level she is in nearest <paramref name="target"/>, within <paramref name="within"/>; null when none.</summary>
    Point? NearestWalkable(Point target, int within);

    /// <summary>The inputs sent to the game so far (one more each click or key).</summary>
    int InputCount { get; }

    /// <summary>True while she is in a game.</summary>
    bool IsInGame();

    /// <summary>True while the character selection is shown.</summary>
    bool IsInCharacterSelection();

    /// <summary>The end cinematic skipped (Esc, out of the game), for up to <paramref name="limit"/>.</summary>
    Task SkipEndCinematicAsync(TimeSpan limit, CancellationToken cancellationToken = default);

    /// <summary>From the character selection, a game on <paramref name="difficulty"/> started; false when none was.</summary>
    Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default);

    /// <summary>Leaves the game and starts a new one on <paramref name="difficulty"/>; false when none was.</summary>
    Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default);
}
