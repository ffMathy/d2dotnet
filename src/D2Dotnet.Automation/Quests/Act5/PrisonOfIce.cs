using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's PrisonOfIceQuest (QuestsAct5.cs) moved verbatim onto QuestActivity: the
// bot's calls became the seams', Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the services' clock with
// the same name, the quest items its QuestItems (bot.QuestItems.UnionWith at the start of Run), the quest log's picture
// ILegacyActQuests.ProofQuestLog.

/// <summary>
/// Prison of Ice: Anya frozen in the Frozen River found (her first word asks for Malah's thawing potion), the potion
/// fetched from Malah, Anya thawed with it, and Malah told: her Scroll of Resistance (read for +10 to every
/// resistance, by the town's routine).
/// </summary>
public sealed class PrisonOfIce : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <summary>The quest through <paramref name="services"/>.</summary>
    public PrisonOfIce(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5PrisonOfIce;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Malah];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.MalahsPotion, ItemId.ScrollOfResistance];

    /// <summary>True once the goal is met and Malah's scroll is no longer carried (read).</summary>
    public override bool IsDone(ActivityContext context) => GoalMet() && !Services.HasItem(ItemId.ScrollOfResistance);

    // (Act3.GoalMet.)
    private bool GoalMet() => Services.QuestState(Quest).IsGoalMet();

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        var clock = Services.Clock;
        if (!GoalMet())
        {
            if (!bot.HasItem(ItemId.MalahsPotion))
            {
                // Anya seen first: until then Malah has no potion to give.
                q.Log("Prison of Ice: to Anya in the Frozen River.");
                await foreach (var mark in GoToAnya(q, cancellationToken: cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                var seen = bot.QuestState(Quest);
                await foreach (var mark in bot.UseObject(ObjectId.FrozenAnya, new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                // (Until the quest log moves on, Anya seen; 3 s, the fixed wait it was, caps it.)
                await clock.UntilAsync(() => bot.QuestState(Quest) != seen, TimeSpan.FromSeconds(3), "PrisonOfIceQuest.Run", cancellationToken).ConfigureAwait(false);
                await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                await foreach (var mark in bot.TalkTo(MonsterId.Malah, new StrongBox<bool>(), 5)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                if (!bot.HasItem(ItemId.MalahsPotion))
                    throw new NavigationStuckException("Malah gave no thawing potion.");
            }

            q.Log("Prison of Ice: Anya thawed with Malah's potion.");
            await foreach (var mark in GoToAnya(q, cancellationToken: cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.UseObject(ObjectId.FrozenAnya, new StrongBox<bool>(), until: () => !bot.HasItem(ItemId.MalahsPotion))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // (Until the goal is met, Anya thawed; 3 s, the fixed wait it was, caps it.)
            await clock.UntilAsync(GoalMet, TimeSpan.FromSeconds(3), "PrisonOfIceQuest.Run", cancellationToken).ConfigureAwait(false);
            bot.Proof(bot.HasItem(ItemId.MalahsPotion) ? "Anya still frozen" : "Anya thawed");
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (!bot.HasItem(ItemId.ScrollOfResistance))
            await bot.Rewards.TalkAsync(MonsterId.Malah, cancellationToken: cancellationToken).ConfigureAwait(false);
        Services.ProofQuestLog($"{Quest} ({q.Status})");
    }

    private async IAsyncEnumerable<RoutineMark> GoToAnya(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = Services;
        await foreach (var mark in bot.Travel(AreaId.FrozenRiver)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        // The map places her as Drehya's wilderness start (object 460), not as Frozen Anya (558): by any of them.
        var anya = bot.PresetPosition(ObjectId.FrozenAnya) ?? bot.PresetPosition(ObjectId.DrehyaWildernessStartPosition)
            ?? bot.PresetMonster(MonsterId.Drehya2) ?? bot.PresetMonster(MonsterId.Drehya)
            ?? throw new NavigationStuckException("The Frozen River places no Anya.");
        q.Log($"Prison of Ice: Anya is placed at {anya}.");
        await foreach (var mark in bot.Walk(anya, arriveWithin: 6, what: "Anya")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in bot.FightNearby(25)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }
}
