using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the SampleBot's RescueOnMountArreatQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity: the bot's calls became the seams' (bot.Act[area]'s presets ILegacyActQuests.PresetPositions, the cage's click by
// its unit UseObjectUnit, the quest log's picture ProofQuestLog), Bot.Log the quest's logger, IsDone (Act3.GoalMet)
// QuestActivity's default.

/// <summary>
/// Rescue on Mount Arreat: the fifteen barbarians caged in the Frigid Highlands freed. Each cage (the level places them)
/// is gone to, its guards fought, and it is opened; then Qual-Kehk is told. (Exploring the level killed the guards but
/// opened no cage.)
/// </summary>
public sealed class RescueOnMountArreat : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <summary>The quest through <paramref name="services"/>.</summary>
    public RescueOnMountArreat(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5RescueOnMountArreat;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.QualKehk];

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        await Services.Runner.Scope.PullAsync(bot.Travel(AreaId.FrigidHighlands), cancellationToken).ConfigureAwait(false);
        var cages = Services.PresetPositions(AreaId.FrigidHighlands, ObjectId.CagedWussie).ToList();
        q.Log($"Rescue on Mount Arreat: {cages.Count} cages in the Frigid Highlands.");
        var opened = 0;
        while (cages.Count > 0 && !IsDone(q.Context))
        {
            var here = bot.Player().Position;
            var cage = cages.MinBy(c => here.DistanceTo(c));
            cages.Remove(cage);
            q.Log($"Rescue on Mount Arreat: to the cage at {cage} ({cages.Count} left after it).");
            await Services.Runner.Scope.PullAsync(bot.GoTo(cage, arriveWithin: 8, "a cage of the Barbarians"), cancellationToken).ConfigureAwait(false);
            // Its guards first: a cage opened among them is a fight with her back to the bars.
            await Services.Runner.Scope.PullAsync(bot.FightNearby(20), cancellationToken).ConfigureAwait(false);
            var near = bot.ReadObjects().Where(o => o.Class == ObjectId.CagedWussie && o.IsSelectable && o.Position.DistanceTo(cage) <= 12).ToList();
            foreach (var each in near)
            {
                await Services.Bus.InvokeAsync<bool>(new UseObject(ObjectId.CagedWussie, () => !bot.ReadObjects().Any(o => o.Id == each.Id && o.IsSelectable), each.Id), cancellationToken).ConfigureAwait(false);
                opened++;
            }
            bot.Proof($"cage {opened} opened");
        }

        q.Log($"Rescue on Mount Arreat: {opened} cages opened; to Qual-Kehk.");
        await Services.Runner.Scope.PullAsync(bot.Travel(bot.Town), cancellationToken).ConfigureAwait(false);
        await bot.Rewards.TalkAsync(MonsterId.QualKehk, cancellationToken: cancellationToken).ConfigureAwait(false);
        Services.ProofQuestLog($"{Quest} ({q.Status})");
    }
}
