using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the town portals (Town.TownPortalService) moved at stage 27,
// before the heartbeat's player read and the town (Bot.Player, Bot.Town), the act map's routes (Bot.Act.FindRoute, stage
// 32), the general object click (Bot.UseObject, stage 33), the click through memory with its recording
// (Bot.Clicks.Interact, ClickTargets, stage 69), the loading screen and the wait for an area (Bot.WaitWhileLoading,
// WaitForArea, stage 31), the survival check's entry (Bot.DrinkIfNeeded), the cursor and the panels (Bot.ClearCursor,
// ClosePanels), the fights and their reads (Bot.Enemies, FightNearby, GridHere, GroundFire, InFire, MissileHalfWidth,
// stage 34), the movement (Bot.TeleportTo, MoveTo, CanCast, Aim, stage 28) and the diagnostics (Bot.Failure, Proof).
// The SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the town portals still borrow from the SampleBot's bot.</summary>
public interface ILegacyTownPortal
{
    /// <summary>The player read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>The town of the act she is in.</summary>
    AreaId Town { get; }

    /// <summary>
    /// How many levels the act's map takes from <paramref name="from"/> to <paramref name="to"/>, or null when it has no
    /// way between them.
    /// </summary>
    int? RouteLength(AreaId from, AreaId to);

    /// <summary>Uses the nearest object of <paramref name="objectClass"/> (walks to it, clicks it) until <paramref name="until"/>.</summary>
    bool UseObject(ObjectId objectClass, Func<bool> until);

    /// <summary>Clicks a unit through the game's memory (it walks her there), with the hook in.</summary>
    void Interact(UnitType type, UnitId id, Point position);

    /// <summary>Waits while the loading screen is up.</summary>
    void WaitWhileLoading();

    /// <summary>Waits up to <paramref name="seconds"/> for her to stand in <paramref name="area"/>; true once she does.</summary>
    bool WaitForArea(AreaId area, int seconds);

    /// <summary>The survival check: a potion, or out to town or the game, when life or mana call for it.</summary>
    void DrinkIfNeeded(MainPlayer player);

    /// <summary>Puts back an item held on the cursor.</summary>
    void ClearCursor();

    /// <summary>Closes the open panels (Escape, up to three times).</summary>
    void ClosePanels();

    /// <summary>The living enemies within <paramref name="range"/> of <paramref name="from"/>.</summary>
    IEnumerable<Monster> Enemies(Point from, int range);

    /// <summary>Fights the monsters within <paramref name="range"/>.</summary>
    void FightNearby(int range);

    /// <summary>The level's walkable grid round her.</summary>
    MapGrid GridHere();

    /// <summary>The burning ground near her.</summary>
    IReadOnlyList<Point> GroundFire();

    /// <summary>True when <paramref name="point"/> is in <paramref name="fire"/>.</summary>
    bool InFire(Point point, IReadOnlyList<Point> fire);

    /// <summary>Half the width of a missile's flight, for a clear line.</summary>
    float MissileHalfWidth { get; }

    /// <summary>True when she can cast <paramref name="skill"/> now.</summary>
    bool CanCast(MainPlayer player, SkillId skill);

    /// <summary>Teleports to <paramref name="point"/> (quick: no checks of the landing); true once there.</summary>
    bool TeleportTo(Point point, bool quick);

    /// <summary>Walks to <paramref name="point"/>.</summary>
    bool MoveTo(Point point);

    /// <summary>Aims the next click or key at <paramref name="target"/>.</summary>
    void Aim(Point player, Point target, int aimHeight);

    /// <summary>Logs a failure with a screenshot of it.</summary>
    void Failure(string message);

    /// <summary>A screenshot of a moment worth proving (the trail's).</summary>
    void Proof(string moment);
}
