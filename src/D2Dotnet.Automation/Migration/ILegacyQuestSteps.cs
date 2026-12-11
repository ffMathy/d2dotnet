using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the quest shapes (Quests.QuestActivity, QuestSteps) came at stage
// 53, before the steps a quest takes are reachable from the library as one service: the travel (Navigation.Traveler is
// built round the bot), the walk with its fight on the way, the object and NPC clicks, the pick-up with the quest items it
// keeps, the boss fight, the Horadric Cube, the waypoint taken on arrival and the trail's screenshot. The SampleBot's Bot
// implements it (Bot.Quests.cs, each member the call the old quests made); it goes when the quests of stages 54 to 58 and
// the GameAgent of stage 59 reach these steps through the library.

/// <summary>What the quest shapes still borrow from the SampleBot.</summary>
public interface ILegacyQuestSteps
{
    /// <summary>The town of the act she is in.</summary>
    AreaId Town { get; }

    /// <summary>Her, read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>Her as the memory has it (no safe point), or null when she is not read.</summary>
    MainPlayer? ReadPlayer();

    /// <summary>Every item the game knows of (carried, worn, on the cursor and on the ground; no safe point).</summary>
    IReadOnlyList<Item> ReadItems();

    /// <summary>The objects about her (no safe point).</summary>
    IReadOnlyList<GameObject> ReadObjects();

    /// <summary>The monsters about her (no safe point).</summary>
    IReadOnlyList<Monster> ReadMonsters();

    /// <summary>What the quest log says of <paramref name="quest"/> (none when it says nothing).</summary>
    QuestStatus QuestState(QuestId quest);

    /// <summary>Travels to <paramref name="area"/> (waypoint, warps or walking), fighting on the way.</summary>
    void TravelTo(AreaId area);

    /// <summary>Where the level she is in (or <paramref name="area"/>) places an object of <paramref name="objectClass"/>, or null.</summary>
    Point? PresetPosition(ObjectId objectClass, AreaId? area = null);

    /// <summary>Where the level she is in places <paramref name="monster"/>, or null.</summary>
    Point? PresetMonster(MonsterId monster);

    /// <summary>Walks to <paramref name="target"/>, fighting on the way, until within <paramref name="arriveWithin"/> or <paramref name="until"/> holds.</summary>
    void WalkTo(Point target, int arriveWithin, Func<bool>? until = null);

    /// <summary>Goes to <paramref name="target"/> as a traveller (by teleport past the packs), until within <paramref name="arriveWithin"/> or <paramref name="until"/> holds.</summary>
    void GoTo(Point target, int arriveWithin, Func<bool>? until = null);

    /// <summary>Explores the level she is in, until <paramref name="until"/> holds or it is all seen.</summary>
    void ExploreLevel(Func<bool>? until = null);

    /// <summary>Fights the monsters within <paramref name="range"/> of her.</summary>
    void FightNearby(int range);

    /// <summary>Fights the monster <paramref name="isBoss"/> picks until it is dead; false when it is still alive or never seen.</summary>
    bool FightBoss(Func<Monster, bool> isBoss, string name);

    /// <summary>Clicks the nearest object of <paramref name="objectClass"/> until <paramref name="until"/> holds; false when it never did.</summary>
    bool UseObject(ObjectId objectClass, Func<bool>? until = null);

    /// <summary>Picks up what is worth it (the quest items kept among it) within <paramref name="range"/>.</summary>
    void PickUpNearby(int range);

    /// <summary>True when an item of <paramref name="item"/>'s class is carried, worn or on the cursor.</summary>
    bool HasItem(ItemId item);

    /// <summary>Keeps <paramref name="item"/> as a quest item: picked up wherever it lies, never sold or dropped.</summary>
    void KeepQuestItem(ItemId item);

    /// <summary>Walks up to <paramref name="npc"/> and talks to them, sitting through <paramref name="speech"/> seconds of speech; false when no dialog opened.</summary>
    bool TalkTo(MonsterId npc, int speech);

    /// <summary>Waits up to <paramref name="seconds"/> for her to be in <paramref name="area"/>; false when she is not.</summary>
    bool WaitForArea(AreaId area, int seconds);

    /// <summary>The waypoint where she stands taken (activated), when there is one.</summary>
    void ActivateWaypointHere();

    /// <summary>The items of <paramref name="inputs"/> (from the inventory) transmuted in the Horadric Cube into <paramref name="output"/>, which ends in the inventory.</summary>
    void Transmute(IReadOnlyList<ItemId> inputs, ItemId output);

    /// <summary>A screenshot of the moment for the trail, named <paramref name="moment"/>.</summary>
    void Proof(string moment);
}
