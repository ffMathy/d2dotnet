using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the SampleBot's TransmuteWillQuest (QuestsAct3.cs) moved verbatim onto QuestActivity:
// HoradricCube.Transmute is the ITransmuter's (Town.HoradricCube; through the seam until stage 69), Bot.Log the quest's logger.

/// <summary>Khalim's Will: the eye, brain, heart and flail transmuted in the Horadric Cube.</summary>
public sealed class TransmuteKhalimsWill(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3KhalimsWill;

    /// <inheritdoc/>
    public override string Title => "Khalim's Will";

    /// <inheritdoc/>
    protected override int LogLineShown => 5;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => KhalimsWillProgress.WillMade(Services);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Khalim's Will: the four parts into the cube.");
        await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await bot.TransmuteAsync(CubeRecipes.KhalimsWill.Inputs, CubeRecipes.KhalimsWill.Output, cancellationToken: cancellationToken).ConfigureAwait(false);
        q.Log("Khalim's Will is made.");
        bot.Proof("Khalim's Will");
    }
}
