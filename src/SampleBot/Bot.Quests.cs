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
internal sealed partial class Bot : ILegacyQuestSteps, ILegacyEquipment, ILegacyActQuests
{
    private QuestServices? _questServices;

    /// <summary>What the library's quests take their steps with: this bot, the clock, the quest weapons worn for a moment.</summary>
    public QuestServices QuestServices => _questServices ??= new QuestServices(this, Clock,
        new EquipmentService(this, new WieldFileStore(BotStores.Folder), new BotLogger<EquipmentService>()), new BotLogger<QuestActivity>());

    AreaId ILegacyQuestSteps.Town => Town;

    /// <summary>The weapon Khalim's Will replaced, worn again once the orb is smashed (stage 69: was the static Act3.OldWeapon).</summary>
    internal UnitId? OldWeapon { get; set; }

    MainPlayer ILegacyQuestSteps.Player() => Player();

    MainPlayer? ILegacyQuestSteps.ReadPlayer() => reader.ReadMainPlayer();

    IReadOnlyList<Item> ILegacyQuestSteps.ReadItems() => reader.ReadInventory().Items;

    IReadOnlyList<GameObject> ILegacyQuestSteps.ReadObjects() => reader.ReadObjects();

    IReadOnlyList<Monster> ILegacyQuestSteps.ReadMonsters() => reader.ReadMonsters();

    QuestStatus ILegacyQuestSteps.QuestState(QuestId quest) => reader.ReadQuests().GetValueOrDefault(quest);

    async Task ILegacyQuestSteps.TravelToAsync(AreaId area, CancellationToken cancellationToken) => await TravelToAsync(area, cancellationToken: cancellationToken);

    Point? ILegacyQuestSteps.PresetPosition(ObjectId objectClass, AreaId? area) => PresetPosition(objectClass, area);

    Point? ILegacyQuestSteps.PresetMonster(MonsterId monster) => PresetMonster(monster);

    async Task ILegacyQuestSteps.WalkToAsync(Point target, int arriveWithin, Func<bool>? until, CancellationToken cancellationToken) =>
        await Walker.WalkToAsync(GridHere(), target, arriveWithin, fight: true, until, cancellationToken: cancellationToken);

    async Task ILegacyQuestSteps.GoToAsync(Point target, int arriveWithin, Func<bool>? until, CancellationToken cancellationToken) => await GoToAsync(target, arriveWithin, until, cancellationToken: cancellationToken);

    async Task ILegacyQuestSteps.ExploreLevelAsync(Func<bool>? until, CancellationToken cancellationToken) => await Explorer.ExploreAsync(until, cancellationToken: cancellationToken);

    async Task ILegacyQuestSteps.FightNearbyAsync(int range, CancellationToken cancellationToken) => await FightNearbyAsync(range, cancellationToken: cancellationToken);

