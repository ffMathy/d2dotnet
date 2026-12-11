using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the movement (Movement.TeleportPlanner, TeleportMobility,
// WalkMobility and Movement) moved at stage 28, before the heartbeat's player read (Bot.Player), the mana rule of the
// casts (Bot.CanCast, the profile's at stage 44), the skill keys bound again (Bot.SkillKeyFailed), the aim through the
// window (Bot.Aim and GameWindow.ToScreen, the Windows project's), the first move logged after an arrival
// (Bot.NoteFirstMove), the survival check's entry (Bot.DrinkIfNeeded), the level's grid and the fights' reads (Bot.GridHere,
// Enemies, stage 34), the stall's diagnostics (Bot.StallFlags and StallInput, which read the hook's call counts and the
// window), the panels (Bot.ClosePanels) and the walk along a path (Bot.WalkTo, the Walker of stage 30). The SampleBot's
// Bot implements it; it goes when the last of these moves.

/// <summary>What the movement still borrows from the SampleBot's bot.</summary>
public interface ILegacyMovement
{
    /// <summary>The player read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>
    /// True when she has <paramref name="skill"/> and the mana for it (Teleport also keeping the mana for the fight's casts,
    /// unless <paramref name="fleeing"/>).
    /// </summary>
    bool CanCast(MainPlayer player, SkillId skill, bool fleeing);

    /// <summary>A skill key did not select its skill: the game's hotkeys are read again and bound anew (at most every 10 s).</summary>
    Task SkillKeyFailedAsync(SkillId skill, CancellationToken cancellationToken = default);

    /// <summary>Aims the next click or key at <paramref name="target"/> (closer when off screen), and returns where that is on screen.</summary>
    (int X, int Y) Aim(Point player, Point target, int aimHeight);

    /// <summary>Where <paramref name="target"/> is on screen with her at <paramref name="player"/>, on screen or not.</summary>
    (int X, int Y) ToScreen(Point player, Point target);

    /// <summary>Logs the time from arriving in an area to her first move there, once an area.</summary>
    void NoteFirstMove(AreaId area, string how);

    /// <summary>The survival check: a potion, or out to town or the game, when life or mana call for it.</summary>
    /// <remarks>(Stage 63: asynchronous, as the bot's survival check is since stage 62.)</remarks>
    Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default);

    /// <summary>The level's walkable grid round her (the game's own collision laid over it).</summary>
    MapGrid GridHere();

    /// <summary>The living enemies within <paramref name="range"/> of <paramref name="from"/>.</summary>
    IEnumerable<Monster> Enemies(Point from, int range);

    /// <summary>Notes that she was hit on the way (life down, an enemy close): the walk fights back after this step.</summary>
    void NoteHitWhileWalking();

    /// <summary>The game's collision flags (hex) from one subtile to another, a subtile at a time.</summary>
    string StallFlags(Point from, Point to);

    /// <summary>
    /// Takes the game's reads of the cursor and keys now (the hook's counts); the function returned tells, at a stall,
    /// what the game made of the input since (the reads, the hover, a peek at a unit near her, the move key, the window).
    /// </summary>
    Func<MainPlayer, string> WatchInput();

    /// <summary>Closes the open panels (Escape, up to three times).</summary>
    void ClosePanels();

    /// <summary>Walks to <paramref name="target"/> along the level's paths, to within <paramref name="arriveWithin"/>.</summary>
    /// <remarks>(Stage 61: asynchronous, as the Walker's walk it forwards to is.)</remarks>
    Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, CancellationToken cancellationToken = default);
}
