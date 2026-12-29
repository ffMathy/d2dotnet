using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act1;

// Stage 54 of the architecture's migration: the SampleBot's ToolsOfTheTradeQuest (Quests.cs) on the quest shapes of stage 53:
// its fetch (to the Barracks, walked up to the Malus's stand within 8, fought round within 25, "at the Malus", clicked
// until the Malus drops, half a second, the pick-up, stopped when it is not carried) is QuestSteps.FetchFrom, which
// does those steps in that order, with a fight within 15 after the click as every fetch had, and the pick-up within 15
// (the bot's default reach, which await PickUpNearbyAsync(cancellationToken: cancellationToken).ConfigureAwait(false) was), and its lines ("<quest>: the HoradricMalus from the Malus in
// Barracks.", "<quest>: got the HoradricMalus."); its stop stays a stop (FailingWith). Charsi is DeliverTo's: to their
// town (the Rogue Encampment, where bot.Town was the act the character stood in) and a talk through 5 seconds of speech.

/// <summary>
/// Tools of the Trade: the Horadric Malus lies on its stand in the Barracks (a click on the stand drops it); Charsi takes
/// it back.
/// </summary>
public sealed class ToolsOfTheTrade(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act1ToolsOfTheTrade;

    // (The Smith, who guards the Malus.)
    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override AreaId? BossLevel => AreaId.Barracks;

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.HoradricMalus];

    /// <inheritdoc/>
    public override bool IsDone(Activities.ActivityContext context) =>
        Services.QuestState(Quest) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var steps = q.Steps.FailingWith(reason => new AutomationStoppedException(reason));
        if (!Services.HasItem(ItemId.HoradricMalus))
        {
            steps.Say("Fetching the Horadric Malus from the Barracks.")
                .Travel(AreaId.Barracks)
                .FetchFrom(ObjectId.Malus, ItemId.HoradricMalus); // the Smith guards it
        }

        steps.Say("Taking the Horadric Malus to Charsi.").DeliverTo(MonsterId.Charsi, speech: 5);
        await steps.RunAsync(cancellationToken).ConfigureAwait(false);
    }
}
