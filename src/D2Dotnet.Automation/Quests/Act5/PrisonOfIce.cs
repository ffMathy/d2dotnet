using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the SampleBot's PrisonOfIceQuest (QuestsAct5.cs) moved verbatim onto QuestActivity: the
// bot's calls became the seams', Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the services' clock with
// the same name, the quest items its QuestItems (bot.QuestItems.UnionWith at the start of Run), the quest log's picture
// ILegacyActQuests.ProofQuestLog.

/// <summary>
/// Prison of Ice: Anya frozen in the Frozen River found (their first word asks for Malah's thawing potion), the potion
/// fetched from Malah, Anya thawed with it, Malah told: their Scroll of Resistance (read for +10 to every
/// resistance, by the town's routine), and then Anya, who gives a rare item of the character's class.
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
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Malah, MonsterId.Drehya];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.MalahsPotion, ItemId.ScrollOfResistance];

    /// <summary>True once the goal is met and Malah's scroll is no longer carried (read).</summary>
    public override bool IsDone(ActivityContext context) => GoalMet() && !Services.HasItem(ItemId.ScrollOfResistance);

    // (Act3.GoalMet.)
    private bool GoalMet() => Services.QuestState(Quest).IsGoalMet();

    // Who has had an answer from the frozen Anya, and in which difficulty: Malah is asked for the potion first then, should the character have had to leave the game on the way home.
    private (string Name, Difficulty Where)? _answered;

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        var clock = Services.Clock;
        if (!GoalMet())
        {
            var who = (bot.Player().Name, bot.Difficulty);
            if (_answered == who && !bot.HasItem(ItemId.MalahsPotion))
            {
                // (Once: with none given, Anya is asked again.)
                _answered = null;
                await bot.Rewards.TakeFromAsync(MonsterId.Malah, ItemId.MalahsPotion, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            if (!bot.HasItem(ItemId.MalahsPotion))
            {
                // Anya seen first: until then Malah has no potion to give.
                q.Log("Prison of Ice: to Anya in the Frozen River.");
                var seen = bot.QuestState(Quest);
                // (A click Anya answered, the character come up to them, is all of it: the quest log does not move there, and seven characters of seven stood the whole 3 s
                // beside them, the last at run3975 01:46:18, 24 December 2026. Unanswered: until the log moves on, 3 s at most.)
                if (await UseAnya(q, null, cancellationToken).ConfigureAwait(false))
                    _answered = who;
                else
                    await clock.UntilAsync(() => bot.QuestState(Quest) != seen, TimeSpan.FromSeconds(3), "PrisonOfIceQuest.Run", cancellationToken).ConfigureAwait(false);
                await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
                await bot.Rewards.TakeFromAsync(MonsterId.Malah, ItemId.MalahsPotion, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!bot.HasItem(ItemId.MalahsPotion))
                    throw new NavigationStuckException("Malah gave no thawing potion.");
            }

            q.Log("Prison of Ice: Anya thawed with Malah's potion.");
            // (Still frozen: tried again from here, not in town, where neither of them has anything to give yet; 25 s there, run4255 13:20:08-13:20:30, 27 December 2026.)
            if (!await UseAnya(q, () => !bot.HasItem(ItemId.MalahsPotion), cancellationToken).ConfigureAwait(false) && bot.HasItem(ItemId.MalahsPotion))
                throw new NavigationStuckException("Anya is still frozen.");
            // (Until the goal is met, Anya thawed; 3 s, the fixed wait it was, caps it.)
            await clock.UntilAsync(GoalMet, TimeSpan.FromSeconds(3), "PrisonOfIceQuest.Run", cancellationToken).ConfigureAwait(false);
            bot.Proof("Anya thawed");
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
        }

        if (!bot.HasItem(ItemId.ScrollOfResistance))
            await bot.Rewards.TalkAsync(MonsterId.Malah, cancellationToken: cancellationToken).ConfigureAwait(false);
        // (The reward waits until Anya has given theirs too. Every character asked Malah once more for it, two potions dropped for the room,
        // and got nothing: run3975 01:47:06 and run3976 01:47:35, 24 December 2026. The order: Almar's Guides' Prison of Ice.)
        await bot.Rewards.TalkAsync(MonsterId.Drehya, cancellationToken: cancellationToken).ConfigureAwait(false);
        await Services.ProofQuestLogAsync($"{Quest} ({q.Status})", cancellationToken).ConfigureAwait(false);
    }

    // Goes to the frozen Anya and clicks them: those about them led off by a character who can teleport, nobody fought for a click; else fought for.
    // (In Hell Frozenstein and seven yetis stand there, 356 % of a level 76 Sorceress's life foreseen, cold enchanted and immune to it: 27 December 2026.)
    private async Task<bool> UseAnya(QuestContext q, Func<bool>? until, CancellationToken cancellationToken)
    {
        var bot = Services;
        await bot.TravelAsync(AreaId.FrozenRiver, cancellationToken).ConfigureAwait(false);
        // The map places them as Drehya's wilderness start (object 460), not as Frozen Anya (558): by any of them.
        var anya = bot.PresetPosition(ObjectId.FrozenAnya) ?? bot.PresetPosition(ObjectId.DrehyaWildernessStartPosition)
            ?? bot.PresetMonster(MonsterId.Drehya2) ?? bot.PresetMonster(MonsterId.Drehya)
            ?? throw new NavigationStuckException("The Frozen River places no Anya.");
        q.Log($"Prison of Ice: Anya is placed at {anya}.");
        if (await bot.SnatchAsync(ObjectId.FrozenAnya, anya, "ice that holds Anya", until, cancellationToken: cancellationToken).ConfigureAwait(false))
            return true;
        await bot.WalkAsync(anya, arriveWithin: 6, what: "Anya", cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.FightRoundObjectAsync(25, cancellationToken).ConfigureAwait(false);
        // (The fight led the character away, 150 steps from Anya; clicked from where it ended, "No FrozenAnya in sight", the potion was carried home: run4255 13:19:56, 27 December 2026.)
        await bot.WalkAsync(anya, arriveWithin: 6, what: "Anya", cancellationToken: cancellationToken).ConfigureAwait(false);
        return await bot.UseObjectAsync(ObjectId.FrozenAnya, until, cancellationToken).ConfigureAwait(false);
    }
}
