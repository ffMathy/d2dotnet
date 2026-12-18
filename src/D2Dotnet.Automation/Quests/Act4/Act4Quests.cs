using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;

namespace D2Dotnet.Automation.Quests.Act4;

// Stage 57 of the architecture's migration: Act 4's part of the SampleBot's QuestRunner.Quests (Quests.cs), in its order: Izual in
// the Plains of Despair (Tyrael's two skill points), the Hellforge (Mephisto's Soulstone smashed), the seals of the Chaos
// Sanctuary and Diablo, the act's rewards and waypoints, then Tyrael's way to Harrogath. The CompleteAct goal of stage 59
// builds on it.

/// <summary>Act 4's quests and errands, in the order the bot does them.</summary>
public static class Act4Quests
{
    /// <summary>
    /// The Fallen Angel, Hell's Forge, Terror's End, the act's rewards and waypoints, and Tyrael's way east, each through
    /// <paramref name="services"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, IItemEvaluator items) =>
    [
        new TheFallenAngel(services),
        new HellsForge(services),
        new TerrorsEnd(services, new DiabloSealsTactic(services)),
        new RewardsActivity(services, items, ActId.Act4),
        new CollectWaypointsActivity(services, ActId.Act4),
        new TravelEast(services, QuestId.Act4TerrorsEnd, MonsterId.Tyrael2, AreaId.Harrogath),
    ];
}
