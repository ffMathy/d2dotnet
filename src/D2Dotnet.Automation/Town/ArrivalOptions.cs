using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 27 of docs/architecture.md (section 5.8): the numbers of the arrival through a town portal, today's values (the
// SampleBot's Bot.TakePortalBack's ambush rule and Bot.ClearOfPortalArrival, with its table Bot.ActBosses;
// stage 69, step 5: that table deleted, the bot passing these defaults).

/// <summary>
/// The rules of an arrival through a town portal (docs/architecture.md, section 5.8): the ambush on the way back into a
/// hit-and-run level (straight back to town), and the step clear of danger on coming out of the portal.
/// </summary>
public sealed class ArrivalOptions
{
    /// <summary>How near the portal the monsters waiting at it are counted (10).</summary>
    public int AmbushRange { get; init; } = 10;

    /// <summary>So many monsters waiting at the portal are an ambush (5).</summary>
    public int AmbushPackSize { get; init; } = 5;

    /// <summary>
    /// The bosses that are an ambush on their own waiting at the portal (besides any super unique): the act bosses.
    /// </summary>
    public ISet<MonsterId> AmbushBosses { get; init; } = new HashSet<MonsterId>
    {
        MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab,
    };

    /// <summary>
    /// How often the portal's object is read again before going back through it (4): it can lag the arrival.
    /// </summary>
    public int PortalLooks { get; init; } = 4;

    /// <summary>The wait between those reads (250 ms).</summary>
    public TimeSpan PortalLookInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>How near her the portal back is looked for (12).</summary>
    public int PortalReach { get; init; } = 12;

    /// <summary>A unique or super unique within this of the arrival is a boss beside the portal (15).</summary>
    public int BossRange { get; init; } = 15;

    /// <summary>The monsters within this of the arrival are the pack beside the portal (8).</summary>
    public int PackRange { get; init; } = 8;

    /// <summary>So many in the pack call for a step clear (4).</summary>
    public int PackSize { get; init; } = 4;

    /// <summary>The monsters within this of the arrival are kept clear of (30).</summary>
    public int ThreatRange { get; init; } = 30;

    /// <summary>How far from a boss the spot clear is (18).</summary>
    public int BossKeep { get; init; } = 18;

    /// <summary>How far from every other monster the spot clear is (8).</summary>
    public int MonsterKeep { get; init; } = 8;

    /// <summary>How far off the spot clear with a line back to the boss is looked for (24).</summary>
    public int MaxHop { get; init; } = 24;

    /// <summary>How long a way to the spot clear may be (40).</summary>
    public int MaxPath { get; init; } = 40;

    /// <summary>How many steps of the way she walks without Teleport (12).</summary>
    public int WalkSteps { get; init; } = 12;

    /// <summary>
    /// True when <paramref name="waiting"/>, the monsters at the portal on the way back, are an ambush: in a hit-and-run
    /// level, <see cref="AmbushPackSize"/> or more of them, or a super unique or an act boss among them.
    /// </summary>
    public bool IsAmbush(IReadOnlyCollection<Monster> waiting, bool hitAndRun)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        return (waiting.Count >= AmbushPackSize || waiting.Any(m => m.Type is MonsterType.SuperUnique || AmbushBosses.Contains(m.Class)))
            && hitAndRun;
    }

    /// <summary>
    /// True when the arrival needs a step clear: a boss within <see cref="BossRange"/>, or <see cref="PackSize"/> or more
    /// monsters within <see cref="PackRange"/>.
    /// </summary>
    public bool NeedsClearing(int bosses, int pack) => !(bosses == 0 && pack < PackSize);
}
