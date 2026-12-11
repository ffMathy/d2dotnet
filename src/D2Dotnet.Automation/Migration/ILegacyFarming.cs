using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the farm runs (Farming.GoldFarmRun, BossRun) moved at stage 52
// out of the SampleBot's GoldFarmQuest and CountessRunesQuest, before the steps they take (the travel, the exploration,
// the pick-up, the town visit, a new game, the boss fight) and the settings they change (no potions, the reach of
// chests and pick-ups) are reachable from the library. The SampleBot's Bot implements it; it goes when the last of these
// moves (stages 53 to 69).

/// <summary>What the farm runs still borrow from the SampleBot.</summary>
public interface ILegacyFarming
{
    /// <summary>The difficulty she plays.</summary>
    Difficulty Difficulty { get; }

    /// <summary>The town of the act she is in.</summary>
    AreaId Town { get; }

    /// <summary>Her, read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>Her as the memory has it (no safe point), or null when she is not read.</summary>
    MainPlayer? ReadPlayer();

    /// <summary>Her gold, carried and stashed.</summary>
    int Gold();

    /// <summary>The monsters about her (no safe point).</summary>
    IReadOnlyList<Monster> ReadMonsters();

    /// <summary>True when she has been in <paramref name="act"/> on this difficulty.</summary>
    bool HasBeenInAct(ActId act);

    /// <summary>True when she has an item of <paramref name="item"/>'s class.</summary>
    bool HasItem(ItemId item);

    /// <summary>The runeword her Countess runs are for at <paramref name="difficulty"/> (worth <paramref name="minGain"/>), or null.</summary>
    CountessRunewordPlan? CountessTarget(Difficulty difficulty, double minGain);

    /// <summary>Travels to <paramref name="area"/>, fighting on the way when <paramref name="fight"/>.</summary>
    Task TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken = default);

    /// <summary>Explores the level she is in, until <paramref name="until"/> holds or it is all seen.</summary>
    Task ExploreLevelAsync(Func<bool>? until, CancellationToken cancellationToken = default);

    /// <summary>Picks up what is worth it within <paramref name="range"/>.</summary>
    Task PickUpNearbyAsync(int range, CancellationToken cancellationToken = default);

    /// <summary>Fights the monster <paramref name="isBoss"/> picks until it is dead; false when it is not found.</summary>
    Task<bool> FightBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default);

    /// <summary>The full town visit (the loot sold, repairs, potions).</summary>
    Task VisitTownAsync(CancellationToken cancellationToken = default);

    /// <summary>Out of the game and into a new one (its monsters back).</summary>
    Task NewGameAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gold farming's way on (<paramref name="on"/>) or back to the usual one: no potions bought or drunk, chests within
    /// 30 and pick-ups within 25 (12 and 15 otherwise).
    /// </summary>
    void FarmingMode(bool on);
}
