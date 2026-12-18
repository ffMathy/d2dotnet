using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: Act 5's part of the SampleBot's QuestRunner.Quests (Quests.cs), in its order: Shenk in
// the Bloody Foothills (Larzuk's socket), the barbarians freed in the Frigid Highlands (Qual-Kehk's runes), Anya thawed
// (Malah's Scroll of Resistance), Nihlathak (Anya's personalizing), the Ancients on Arreat Summit, the act's rewards and
// waypoints, and Baal. The CompleteAct goal of stage 59 builds on it; NextDifficulty follows the last act.

/// <summary>Act 5's quests and errands, in the order the bot does them.</summary>
public static class Act5Quests
{
    /// <summary>
    /// The Siege on Harrogath, the Rescue on Mount Arreat, the Prison of Ice, the Betrayal of Harrogath, the Rite of
    /// Passage, the act's rewards and waypoints, and the Eve of Destruction, each through <paramref name="services"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, IItemEvaluator items) =>
    [
        new SiegeOnHarrogath(services),
        new RescueOnMountArreat(services),
        new PrisonOfIce(services),
        new BetrayalOfHarrogath(services),
        new RiteOfPassage(services, new AncientsTactic(services)),
        new RewardsActivity(services, items, ActId.Act5),
        new CollectWaypointsActivity(services, ActId.Act5),
        new EveOfDestruction(services, new BaalWavesTactic(services)),
    ];
}
