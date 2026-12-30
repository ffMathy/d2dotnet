namespace D2Dotnet.Automation.Quests.Act4;

/// <summary>
/// What is done of the Chaos Sanctuary in this game: the seals open and the seal bosses dead, so that a trip to town in
/// between is gone on from, not begun anew. Forgotten with the game.
/// </summary>
public sealed class ChaosSanctuaryProgress
{
    /// <summary>The seals the character opened.</summary>
    public ISet<ObjectId> Open { get; } = new HashSet<ObjectId>();

    /// <summary>The seal bosses killed (superuniques.txt's rows).</summary>
    public ISet<int> Dead { get; } = new HashSet<int>();

    /// <summary>The seal bosses a fight ended with still alive.</summary>
    public ISet<int> Alive { get; } = new HashSet<int>();

    /// <summary>Where the seal bosses a fight ended with still alive were last seen.</summary>
    public IDictionary<int, Point> Seen { get; } = new Dictionary<int, Point>();

    /// <summary>How much life, in percent, the seal bosses a fight ended with still alive had left at the last look.</summary>
    public IDictionary<int, int> LifeLeft { get; } = new Dictionary<int, int>();

    /// <summary>When a hurt seal boss, still alive, was last seen (null: none was).</summary>
    public DateTime? HurtSeenAt { get; set; }

    /// <summary>How long after it was last seen a hurt boss is gone back to in time: the way back out takes the rest of the five minutes its life is kept.</summary>
    // (The Grand Vizier of Chaos, its level left for 295, 298 and 321 s, kept the life it had lost; for 430 s it went from 55 % to 99 %, for 542 s from 2 % to 93 %,
    // in the same game; run4049 to run4060, 25 December 2026. Nothing in the game's tables tells it.)
    public static readonly TimeSpan LifeKeptFor = TimeSpan.FromMinutes(4);

    /// <summary>Whether a seal boss waits hurt at <paramref name="now"/>, the life it lost not yet given back.</summary>
    /// <param name="now">The time, UTC.</param>
    public bool HurtBossWaits(DateTime now) => UnderWay && Alive.Any(b => !Dead.Contains(b)) && HurtSeenAt is { } seen && now - seen < LifeKeptFor;

    // What they had left when the trips for them were last counted anew.
    internal Dictionary<int, int> LifeCounted { get; } = [];

    // Those met in this game whose modifiers make them immune to all the character casts.
    internal HashSet<int> Immune { get; } = [];

    // Those of them the blasts of the dead hurt: no mercenary is fetched for one.
    internal HashSet<int> HurtByTheDead { get; } = [];

    // How often the way elsewhere was left for one of them.
    internal Dictionary<int, int> Meetings { get; } = [];

    /// <summary>Whether Diablo was killed in this game.</summary>
    public bool DiabloDead { get; set; }

    /// <summary>True while the way to Diablo is begun and Diablo not dead: a seal is open, and shut again with the next game.</summary>
    public bool UnderWay => Open.Count > 0 && !DiabloDead;

    /// <summary>Whether the character has been in Harrogath on this difficulty (null: not known, taken for yes).</summary>
    public Func<bool>? HarrogathReached { get; init; }

    /// <summary>
    /// True while leaving the game would lose something done in it: the way to Diablo begun (<see cref="UnderWay"/>), or Diablo dead
    /// and Tyrael's portal to Harrogath, which stands in no other game, not yet taken.
    /// </summary>
    // (Off to Normal's shops a minute after Diablo's death: Diablo to kill once more for the portal; run4069 07:22:45, 25 December 2026.)
    public bool KeepsGame => UnderWay || (DiabloDead && HarrogathReached?.Invoke() == false);

    /// <summary>How many times the character went to town for their mercenary.</summary>
    public int MercenaryTrips { get; set; }

    /// <summary>The seal bosses gone straight back to after a trip to town from their fight, and how often.</summary>
    public IDictionary<int, int> Returns { get; } = new Dictionary<int, int>();

    /// <summary>How many times the character went to town to be healed before a seal.</summary>
    public int HealingTrips { get; set; }

    /// <summary>A new game: the Sanctuary is shut again.</summary>
    public void ForgetGame()
    {
        Open.Clear();
        Dead.Clear();
        Alive.Clear();
        Seen.Clear();
        LifeLeft.Clear();
        HurtSeenAt = null;
        LifeCounted.Clear();
        Immune.Clear();
        HurtByTheDead.Clear();
        Meetings.Clear();
        Returns.Clear();
        DiabloDead = false;
        MercenaryTrips = 0;
        HealingTrips = 0;
    }
}
