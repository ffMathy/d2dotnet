using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;

// Stage 53 of docs/architecture.md: the library's quest shapes (Quests.QuestActivity, QuestSteps) and the quest weapon worn
// for a moment (Items.EquipmentService and its WieldScope) take their steps through these seams, each member the call the
// old quests made (fighting on the way, as they all walked), until those steps move (stages 54 to 69).
internal sealed partial class Bot : ILegacyQuestSteps, ILegacyEquipment
{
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

    bool ILegacyQuestSteps.FightBoss(Func<Monster, bool> isBoss, string name) => Bosses.Fight(isBoss, name);

    bool ILegacyQuestSteps.UseObject(ObjectId objectClass, Func<bool>? until) => UseObject(objectClass, until);

    void ILegacyQuestSteps.PickUpNearby(int range) => PickUpNearby(range);

    bool ILegacyQuestSteps.HasItem(ItemId item) => HasItem(item);

    void ILegacyQuestSteps.KeepQuestItem(ItemId item) => QuestItems.Add(item);

    bool ILegacyQuestSteps.TalkTo(MonsterId npc, int speech) => TalkTo(npc, speech);

    bool ILegacyQuestSteps.WaitForArea(AreaId area, int seconds) => WaitForArea(area, seconds);

    void ILegacyQuestSteps.ActivateWaypointHere() => ActivateWaypointHere();

    void ILegacyQuestSteps.Transmute(IReadOnlyList<ItemId> inputs, ItemId output) => Cube.Transmute(inputs, output);

    void ILegacyQuestSteps.Proof(string moment) => Proof(moment);

    string ILegacyEquipment.CharacterName => Player().Name;

    UnitId? ILegacyEquipment.WearInHand(ItemId item) => Act3.WearInHand(this, item);

    void ILegacyEquipment.WearOldWeapon(ItemId instead, UnitId? old) => Act3.WearOldWeapon(this, instead, old);
}
