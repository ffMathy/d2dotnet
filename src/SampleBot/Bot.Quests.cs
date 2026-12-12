using D2Dotnet;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

// Stage 53 of docs/architecture.md: the library's quest shapes (Quests.QuestActivity, QuestSteps) and the quest weapon worn
// for a moment (Items.EquipmentService and its WieldScope) take their steps through these seams, each member the call the
// old quests made (fighting on the way, as they all walked), until those steps move (stages 54 to 69).
// Stage 54: the moved quests of the acts (Quests.Act1, the ClearAreaQuest and TravelEast shapes, the rewards, waypoints
// and respec activities) take what they borrow beyond these through ILegacyActQuests, and their steps from QuestServices.
// Stage 55: Act 2's (Quests.Act2) add the act's map, a fight by unit, her portal, and the orifice's panels (ImbueUi).
// Stage 56: Act 3's (Quests.Act3) add the mana topped up and a right click in the inventory (the Potion of Life).
// Stage 58: Act 5's (Quests.Act5) add a level's placements (the cages), a fight passing some over (Baal on his throne), the
// enemies about a spot, the nearest open ground, the inputs sent, the game's and the character selection's reads, the end
// cinematic skipped, and a game on the next difficulty (TheEnd, NextDifficulty).
// Stage 69 (step 15): ILegacyQuestSteps and ILegacyEquipment are retired: the QuestServices hold the library's roles the
// seam forwarded to (the reader, her read, the Traveler with its GoToAsync, the Walker, the grid, the LevelExplorer, the
// AreaClearer, the BossFighter, the ObjectInteractor, the act's map for the presets, the LootCollector, the
// InventoryKeeper, the NpcInteractor, the AreaTransitionWaiter, the WaypointTraveler, the HoradricCube and the trail), the
// EquipmentService her read and the library's QuestWeapons (the SampleBot's QuestEquipment, moved, with the OldWeapon that
// was the bot's). They stay hand-built here: the walk, the fights, the objects, the NPCs, the pick-up, the cube and the
// quest weapons' panels are the bot's hand-built roles still.
internal sealed partial class Bot : ILegacyActQuests
{
    private QuestServices? _questServices;

    /// <summary>What the library's quests take their steps with: the library's roles, the clock, the quest weapons worn for a moment.</summary>
    public QuestServices QuestServices => _questServices ??= new QuestServices(reader, PlayerRead, Traveler, Walker, PlayerGrid, Explorer, Clearer,
        Bosses, Objects, ActMap, Loot, InventoryKeeper, Npcs, Transitions, WaypointTravel, Cube, Heart.Trail, Clock,
        new EquipmentService(PlayerRead, QuestWeapons, new WieldFileStore(BotStores.Folder), new BotLogger<EquipmentService>()), new BotLogger<QuestActivity>());

    /// <summary>
    /// The quests' equipment clicks: an item onto a reward giver's anvil, a quest weapon worn for a moment and the one it
    /// replaced worn again (stage 69, step 15: the SampleBot's QuestEquipment, moved to the library).
    /// </summary>
    public QuestWeapons QuestWeapons => field ??= new QuestWeapons(PlayerRead, reader, Clock, Items, InventoryKeeper, InventoryKeeper, PanelCloser,
        InventoryUi, Ui, new Lazy<D2Dotnet.Automation.Town.ShopService>(() => Shops), Heart.Trail, new Lazy<D2Dotnet.Automation.Interaction.LootCollector>(() => Loot),
        new BotLogger<QuestWeapons>());

    GameDatabase ILegacyActQuests.Data => Data;

    Difficulty ILegacyActQuests.Difficulty => Act.Difficulty;

    CharacterProfile ILegacyActQuests.Profile => Profile;

    OpenMenus ILegacyActQuests.ReadMenus() => reader.ReadMenus();

    // (Stage 69: NpcPresets, LevelPlaces, PresetPositions and NearestWalkable are the library's ActMapCache and WorldGrid.)
    IReadOnlyList<(int ClassId, Point Position)> ILegacyActQuests.NpcPresets() => ActMap.NpcPresets(Player().Area);

    async Task ILegacyActQuests.WalkWithoutFightingAsync(Point target, int arriveWithin, Func<bool>? until, CancellationToken cancellationToken) =>
        await Walker.WalkToAsync(GridHere(), target, arriveWithin, fight: false, until, cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.UseObjectUnitAsync(ObjectId objectClass, UnitId only, Func<bool>? until, CancellationToken cancellationToken) => await UseObjectAsync(objectClass, until, only, cancellationToken: cancellationToken);

    Task ILegacyActQuests.NewGameAsync(CancellationToken cancellationToken) => Session.NewGameAsync(cancellationToken: cancellationToken);

    bool ILegacyActQuests.HasBeenInAct(ActId act) => HasBeenInAct(act);

    async Task<bool> ILegacyActQuests.WaitThroughCinematicAsync(AreaId area, int seconds, CancellationToken cancellationToken) => await Cinematics.WaitThroughCinematicAsync(area, seconds, cancellationToken: cancellationToken);

    Task ILegacyActQuests.SkipArrivalAsync(CancellationToken cancellationToken) => Cinematics.SkipArrivalAsync(cancellationToken: cancellationToken);

    // (Stage 64: the check awaited: TravelEast's waits through the closing cinematic.)
    Task<bool> ILegacyActQuests.ChooseOptionAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken) =>
        Shops.ChooseOptionUntilAsync(npc, done, settle, option, cancellationToken);

