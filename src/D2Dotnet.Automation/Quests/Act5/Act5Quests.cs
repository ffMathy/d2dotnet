using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: Act 5's part of the SampleBot's QuestRunner.Quests (Quests.cs), in its order: Shenk in
// the Bloody Foothills (Larzuk's socket), the barbarians freed in the Frigid Highlands (Qual-Kehk's runes), Anya thawed
// (Malah's Scroll of Resistance), Nihlathak (Anya's personalizing), the Ancients on Arreat Summit, the act's rewards and
// waypoints, and Baal. The CompleteAct goal of stage 59 builds on it; NextDifficulty follows the last act.

/// <summary>Act 5's quests and errands, in the order the bot does them.</summary>
public static class Act5Quests
{
    /// <summary>
    /// The Siege on Harrogath, the Rescue on Mount Arreat, the Prison of Ice, the Betrayal of Harrogath, the Rite of
    /// Passage, the act's rewards and waypoints, and the Eve of Destruction, each through <paramref name="services"/> and
    /// <paramref name="acts"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, ILegacyActQuests acts, IItemEvaluator items) =>
    [
        new SiegeOnHarrogath(services, acts),
        new RescueOnMountArreat(services, acts),
        new PrisonOfIce(services, acts),
        new BetrayalOfHarrogath(services),
        new RiteOfPassage(services, new AncientsTactic(services, acts)),
        new RewardsActivity(services, acts, items, ActId.Act5),
        new CollectWaypointsActivity(services, acts, ActId.Act5),
        new EveOfDestruction(services, new BaalWavesTactic(services, acts)),
    ];
}
