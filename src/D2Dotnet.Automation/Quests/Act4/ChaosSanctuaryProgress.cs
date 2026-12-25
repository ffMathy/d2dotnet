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

    // What they had left when the trips for them were last counted anew.
    internal Dictionary<int, int> LifeCounted { get; } = [];

    // Those met in this game whose modifiers make them immune to all the character casts.
    internal HashSet<int> Immune { get; } = [];

    /// <summary>Whether Diablo was killed in this game.</summary>
    public bool DiabloDead { get; set; }

    /// <summary>True while the way to Diablo is begun and Diablo not dead: a seal is open, and shut again with the next game.</summary>
    public bool UnderWay => Open.Count > 0 && !DiabloDead;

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
        LifeCounted.Clear();
        Immune.Clear();
        Returns.Clear();
        DiabloDead = false;
        MercenaryTrips = 0;
        HealingTrips = 0;
    }
}
