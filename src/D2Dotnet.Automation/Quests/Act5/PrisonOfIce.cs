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
    protected override void RunQuest(QuestContext q)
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
                GoToAnya(q);
                bot.UseObject(ObjectId.FrozenAnya);
                clock.Sleep(TimeSpan.FromMilliseconds(3000), "PrisonOfIceQuest.Run");
                bot.TravelTo(bot.Town);
                bot.TalkTo(MonsterId.Malah, speech: 5);
                if (!bot.HasItem(ItemId.MalahsPotion))
                    throw new NavigationStuckException("Malah gave no thawing potion.");
            }

            q.Log("Prison of Ice: Anya thawed with Malah's potion.");
            GoToAnya(q);
            bot.UseObject(ObjectId.FrozenAnya, until: () => !bot.HasItem(ItemId.MalahsPotion));
            clock.Sleep(TimeSpan.FromMilliseconds(3000), "PrisonOfIceQuest.Run");
            bot.Proof(bot.HasItem(ItemId.MalahsPotion) ? "Anya still frozen" : "Anya thawed");
            bot.TravelTo(bot.Town);
        }

        if (!bot.HasItem(ItemId.ScrollOfResistance))
            bot.TalkTo(MonsterId.Malah, speech: 5);
        _acts.ProofQuestLog($"{Quest} ({q.Status})");
    }

    private void GoToAnya(QuestContext q)
    {
        var bot = Services.Bot;
        bot.TravelTo(AreaId.FrozenRiver);
        // The map places her as Drehya's wilderness start (object 460), not as Frozen Anya (558): by any of them.
        var anya = bot.PresetPosition(ObjectId.FrozenAnya) ?? bot.PresetPosition(ObjectId.DrehyaWildernessStartPosition)
            ?? bot.PresetMonster(MonsterId.Drehya2) ?? bot.PresetMonster(MonsterId.Drehya)
            ?? throw new NavigationStuckException("The Frozen River places no Anya.");
        q.Log($"Prison of Ice: Anya is placed at {anya}.");
        bot.WalkTo(anya, arriveWithin: 6);
        bot.FightNearby(25);
    }
}
