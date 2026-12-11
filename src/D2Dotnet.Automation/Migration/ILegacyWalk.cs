using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the walk (Navigation.Walker, WalkSession and the interjections)
// moved at stage 30, before what it calls on the way: the panel's naming of a spot (Bot.Describe, which reads the act's
// map), the cursor emptied (Bot.ClearCursor), the rooms passed while exploring (Bot._passed, the LevelExplorer of stage
// 31), the teleport's rule for travelling (Bot.TeleportTravel, which reads the retreat) and the travel flag
// (Bot._travelling, MoveContext's at stage 32), the fight's reads and the fight itself (Bot.Oncoming, IsImmune, GivenUp,
// Hopeless, GivesExperience, FightNearby, MonsterToFight and the class's Meteor, stages 34 to 36), the pick-up, the
// chests and shrines and the belt (Bot.PickUpNearby, UseNearbyObjects and RefillBeltWhenQuiet, stage 33), the doors
// (Bot.OpenDoorInWay, the stuck doors and the door being opened, DoorService at stage 31) and the screenshot of a stall.
// The SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the walk still borrows from the SampleBot's bot.</summary>
public interface ILegacyWalk
{
    /// <summary>What is at a spot, by name, as a player says it (an NPC, an object, the way to a level); for the panel.</summary>
    string Describe(Point at);

    /// <summary>Puts down whatever is on the cursor.</summary>
    void ClearCursor();

    /// <summary>Notes where she stands, for the rooms passed while exploring a level (nothing when she is not exploring).</summary>
    void NotePassing();

    /// <summary>True when she travels by teleport now: Teleport and the mana for it, not retreating, not in a town.</summary>
    bool TeleportTravel(MainPlayer me);

    /// <summary>True while she travels (only monsters worth their experience are fought on the way).</summary>
    bool Travelling { get; }

    /// <summary>How far monsters coming at her along the way are fought from, in subtiles.</summary>
    int OncomingRange { get; }

    /// <summary>How near monsters are fought, in subtiles.</summary>
    int FightRange { get; }

    /// <summary>The monsters ahead of her on the way to <paramref name="target"/> that are coming at her.</summary>
    IReadOnlyList<Monster> Oncoming(Point me, Point target, IReadOnlyList<Point>? path);

    /// <summary>True when none of her skills hurts <paramref name="monster"/>.</summary>
    bool IsImmune(MainPlayer player, Monster monster);

    /// <summary>True when the fight gave up on the monster for now.</summary>
    bool GivenUp(UnitId id);

    /// <summary>True when the monster is beyond her for now.</summary>
    bool Hopeless(MainPlayer player, Monster monster);

    /// <summary>True when the monster is worth its experience to her.</summary>
    bool GivesExperience(MainPlayer player, Monster monster);

    /// <summary>Fights the monsters within <paramref name="range"/> (those <paramref name="worth"/> picks, when given).</summary>
    void FightNearby(int range, Func<Monster, bool>? worth = null);

    /// <summary>A monster she would fight now (what ends a walk step early).</summary>
    bool MonsterToFight();

    /// <summary>A Meteor at <paramref name="at"/>, when her class has one; false when none was cast.</summary>
    bool MeteorAt(MainPlayer player, Point at);

    /// <summary>Picks up what is worth it nearby.</summary>
    void PickUpNearby();

    /// <summary>Opens the chests and uses the shrines nearby (the shrines alone with <paramref name="shrinesOnly"/>).</summary>
    void UseNearbyObjects(bool shrinesOnly);

    /// <summary>Refills the belt from the inventory when no monster is near.</summary>
    void RefillBeltWhenQuiet();

    /// <summary>True when the door at <paramref name="at"/> in <paramref name="area"/> would not open (a wall from now on).</summary>
    bool IsStuckDoor(AreaId area, Point at);

    /// <summary>Opens a closed door on the next stretch of <paramref name="path"/>; throws Stuck when it does not open.</summary>
    void OpenDoorInWay(IReadOnlyList<Point> path);

    /// <summary>True while a door is being opened (the walk up to it must not open it again).</summary>
    bool OpeningDoor { get; }

    /// <summary>Opens <paramref name="door"/>, which blocks her (the walk up to it opens no door).</summary>
    void OpenBlockingDoor(GameObject door);

    /// <summary>A screenshot of what went wrong, named <paramref name="why"/>.</summary>
    void Screenshot(string why);
}
