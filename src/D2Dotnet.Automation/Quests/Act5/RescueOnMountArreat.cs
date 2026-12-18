using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's RescueOnMountArreatQuest (QuestsAct5.cs) moved verbatim onto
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
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        await foreach (var mark in bot.Travel(AreaId.FrigidHighlands)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        var cages = Services.PresetPositions(AreaId.FrigidHighlands, ObjectId.CagedWussie).ToList();
        q.Log($"Rescue on Mount Arreat: {cages.Count} cages in the Frigid Highlands.");
        var opened = 0;
        while (cages.Count > 0 && !IsDone(q.Context))
        {
            var here = bot.Player().Position;
            var cage = cages.MinBy(c => here.DistanceTo(c));
            cages.Remove(cage);
            q.Log($"Rescue on Mount Arreat: to the cage at {cage} ({cages.Count} left after it).");
            await foreach (var mark in bot.GoTo(cage, arriveWithin: 8, "a cage of the Barbarians")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // Its guards first: a cage opened among them is a fight with her back to the bars.
            await foreach (var mark in bot.FightNearby(20)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            var near = bot.ReadObjects().Where(o => o.Class == ObjectId.CagedWussie && o.IsSelectable && o.Position.DistanceTo(cage) <= 12).ToList();
            foreach (var each in near)
            {
                await Services.UseObjectUnitAsync(ObjectId.CagedWussie, each.Id, until: () => !bot.ReadObjects().Any(o => o.Id == each.Id && o.IsSelectable), cancellationToken: cancellationToken).ConfigureAwait(false);
                opened++;
            }
            bot.Proof($"cage {opened} opened");
        }

        q.Log($"Rescue on Mount Arreat: {opened} cages opened; to Qual-Kehk.");
        await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await bot.Rewards.TalkAsync(MonsterId.QualKehk, cancellationToken: cancellationToken).ConfigureAwait(false);
        Services.ProofQuestLog($"{Quest} ({q.Status})");
    }
}
