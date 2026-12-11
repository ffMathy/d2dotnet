using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the town portals (Town.TownPortalService) moved at stage 27,
// before the heartbeat's player read and the town (Bot.Player, Bot.Town), the act map's routes (Bot.Act.FindRoute, stage
// 32), the general object click (Bot.UseObject; since stage 33 the ObjectInteractor's, which the bot forwards to, reached
// here as the doors reach it), the click through memory with its recording
// (Bot.Clicks.Interact, ClickTargets, stage 69), the survival check's entry (Bot.DrinkIfNeeded), the cursor and the
// panels (Bot.ClearCursor, ClosePanels), the fights and their reads (Bot.Enemies, FightNearby, GridHere, GroundFire, InFire, MissileHalfWidth,
// stage 34), the movement (Bot.TeleportTo and Aim, stage 28; the step clear of an arrival is IMovement since stage 29) and the diagnostics (Bot.Failure, Proof).
// (The loading screen's wait and the wait for an area went at stage 31: the Navigation.IAreaTransitionWaiter's.) The
// SampleBot's Bot implements it; it goes when the last of these moves.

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
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default);

    /// <summary>Clicks a unit through the game's memory (it walks her there), with the hook in.</summary>
    /// <remarks>(Stage 63: asynchronous, as the targeter's click it forwards to is.)</remarks>
    Task InteractAsync(UnitType type, UnitId id, Point position, CancellationToken cancellationToken = default);

    /// <summary>The survival check: a potion, or out to town or the game, when life or mana call for it.</summary>
    /// <remarks>(Stage 63: asynchronous, as the bot's survival check is since stage 62.)</remarks>
    Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default);

    /// <summary>Puts back an item held on the cursor.</summary>
    Task ClearCursorAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes the open panels (Escape, up to three times).</summary>
    void ClosePanels();

    /// <summary>The living enemies within <paramref name="range"/> of <paramref name="from"/>.</summary>
    IEnumerable<Monster> Enemies(Point from, int range);

    /// <summary>Fights the monsters within <paramref name="range"/>.</summary>
    /// <remarks>(Stage 63: asynchronous, as the clear it forwards to is since stage 62.)</remarks>
    Task FightNearbyAsync(int range, CancellationToken cancellationToken = default);

    /// <summary>The level's walkable grid round her.</summary>
    MapGrid GridHere();

    /// <summary>The burning ground near her.</summary>
    IReadOnlyList<Point> GroundFire();

    /// <summary>True when <paramref name="point"/> is in <paramref name="fire"/>.</summary>
    bool InFire(Point point, IReadOnlyList<Point> fire);

    /// <summary>Half the width of a missile's flight, for a clear line.</summary>
    float MissileHalfWidth { get; }

    /// <summary>Teleports to <paramref name="point"/> (quick: no checks of the landing); true once there.</summary>
    /// <remarks>(Stage 63: asynchronous, as the teleport it forwards to is since stage 61.)</remarks>
    Task<bool> TeleportToAsync(Point point, bool quick, CancellationToken cancellationToken = default);

    /// <summary>Aims the next click or key at <paramref name="target"/>.</summary>
    void Aim(Point player, Point target, int aimHeight);

    /// <summary>Logs a failure with a screenshot of it.</summary>
    void Failure(string message);

    /// <summary>A screenshot of a moment worth proving (the trail's).</summary>
    void Proof(string moment);
}
