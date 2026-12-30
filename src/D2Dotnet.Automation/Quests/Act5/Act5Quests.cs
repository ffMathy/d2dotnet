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
    /// The Siege on Harrogath, the act's rewards, the Rescue on Mount Arreat, the Prison of Ice, the Betrayal of Harrogath, the Rite of
    /// Passage, the act's waypoints, and the Eve of Destruction, each through <paramref name="services"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, IItemEvaluator items) =>
    [
        new SiegeOnHarrogath(services),
        // (Whenever something is there for one: Larzuk's sockets and Anya's name are what the character and the mercenary fight the rest of the act with. A Battle Sword for the
        // character's Spirit, its runes at hand, lay in the stash for an hour while they were driven out on the way to Anya; run4518 14:57:50-run4522 15:52:19, 30 December 2026.
        // A Bill for the mercenary's Insight, 8 of the bag's 40 cells, waited for the Ancients' death through a hunt for the gold to fight them with, in which nothing was picked
        // up for want of room; run4269 18:14:29-18:22:38, 27 December 2026.)
        new RewardsActivity(services, items, ActId.Act5),
        new RescueOnMountArreat(services),
        new PrisonOfIce(services),
        new BetrayalOfHarrogath(services),
        new RiteOfPassage(services, new AncientsTactic(services)),
        new CollectWaypointsActivity(services, ActId.Act5),
        new EveOfDestruction(services, new BaalWavesTactic(services)),
    ];
}
