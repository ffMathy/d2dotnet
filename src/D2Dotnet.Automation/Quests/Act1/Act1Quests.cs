using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;

namespace D2Dotnet.Automation.Quests.Act1;

// Stage 54 of the architecture's migration: Act 1's part of the SampleBot's QuestRunner.Quests (Quests.cs), in its order, without
// what the list puts among them that is not the act's (the gold farming, the Countess runs): the quests, Akara's respec
// after the Den of Evil, the rewards, the waypoints and Warriv's way east. The CompleteAct goal of stage 57 builds on it.

/// <summary>Act 1's quests and errands, in the order the bot does them.</summary>
public static class Act1Quests
{
    /// <summary>
    /// The Den of Evil, Akara's respec, the Burial Grounds, the Search for Cain, the Forgotten Tower, Tools of the Trade,
    /// Andariel, the act's rewards and waypoints, and Warriv's way east, each through <paramref name="services"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, IQuestProgressStore progress, IItemEvaluator items) =>
    [
        new DenOfEvil(services),
        new RespecActivity(services, progress),
        new SistersBurialGrounds(services),
        new SearchForCain(services, progress),
        new ForgottenTower(services),
        new ToolsOfTheTrade(services),
        new SistersToTheSlaughter(services),
        new RewardsActivity(services, items, ActId.Act1),
        new CollectWaypointsActivity(services, ActId.Act1),
        new TravelEast(services, QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein),
    ];
}
