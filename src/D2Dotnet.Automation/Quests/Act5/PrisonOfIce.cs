using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's PrisonOfIceQuest (QuestsAct5.cs) moved verbatim onto QuestActivity: the
// bot's calls the seams', Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the services' clock with
// the same name, the quest items its QuestItems (bot.QuestItems.UnionWith at the start of Run), the quest log's picture
// ILegacyActQuests.ProofQuestLog.

/// <summary>
/// Prison of Ice: Anya frozen in the Frozen River found (her first word asks for Malah's thawing potion), the potion
/// fetched from Malah, Anya thawed with it, and Malah told: her Scroll of Resistance (read for +10 to every
/// resistance, by the town's routine).
/// </summary>
public sealed class PrisonOfIce : QuestActivity
{
    private readonly ILegacyActQuests _acts;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public PrisonOfIce(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5PrisonOfIce;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Malah];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.MalahsPotion, ItemId.ScrollOfResistance];

    /// <summary>True once the goal is met and Malah's scroll is no longer carried (read).</summary>
    public override bool IsDone(ActivityContext context) => GoalMet() && !Services.Bot.HasItem(ItemId.ScrollOfResistance);

    // (Act3.GoalMet.)
    private bool GoalMet() => Services.Bot.QuestState(Quest).IsGoalMet();

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        var clock = Services.Clock;
        if (!GoalMet())
        {
            if (!bot.HasItem(ItemId.MalahsPotion))
            {
                // Anya seen first: until then Malah has no potion to give.
                q.Log("Prison of Ice: to Anya in the Frozen River.");
                await GoToAnyaAsync(q, cancellationToken: cancellationToken).ConfigureAwait(false);
                await bot.UseObjectAsync(ObjectId.FrozenAnya, cancellationToken: cancellationToken).ConfigureAwait(false);
                await clock.DelayAsync(TimeSpan.FromMilliseconds(3000), "PrisonOfIceQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
                await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
                await bot.TalkToAsync(MonsterId.Malah, speech: 5, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!bot.HasItem(ItemId.MalahsPotion))
                    throw new NavigationStuckException("Malah gave no thawing potion.");
            }

            q.Log("Prison of Ice: Anya thawed with Malah's potion.");
            await GoToAnyaAsync(q, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.UseObjectAsync(ObjectId.FrozenAnya, until: () => !bot.HasItem(ItemId.MalahsPotion), cancellationToken: cancellationToken).ConfigureAwait(false);
            await clock.DelayAsync(TimeSpan.FromMilliseconds(3000), "PrisonOfIceQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
            bot.Proof(bot.HasItem(ItemId.MalahsPotion) ? "Anya still frozen" : "Anya thawed");
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!bot.HasItem(ItemId.ScrollOfResistance))
            await bot.TalkToAsync(MonsterId.Malah, speech: 5, cancellationToken: cancellationToken).ConfigureAwait(false);
        _acts.ProofQuestLog($"{Quest} ({q.Status})");
    }

    private async Task GoToAnyaAsync(QuestContext q, CancellationToken cancellationToken)
    {
        var bot = Services.Bot;
        await bot.TravelToAsync(AreaId.FrozenRiver, cancellationToken: cancellationToken).ConfigureAwait(false);
        // The map places her as Drehya's wilderness start (object 460), not as Frozen Anya (558): by any of them.
        var anya = bot.PresetPosition(ObjectId.FrozenAnya) ?? bot.PresetPosition(ObjectId.DrehyaWildernessStartPosition)
            ?? bot.PresetMonster(MonsterId.Drehya2) ?? bot.PresetMonster(MonsterId.Drehya)
            ?? throw new NavigationStuckException("The Frozen River places no Anya.");
        q.Log($"Prison of Ice: Anya is placed at {anya}.");
        await bot.WalkToAsync(anya, arriveWithin: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.FightNearbyAsync(25, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
