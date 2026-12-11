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

    MainPlayer ILegacyQuestSteps.Player() => Player();

    MainPlayer? ILegacyQuestSteps.ReadPlayer() => reader.ReadMainPlayer();

    IReadOnlyList<Item> ILegacyQuestSteps.ReadItems() => reader.ReadInventory().Items;

    IReadOnlyList<GameObject> ILegacyQuestSteps.ReadObjects() => reader.ReadObjects();

    IReadOnlyList<Monster> ILegacyQuestSteps.ReadMonsters() => reader.ReadMonsters();

    QuestStatus ILegacyQuestSteps.QuestState(QuestId quest) => reader.ReadQuests().GetValueOrDefault(quest);

    void ILegacyQuestSteps.TravelTo(AreaId area) => TravelTo(area);

    Point? ILegacyQuestSteps.PresetPosition(ObjectId objectClass, AreaId? area) => PresetPosition(objectClass, area);

    Point? ILegacyQuestSteps.PresetMonster(MonsterId monster) => PresetMonster(monster);

    void ILegacyQuestSteps.WalkTo(Point target, int arriveWithin, Func<bool>? until) =>
        WalkTo(GridHere(), target, arriveWithin, fight: true, until);

    void ILegacyQuestSteps.GoTo(Point target, int arriveWithin, Func<bool>? until) => GoTo(target, arriveWithin, until);

    void ILegacyQuestSteps.ExploreLevel(Func<bool>? until) => ExploreLevel(until);

    void ILegacyQuestSteps.FightNearby(int range) => FightNearby(range);

    bool ILegacyQuestSteps.FightBoss(Func<Monster, bool> isBoss, string name) => D2Dotnet.Automation.World.SyncBridge.Run(() => Bosses.FightAsync(isBoss, name));

    bool ILegacyQuestSteps.UseObject(ObjectId objectClass, Func<bool>? until) => UseObject(objectClass, until);

    void ILegacyQuestSteps.PickUpNearby(int range) => PickUpNearby(range);

    bool ILegacyQuestSteps.HasItem(ItemId item) => HasItem(item);

    void ILegacyQuestSteps.KeepQuestItem(ItemId item) => QuestItems.Add(item);

    bool ILegacyQuestSteps.TalkTo(MonsterId npc, int speech) => TalkTo(npc, speech);

    bool ILegacyQuestSteps.WaitForArea(AreaId area, int seconds) => WaitForArea(area, seconds);

    void ILegacyQuestSteps.ActivateWaypointHere() => ActivateWaypointHere();

    void ILegacyQuestSteps.Transmute(IReadOnlyList<ItemId> inputs, ItemId output) => SyncBridge.Run(() => Cube.TransmuteAsync(inputs, output));

    void ILegacyQuestSteps.Proof(string moment) => Proof(moment);

    string ILegacyEquipment.CharacterName => Player().Name;

    UnitId? ILegacyEquipment.WearInHand(ItemId item) => Act3.WearInHand(this, item);

    void ILegacyEquipment.WearOldWeapon(ItemId instead, UnitId? old) => Act3.WearOldWeapon(this, instead, old);

    GameDatabase ILegacyActQuests.Data => Data;

    Difficulty ILegacyActQuests.Difficulty => Act.Difficulty;

    CharacterProfile ILegacyActQuests.Profile => Profile;

    OpenMenus ILegacyActQuests.ReadMenus() => reader.ReadMenus();

    IReadOnlyList<(int ClassId, Point Position)> ILegacyActQuests.NpcPresets() =>
        Act[Player().Area] is { } here
            ? here.Presets.Where(p => p.Kind == D2Dotnet.Maps.PresetKind.Npc).Select(p => (p.ClassId, here.ToWorld(p.Position))).ToList()
            : [];

    void ILegacyActQuests.WalkWithoutFighting(Point target, int arriveWithin, Func<bool>? until) =>
        WalkTo(GridHere(), target, arriveWithin, fight: false, until);

    bool ILegacyActQuests.UseObjectUnit(ObjectId objectClass, UnitId only, Func<bool>? until) => UseObject(objectClass, until, only);

    void ILegacyActQuests.NewGame() => SyncBridge.Run(() => Session.NewGameAsync());

    bool ILegacyActQuests.HasBeenInAct(ActId act) => HasBeenInAct(act);

    bool ILegacyActQuests.WaitThroughCinematic(AreaId area, int seconds) => WaitThroughCinematic(area, seconds);

    void ILegacyActQuests.SkipArrival() => SyncBridge.Run(() => Cinematics.SkipArrivalAsync());

    bool ILegacyActQuests.ChooseOption(MonsterId npc, Func<bool> done, double settle, int option) => Shop.ChooseOption(this, npc, done, settle, option);

    bool ILegacyActQuests.ChooseOptionByKeys(MonsterId npc, Func<bool> done, double settle, int option) =>
        Shop.ChooseOptionByKeys(this, npc, done, settle, option);

    void ILegacyActQuests.PressKey(int virtualKey) => Input.PressKey(virtualKey);

    void ILegacyActQuests.CloseDialog() => CloseDialog();

    void ILegacyActQuests.Failure(string message) => Failure(message);

    void ILegacyActQuests.ProofQuestLog(string moment) => ProofQuestLog(moment);

    IReadOnlyList<AreaId> ILegacyActQuests.WaypointsOf(ActId act) => WaypointsOf(act);

    bool ILegacyActQuests.HasWaypoint(MainPlayer player, AreaId area) => HasWaypoint(player, area);

    bool ILegacyActQuests.ActivateWaypoint(bool force) => ActivateWaypoint(force);

    bool ILegacyActQuests.Anvil(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits) => RewardsQuest.Anvil(this, quest, giver, what, fits);

    ActId ILegacyActQuests.CurrentAct => Act.Act;

    bool ILegacyActQuests.LevelPlaces(AreaId area, ObjectId objectClass) =>
        Act.Find(area) is { } level
        && level.Presets.Any(p => p.Kind == D2Dotnet.Maps.PresetKind.Object && p.ClassId == (int)objectClass);

    void ILegacyActQuests.Fight(UnitId monster, int seconds) => Fight(monster, seconds);

    bool ILegacyActQuests.OpenPortalHere() => OpenPortalHere();

    bool ILegacyActQuests.ReturnThroughPortal(AreaId area) => ReturnThroughPortal(area);

    void ILegacyActQuests.OpenInventory() => InventoryPanel.Open(this);

    void ILegacyActQuests.ClosePanels() => ClosePanels();

    void ILegacyActQuests.ClearCursor() => ClearCursor();

    bool ILegacyActQuests.ImbuePanelOpen() => ImbueUi.IsOpen();

    void ILegacyActQuests.ImbuePickUp(Item item, string why) => SyncBridge.Run(() => ImbueUi.PickUpAsync(item, why));

    void ILegacyActQuests.ImbueDrop(string why) => SyncBridge.Run(() => ImbueUi.DropAsync(why));

    void ILegacyActQuests.ImbueAccept(string why) => SyncBridge.Run(() => ImbueUi.AcceptAsync(why));

    bool ILegacyActQuests.TopUpMana(int percent) => TopUpMana(percent);

    void ILegacyActQuests.RightClickInInventory(Item item) => Ui.ClickRightPanel(InventoryPanel.CentreOf(item), right: true);

    IReadOnlyList<Point> ILegacyActQuests.PresetPositions(AreaId area, ObjectId objectClass)
    {
        var level = Act[area];
        return level.Presets.Where(p => p.Kind == D2Dotnet.Maps.PresetKind.Object && p.ClassId == (int)objectClass)
            .Select(p => level.ToWorld(p.Position)).ToList();
    }

    void ILegacyActQuests.FightNearby(int range, Func<Monster, bool> worth) => FightNearby(range, worth);

    IReadOnlyList<Monster> ILegacyActQuests.Enemies(Point from, int range) => Enemies(from, range).ToList();

    Point? ILegacyActQuests.NearestWalkable(Point target, int within) => GridHere().NearestWalkable(target, within);

    int ILegacyActQuests.InputCount => InputCount;

    bool ILegacyActQuests.IsInGame() => reader.IsInGame();

    bool ILegacyActQuests.IsInCharacterSelection() => reader.IsInCharacterSelection();

    void ILegacyActQuests.SkipEndCinematic(TimeSpan limit) => SyncBridge.Run(() => Cinematics.SkipEndAsync(limit));

    bool ILegacyActQuests.StartFromCharacterSelection(Difficulty difficulty) => SyncBridge.Run(() => Session.StartFromCharacterSelectionAsync(difficulty));

    bool ILegacyActQuests.NewGameOn(Difficulty difficulty) => SyncBridge.Run(() => Session.NewGameOnAsync(difficulty));
}
