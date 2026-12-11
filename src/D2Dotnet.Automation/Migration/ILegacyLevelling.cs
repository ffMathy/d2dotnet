using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the levelling (Activities.LevellingActivity, LevellingAreaSelector)
// and the level wanted (Goals.EscalatingLevelPolicy) moved at stage 52 out of the SampleBot's QuestRunner, before the
// world they read (the act she is in, her waypoints, the quest list's checks) and the steps they take (the travel, the
// exploration, the Cairn Stones' portal into Tristram, a new game, the points spent) are reachable from the library.
// The SampleBot's QuestRunner implements it; it goes when the last of these moves (stages 53 to 69).

/// <summary>What the levelling still borrows from the SampleBot.</summary>
public interface ILegacyLevelling
{
    /// <summary>The act she is in, with its maps (its difficulty, its levels and routes).</summary>
    GeneratedAct Act { get; }

    /// <summary>The town of the act she is in.</summary>
    AreaId Town { get; }

    /// <summary>Her, read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>Her as the memory has it (no safe point), or null when she is not read.</summary>
    MainPlayer? ReadPlayer();

    /// <summary>The monsters about her (no safe point).</summary>
    IReadOnlyList<Monster> ReadMonsters();

    /// <summary>True when <paramref name="player"/> has the waypoint of <paramref name="area"/>.</summary>
    bool HasWaypoint(MainPlayer player, AreaId area);

    /// <summary>True when she has been in <paramref name="act"/> on this difficulty.</summary>
    bool HasBeenInAct(ActId act);

    /// <summary>
    /// The quest list's own check that <paramref name="quest"/> is done (the Search for Cain, the Tainted Sun, Baal's), as
    /// the levelling asked it.
    /// </summary>
    bool QuestDone(QuestId quest);

    /// <summary>True when the retreat keeps away from <paramref name="area"/> for now.</summary>
    bool IsAvoided(AreaId area);

    /// <summary>Travels to <paramref name="area"/>, fighting on the way when <paramref name="fight"/>.</summary>
    Task TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken = default);

    /// <summary>Into Tristram, through the Cairn Stones' portal (not on foot).</summary>
    Task EnterTristramAsync(CancellationToken cancellationToken = default);

    /// <summary>Explores the level she is in, until <paramref name="until"/> holds or it is all seen.</summary>
    Task ExploreLevelAsync(Func<bool>? until, CancellationToken cancellationToken = default);

    /// <summary>To town by portal for <paramref name="reason"/>.</summary>
    Task RetreatAsync(string reason, CancellationToken cancellationToken = default);

    /// <summary>The portal she left by forgotten (it leads back to the danger).</summary>
    void ForgetPortal();

    /// <summary>Out of the game and into a new one (its monsters back).</summary>
    Task NewGameAsync(CancellationToken cancellationToken = default);

    /// <summary>Her stat and skill points spent.</summary>
    Task SpendPointsAsync(CancellationToken cancellationToken = default);
}
