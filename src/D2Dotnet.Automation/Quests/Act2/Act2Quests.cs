using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of the architecture's migration: Act 2's part of the SampleBot's QuestRunner.Quests (Quests.cs), in its order: Radament,
// the three pieces of the Horadric Staff and the staff, the Summoner (and with them the Canyon of the Magi), the true tomb
// and Duriel, the act's rewards and waypoints, then by boat to Act 3. The CompleteAct goal of stage 57 builds on it.

/// <summary>Act 2's quests and errands, in the order the bot does them.</summary>
public static class Act2Quests
{
    /// <summary>
    /// Radament, the Horadric Cube, the Staff of Kings, the Tainted Sun, the Horadric Staff, the Summoner, the Seven Tombs,
    /// the act's rewards and waypoints, and Meshif's way east, each through <paramref name="services"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, IItemEvaluator items) =>
    [
        new RadamentsLair(services),
        new FetchHoradricCube(services),
        new FetchStaffOfKings(services),
        new TaintedSun(services),
        new HoradricStaff(services),
        new TheSummoner(services),
        new SevenTombs(services),
        new RewardsActivity(services, items, ActId.Act2),
        new CollectWaypointsActivity(services, ActId.Act2),
        new TravelEast(services, QuestId.Act2TheSevenTombs, MonsterId.Meshif, AreaId.KurastDocks),
    ];
}