    Task<bool> ILegacyQuestSteps.FightBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken) => Bosses.FightAsync(isBoss, name, cancellationToken: cancellationToken);

    async Task<bool> ILegacyQuestSteps.UseObjectAsync(ObjectId objectClass, Func<bool>? until, CancellationToken cancellationToken) => await UseObjectAsync(objectClass, until, cancellationToken: cancellationToken);

    async Task ILegacyQuestSteps.PickUpNearbyAsync(int range, CancellationToken cancellationToken) => await PickUpNearbyAsync(range, cancellationToken: cancellationToken);

    bool ILegacyQuestSteps.HasItem(ItemId item) => HasItem(item);

    void ILegacyQuestSteps.KeepQuestItem(ItemId item) => QuestItems.Add(item);

    async Task<bool> ILegacyQuestSteps.TalkToAsync(MonsterId npc, int speech, CancellationToken cancellationToken) => await TalkToAsync(npc, speech, cancellationToken: cancellationToken);

    async Task<bool> ILegacyQuestSteps.WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken) => await Transitions.WaitForAreaAsync(area, seconds, cancellationToken: cancellationToken);

    async Task ILegacyQuestSteps.ActivateWaypointHereAsync(CancellationToken cancellationToken) => await ActivateWaypointHereAsync(cancellationToken: cancellationToken);

    Task ILegacyQuestSteps.TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, CancellationToken cancellationToken) => Cube.TransmuteAsync(inputs, output, cancellationToken: cancellationToken);

    void ILegacyQuestSteps.Proof(string moment) => Proof(moment);

    string ILegacyEquipment.CharacterName => Player().Name;

    async Task<UnitId?> ILegacyEquipment.WearInHandAsync(ItemId item, CancellationToken cancellationToken) => await QuestEquipment.WearInHandAsync(this, item, cancellationToken: cancellationToken);

    async Task ILegacyEquipment.WearOldWeaponAsync(ItemId instead, UnitId? old, CancellationToken cancellationToken) => await QuestEquipment.WearOldWeaponAsync(this, instead, old, cancellationToken: cancellationToken);

    GameDatabase ILegacyActQuests.Data => Data;

    Difficulty ILegacyActQuests.Difficulty => Act.Difficulty;

    CharacterProfile ILegacyActQuests.Profile => Profile;

    OpenMenus ILegacyActQuests.ReadMenus() => reader.ReadMenus();

    IReadOnlyList<(int ClassId, Point Position)> ILegacyActQuests.NpcPresets() =>
        Act[Player().Area] is { } here
            ? here.Presets.Where(p => p.Kind == D2Dotnet.Maps.PresetKind.Npc).Select(p => (p.ClassId, here.ToWorld(p.Position))).ToList()
            : [];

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

    async Task<bool> ILegacyActQuests.AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken) => await QuestEquipment.AnvilAsync(this, quest, giver, what, fits, cancellationToken: cancellationToken);

    ActId ILegacyActQuests.CurrentAct => Act.Act;

    bool ILegacyActQuests.LevelPlaces(AreaId area, ObjectId objectClass) =>
        Act.Find(area) is { } level
        && level.Presets.Any(p => p.Kind == D2Dotnet.Maps.PresetKind.Object && p.ClassId == (int)objectClass);

    async Task ILegacyActQuests.FightAsync(UnitId monster, int seconds, CancellationToken cancellationToken) => await FightAsync(monster, seconds, cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.OpenPortalHereAsync(CancellationToken cancellationToken) => await OpenPortalHereAsync(cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken) => await ReturnThroughPortalAsync(area, cancellationToken: cancellationToken);

    async Task ILegacyActQuests.OpenInventoryAsync(CancellationToken cancellationToken) => await InventoryPanel.OpenAsync(this, cancellationToken: cancellationToken);

    void ILegacyActQuests.ClosePanels() => ClosePanels();

    async Task ILegacyActQuests.ClearCursorAsync(CancellationToken cancellationToken) => await ClearCursorAsync(cancellationToken: cancellationToken);

    bool ILegacyActQuests.ImbuePanelOpen() => ImbueUi.IsOpen();

    Task ILegacyActQuests.ImbuePickUpAsync(Item item, string why, CancellationToken cancellationToken) => ImbueUi.PickUpAsync(item, why, cancellationToken: cancellationToken);

    Task ILegacyActQuests.ImbueDropAsync(string why, CancellationToken cancellationToken) => ImbueUi.DropAsync(why, cancellationToken: cancellationToken);

    Task ILegacyActQuests.ImbueAcceptAsync(string why, CancellationToken cancellationToken) => ImbueUi.AcceptAsync(why, cancellationToken: cancellationToken);

    async Task<bool> ILegacyActQuests.TopUpManaAsync(int percent, CancellationToken cancellationToken) => await TopUpManaAsync(percent, cancellationToken: cancellationToken);

    void ILegacyActQuests.RightClickInInventory(Item item) => Ui.ClickRightPanel(InventoryPanel.CentreOf(item), right: true);

    IReadOnlyList<Point> ILegacyActQuests.PresetPositions(AreaId area, ObjectId objectClass)
    {
        var level = Act[area];
        return level.Presets.Where(p => p.Kind == D2Dotnet.Maps.PresetKind.Object && p.ClassId == (int)objectClass)
            .Select(p => level.ToWorld(p.Position)).ToList();
    }

    async Task ILegacyActQuests.FightNearbyAsync(int range, Func<Monster, bool> worth, CancellationToken cancellationToken) => await FightNearbyAsync(range, worth, cancellationToken: cancellationToken);

    IReadOnlyList<Monster> ILegacyActQuests.Enemies(Point from, int range) => Enemies(from, range).ToList();

    Point? ILegacyActQuests.NearestWalkable(Point target, int within) => GridHere().NearestWalkable(target, within);

    int ILegacyActQuests.InputCount => InputCount;

    bool ILegacyActQuests.IsInGame() => reader.IsInGame();

    bool ILegacyActQuests.IsInCharacterSelection() => reader.IsInCharacterSelection();

    Task ILegacyActQuests.SkipEndCinematicAsync(TimeSpan limit, CancellationToken cancellationToken) => Cinematics.SkipEndAsync(limit, cancellationToken: cancellationToken);

    Task<bool> ILegacyActQuests.StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken) => Session.StartFromCharacterSelectionAsync(difficulty, cancellationToken: cancellationToken);

    Task<bool> ILegacyActQuests.NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken) => Session.NewGameOnAsync(difficulty, cancellationToken: cancellationToken);
}
