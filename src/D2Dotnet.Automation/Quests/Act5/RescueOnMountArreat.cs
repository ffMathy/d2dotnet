using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's RescueOnMountArreatQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity: the bot's calls the seams' (bot.Act[area]'s presets ILegacyActQuests.PresetPositions, the cage's click by
// its unit UseObjectUnit, the quest log's picture ProofQuestLog), Bot.Log the quest's logger, IsDone (Act3.GoalMet)
// QuestActivity's default.

/// <summary>
/// Rescue on Mount Arreat: the fifteen barbarians caged in the Frigid Highlands freed. Each cage (the level places them)
/// is gone to, its guards fought, and it is opened; then Qual-Kehk is told. (Exploring the level killed the guards but
/// opened no cage.)
/// </summary>
public sealed class RescueOnMountArreat : QuestActivity
{
    private readonly ILegacyActQuests _acts;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public RescueOnMountArreat(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5RescueOnMountArreat;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.QualKehk];

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        await bot.TravelToAsync(AreaId.FrigidHighlands, cancellationToken: cancellationToken).ConfigureAwait(false);
        var cages = _acts.PresetPositions(AreaId.FrigidHighlands, ObjectId.CagedWussie).ToList();
        q.Log($"Rescue on Mount Arreat: {cages.Count} cages in the Frigid Highlands.");
        var opened = 0;
        while (cages.Count > 0 && !IsDone(q.Context))
        {
            var here = bot.Player().Position;
            var cage = cages.MinBy(c => here.DistanceTo(c));
            cages.Remove(cage);
            q.Log($"Rescue on Mount Arreat: to the cage at {cage} ({cages.Count} left after it).");
            await bot.GoToAsync(cage, arriveWithin: 8, cancellationToken: cancellationToken).ConfigureAwait(false);
            // Its guards first: a cage opened among them is a fight with her back to the bars.
            await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
            var near = bot.ReadObjects().Where(o => o.Class == ObjectId.CagedWussie && o.IsSelectable && o.Position.DistanceTo(cage) <= 12).ToList();
            foreach (var each in near)
            {
                await _acts.UseObjectUnitAsync(ObjectId.CagedWussie, each.Id, until: () => !bot.ReadObjects().Any(o => o.Id == each.Id && o.IsSelectable), cancellationToken: cancellationToken).ConfigureAwait(false);
                opened++;
            }
            bot.Proof($"cage {opened} opened");
        }

        q.Log($"Rescue on Mount Arreat: {opened} cages opened; to Qual-Kehk.");
        await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.TalkToAsync(MonsterId.QualKehk, speech: 5, cancellationToken: cancellationToken).ConfigureAwait(false);
        _acts.ProofQuestLog($"{Quest} ({q.Status})");
    }
}