    async Task<bool> ILegacyActQuests.ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken) =>
        await Shop.ChooseOptionByKeysAsync(this, npc, done, settle, option, cancellationToken: cancellationToken);

    void ILegacyActQuests.PressKey(int virtualKey) => Input.PressKey(virtualKey);

    async Task ILegacyActQuests.CloseDialogAsync(CancellationToken cancellationToken) => await CloseDialogAsync(cancellationToken: cancellationToken);

    void ILegacyActQuests.Failure(string message) => Failure(message);

    void ILegacyActQuests.ProofQuestLog(string moment) => ProofQuestLog(moment);

    IReadOnlyList<AreaId> ILegacyActQuests.WaypointsOf(ActId act) => WaypointsOf(act);

    bool ILegacyActQuests.HasWaypoint(MainPlayer player, AreaId area) => HasWaypoint(player, area);

    async Task<bool> ILegacyActQuests.ActivateWaypointAsync(bool force, CancellationToken cancellationToken) => await ActivateWaypointAsync(force, cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken) => await QuestWeapons.AnvilAsync(quest, giver, what, fits, cancellationToken: cancellationToken);

    ActId ILegacyActQuests.CurrentAct => Act.Act;

    bool ILegacyActQuests.LevelPlaces(AreaId area, ObjectId objectClass) => ActMap.LevelPlaces(area, objectClass);

    async Task ILegacyActQuests.FightAsync(UnitId monster, int seconds, CancellationToken cancellationToken) => await FightAsync(monster, seconds, cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.OpenPortalHereAsync(CancellationToken cancellationToken) => await OpenPortalHereAsync(cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken) => await ReturnThroughPortalAsync(area, cancellationToken: cancellationToken);

    async Task ILegacyActQuests.OpenInventoryAsync(CancellationToken cancellationToken) => await InventoryUi.OpenAsync(cancellationToken: cancellationToken);

    void ILegacyActQuests.ClosePanels() => ClosePanels();

    async Task ILegacyActQuests.ClearCursorAsync(CancellationToken cancellationToken) => await ClearCursorAsync(cancellationToken: cancellationToken);

    bool ILegacyActQuests.ImbuePanelOpen() => ImbueUi.IsOpen();

    Task ILegacyActQuests.ImbuePickUpAsync(Item item, string why, CancellationToken cancellationToken) => ImbueUi.PickUpAsync(item, why, cancellationToken: cancellationToken);

    Task ILegacyActQuests.ImbueDropAsync(string why, CancellationToken cancellationToken) => ImbueUi.DropAsync(why, cancellationToken: cancellationToken);

    Task ILegacyActQuests.ImbueAcceptAsync(string why, CancellationToken cancellationToken) => ImbueUi.AcceptAsync(why, cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.TopUpManaAsync(int percent, CancellationToken cancellationToken) => await Upkeep.TopUpManaAsync(percent, cancellationToken: cancellationToken);

    void ILegacyActQuests.RightClickInInventory(Item item) => Ui.ClickRightPanel(InventoryUi.CentreOf(item), right: true);

    IReadOnlyList<Point> ILegacyActQuests.PresetPositions(AreaId area, ObjectId objectClass) => ActMap.PresetPositions(area, objectClass);

    async Task ILegacyActQuests.FightNearbyAsync(int range, Func<Monster, bool> worth, CancellationToken cancellationToken) => await FightNearbyAsync(range, worth, cancellationToken: cancellationToken);

    IReadOnlyList<Monster> ILegacyActQuests.Enemies(Point from, int range) => Enemies(from, range).ToList();

    Point? ILegacyActQuests.NearestWalkable(Point target, int within) => Grid.NearestWalkable(Player().Area, target, within);

    int ILegacyActQuests.InputCount => InputCount;

    bool ILegacyActQuests.IsInGame() => reader.IsInGame();

    bool ILegacyActQuests.IsInCharacterSelection() => reader.IsInCharacterSelection();

    Task ILegacyActQuests.SkipEndCinematicAsync(TimeSpan limit, CancellationToken cancellationToken) => Cinematics.SkipEndAsync(limit, cancellationToken: cancellationToken);

    Task<bool> ILegacyActQuests.StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken) => Session.StartFromCharacterSelectionAsync(difficulty, cancellationToken: cancellationToken);

    Task<bool> ILegacyActQuests.NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken) => Session.NewGameOnAsync(difficulty, cancellationToken: cancellationToken);
}
