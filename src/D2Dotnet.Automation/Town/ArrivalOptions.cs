using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 27 of the architecture's migration (.claude/rules/roles-and-registration.md): the numbers of the arrival through a town portal, today's values (the
// SampleBot's Bot.TakePortalBack's ambush rule and Bot.ClearOfPortalArrival, with its table Bot.ActBosses;
// stage 69, step 5: that table deleted, the bot passing these defaults).

/// <summary>
/// The rules of an arrival through a town portal (.claude/rules/roles-and-registration.md): the step clear of danger on
/// coming out of the portal (never back through it: their own portal closes as the character comes back by it).
/// </summary>
public sealed class ArrivalOptions
{
    /// <summary>
    /// The bosses beside the portal whatever their type reads (besides any unique or super unique): the act bosses.
    /// </summary>
    public ISet<MonsterId> AmbushBosses { get; init; } = new HashSet<MonsterId>
    {
        MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab,
    };

    /// <summary>A unique or super unique within this of the arrival is a boss beside the portal (15).</summary>
    public int BossRange { get; init; } = 15;

    /// <summary>The monsters within this of the arrival are the pack beside the portal (8).</summary>
    public int PackRange { get; init; } = 8;

    /// <summary>So many in the pack call for a step clear (4).</summary>
    public int PackSize { get; init; } = 4;

    /// <summary>
    /// The share of their life from which a pack round their portal closes it, all of it at them at once
    /// (<see cref="World.ThreatReport.MetAtOnce"/>): a quarter, from where a pack is a danger. Harder than the fight with them
    /// is judged: back through it the character stands among them before the character can choose from where. (14 December 2026, 23:16:49: 23 Albino
    /// Roaches said to take 16 % one after the other took 57 %.)
    /// </summary>
    public double PortalClosedFrom { get; init; } = 0.25;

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

    /// <summary>How many steps of the way the character walks without Teleport (12).</summary>
    public int WalkSteps { get; init; } = 12;

    /// <summary>
    /// True when the arrival needs a step clear: a boss within <see cref="BossRange"/>, or <see cref="PackSize"/> or more
    /// monsters within <see cref="PackRange"/>.
    /// </summary>
    public bool NeedsClearing(int bosses, int pack) => !(bosses == 0 && pack < PackSize);
}
