using D2Dotnet.Automation.Activities;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the SampleBot's TransmuteWillQuest (QuestsAct3.cs) moved verbatim onto QuestActivity:
// HoradricCube.Transmute is the seam's Transmute (the bot's cube service, Town.HoradricCube), Bot.Log the quest's logger.

/// <summary>Khalim's Will: the eye, brain, heart and flail transmuted in the Horadric Cube.</summary>
public sealed class TransmuteKhalimsWill(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3KhalimsWill;

    /// <inheritdoc/>
    public override string Title => "Khalim's Will";

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => KhalimsWillProgress.WillMade(Services.Bot);

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        q.Log("Khalim's Will: the four parts into the cube.");
        await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.TransmuteAsync(CubeRecipes.KhalimsWill.Inputs, CubeRecipes.KhalimsWill.Output, cancellationToken: cancellationToken).ConfigureAwait(false);
        q.Log("Khalim's Will is made.");
        bot.Proof("Khalim's Will");
    }
}
