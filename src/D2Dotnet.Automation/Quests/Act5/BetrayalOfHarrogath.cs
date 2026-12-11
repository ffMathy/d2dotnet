using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's BetrayalOfHarrogathQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity: the bot's calls the ILegacyQuestSteps seam's (Boss.Fight its FightBoss, the walk's fight on the way its
// WalkTo's), Bot.Log the quest's logger, Stuck a NavigationStuckException, IsDone (Act3.GoalMet) QuestActivity's default.

/// <summary>
/// Betrayal of Harrogath: Nihlathak in the Halls of Vaught (through Anya's red portal in town to his temple), killed,
/// and Anya told (she personalizes an item).
/// </summary>
public sealed class BetrayalOfHarrogath(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5BetrayalOfHarrogath;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Drehya];

    /// <inheritdoc/>
    protected override void RunQuest(QuestContext q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        q.Log("Betrayal of Harrogath: to Nihlathak in the Halls of Vaught.");
        var here = bot.ReadPlayer()?.Area;
        if (here is not (AreaId.NihlathaksTemple or AreaId.HallsOfAnguish or AreaId.HallsOfPain or AreaId.HallsOfVaught))
        {
            // No way on foot from Harrogath: the red portal to his temple, which Anya opens by her once she is told
            // in town (the travel stopped with "No route from Harrogath to HallsOfVaught").
            bot.TravelTo(bot.Town);
            bot.TalkTo(MonsterId.Drehya, speech: 6);
            if (!bot.ReadObjects().Any(o => o.IsRedPortal))
                throw new NavigationStuckException("Anya opened no red portal to Nihlathak's Temple.");
            q.Log("Betrayal of Harrogath: through Anya's red portal to Nihlathak's Temple.");
            if (!bot.UseObject(ObjectId.PermanentTownPortal, until: () => bot.ReadPlayer()?.Area == AreaId.NihlathaksTemple))
                throw new NavigationStuckException("The red portal did not take her to Nihlathak's Temple.");
        }

        bot.TravelTo(AreaId.HallsOfVaught);
        if (bot.PresetPosition(ObjectId.NihlathakWildernessStartPositionName) is { } spot)
            bot.WalkTo(spot, arriveWithin: 20,
                until: () => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak));
        else
            bot.ExploreLevel(until: () => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak));
        if (bot.FightBoss(m => m.IsEnemy && m.Class == MonsterId.Nihlathak, "Nihlathak"))
        {
            q.Log("Nihlathak killed.");
            bot.Proof("Nihlathak killed");
        }

        bot.PickUpNearby(30);
        if (!IsDone(q.Context))
        {
            bot.TravelTo(bot.Town);
            bot.TalkTo(MonsterId.Drehya, speech: 6);
        }

        q.Log(IsDone(q.Context) ? $"{Quest}: the goal is met." : $"{Quest}: the quest log has not moved on.");
    }
}
