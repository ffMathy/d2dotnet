using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act1;

// Stage 54 of docs/architecture.md: the SampleBot's SearchForCainQuest (Quests.cs), moved verbatim onto QuestActivity:
// the bot's calls are the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Session.NewGame is NewGame), the static
// BotStores.QuestProgress the IQuestProgressStore given, Bot.Log the quest's logger, BotStopped its library name
// (AutomationStoppedException), Clock.Sleep the services' clock with the same names.

/// <summary>
/// The Search for Cain: the Scroll of Inifuss from the tree in the Dark Wood, Akara reads it (it becomes the Key to the
/// Cairn Stones), the five stones in the Stony Field open a portal to Tristram, and Cain's cage there is opened.
/// </summary>
public sealed class SearchForCain : QuestActivity
{
    private static readonly ObjectId[] Stones =
    [
        ObjectId.CairnStoneAlpha, ObjectId.CairnStoneBeta, ObjectId.CairnStoneGamma,
        ObjectId.CairnStoneDelta, ObjectId.CairnStoneLambda, ObjectId.CairnStoneTheta,
    ];

    // (Bot.FightRange: monsters nearer than this are fought.)
    private const int FightRange = 18;

    private readonly ILegacyActQuests _acts;
    private readonly IQuestProgressStore _progress;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>, the stones' opening kept in <paramref name="progress"/>.</summary>
    public SearchForCain(QuestServices services, ILegacyActQuests acts, IQuestProgressStore progress)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(progress);
        (_acts, _progress) = (acts, progress);
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act1TheSearchForCain;

    // "Visit Cain and Akara in the Rogue Encampment": Akara gives the reward.
    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Akara];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.ScrollOfInifuss];

    // Rakanishu, lightning enchanted, guards the Cairn Stones: the bot leaves him alone below Bot.DeadlyBelowLevel. The
    // levelling guides send characters to Tristram from about level 5, so the quest comes as early as that allows.
    /// <inheritdoc/>
    public override int MinimumLevel(ActivityContext context) => MonsterQueries.DeadlyBelowLevel;

    // Done once Cain is free: the quest log moves on to the reward (Cain is then in the camp).
    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Done();

    private bool Done() =>
        Services.Bot.QuestState(Quest) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0);

    private void Log(string line) => QuestSteps.Log(Services.Logger, line);

    /// <inheritdoc/>
    protected override void RunQuest(QuestContext q)
    {
        var bot = Services.Bot;
        Log($"{Quest}: status {bot.QuestState(Quest)} ({(ushort)bot.QuestState(Quest):X4}).");
        if (bot.Player().Area != AreaId.Tristram)
        {
            // Once the stones opened, the key is gone and the stones open again without it (in any later game).
            if (!bot.HasItem(ItemId.ScrollOfInifuss) && !bot.HasItem(ItemId.KeyToTheCairnStones) && !StonesOpened())
            {
                // Neither the scroll nor its key, the stones perhaps opened before unnoticed (in Nightmare the key was
                // gone after a try the bot took for failed, and the tree gave nothing in any later game): the stones
                // first, the tree only when they stay shut.
                try
                {
                    Log("Neither the scroll nor the key: trying the Cairn Stones without them first.");
                    OpenThePortal();
                    FreeCain();
                    return;
                }
                catch (AutomationStoppedException shut)
                {
                    Log($"{shut.Message} The scroll, then.");
                }

                FetchTheScroll();
            }
            if (bot.HasItem(ItemId.ScrollOfInifuss))
            {
                Log("Taking the Scroll of Inifuss to Akara.");
                bot.TravelTo(AreaId.RogueEncampment);
                bot.TalkTo(MonsterId.Akara, speech: 4);
            }

            OpenThePortal();
        }

        FreeCain();
    }

    private void FetchTheScroll(bool retried = false)
    {
        var bot = Services.Bot;
        Log("Fetching the Scroll of Inifuss from the tree in the Dark Wood.");
        bot.TravelTo(AreaId.DarkWood);
        var tree = bot.PresetPosition(ObjectId.InifussTree) ?? throw new AutomationStoppedException("The Dark Wood has no Tree of Inifuss.");
        bot.WalkTo(tree, arriveWithin: 8);
        bot.FightNearby(FightRange);
        if (!bot.UseObject(ObjectId.InifussTree, until: () => bot.ReadItems().Any(i => i.Class == ItemId.ScrollOfInifuss)))
        {
            // The tree gives its scroll once a game (in Nightmare the scroll was gone after a try at the stones, and the
            // tree gave nothing more in that game): a new game, and the tree again.
            if (retried)
                throw new AutomationStoppedException("Could not use the Tree of Inifuss, in a new game too.");
            Log("The Tree of Inifuss gave nothing (used in this game): a new game, and the tree again.");
            _acts.NewGame();
            FetchTheScroll(retried: true);
            return;
        }
        Services.Clock.Sleep(TimeSpan.FromMilliseconds(500), "SearchForCainQuest.FetchTheScroll");
        bot.PickUpNearby(15);
        if (!bot.HasItem(ItemId.ScrollOfInifuss))
            throw new AutomationStoppedException("The Scroll of Inifuss is not in the inventory.");
    }

    // The character opened the Cairn Stones once: a file per character and difficulty, as the quest status bits for it are
    // not known. (Per difficulty: in Nightmare the stones stayed shut for a key the file said was spent in Normal.)
    // (cairn-stones-<character>[-<difficulty>].txt, BotStores.QuestProgress.)
    private bool StonesOpened() => _progress.CairnStonesOpened(Services.Bot.Player().Name, _acts.Difficulty);

    private void MarkStonesOpened() =>
        _progress.MarkCairnStonesOpened(Services.Bot.Player().Name, _acts.Difficulty,
            $"{Services.Bot.QuestState(QuestId.Act1TheSearchForCain)}");

    /// <summary>Goes to Tristram through the Cairn Stones' portal (opening it when it is not open): for Tristram runs.</summary>
    public void EnterTristram()
    {
        if (Services.Bot.Player().Area != AreaId.Tristram)
            OpenThePortal();
    }

    private void OpenThePortal()
    {
        var bot = Services.Bot;
        Log("Opening the portal at the Cairn Stones.");
        bot.TravelTo(AreaId.StonyField);
        var stones = bot.PresetPosition(ObjectId.CairnStoneAlpha) ?? throw new AutomationStoppedException("The Stony Field has no Cairn Stones.");
        bot.WalkTo(stones, arriveWithin: 8);
        bot.FightNearby(25); // Rakanishu and his pack guard the stones

        // Touch every stone, in rounds, until the red portal stands among them.
        for (var round = 0; round < 3 && !bot.ReadObjects().Any(o => o.IsRedPortal); round++)
        {
            // (Only the stones not lit yet: in Nightmare three stayed dark through three rounds of every stone, a lit
            // one touched again perhaps going dark.)
            var modes = Stones.ToDictionary(c => c, c => bot.ReadObjects().FirstOrDefault(o => o.Class == c)?.Mode);
            Log($"Cairn Stones, round {round + 1}: {string.Join(", ", modes.Select(m => $"{m.Key} {m.Value?.ToString() ?? "unseen"}"))}.");
            foreach (var stone in Stones.Where(c => modes[c] is null or 0))
            {
                bot.UseObject(stone, until: () => bot.ReadObjects().FirstOrDefault(o => o.Class == stone) is { Mode: not 0 });
                Services.Clock.Sleep(TimeSpan.FromMilliseconds(300), "SearchForCainQuest.OpenThePortal");
            }

            Services.Clock.Sleep(TimeSpan.FromMilliseconds(1500), "SearchForCainQuest.OpenThePortal");
        }

        if (!bot.ReadObjects().Any(o => o.IsRedPortal))
        {
            Log($"Cairn Stones at the end: {string.Join(", ", Stones.Select(c => $"{c} {bot.ReadObjects().FirstOrDefault(o => o.Class == c)?.Mode.ToString() ?? "unseen"}"))}; "
                + $"the scroll {(bot.HasItem(ItemId.ScrollOfInifuss) ? "carried" : "not carried")}, the key {(bot.HasItem(ItemId.KeyToTheCairnStones) ? "carried" : "not carried")}.");
            throw new AutomationStoppedException("Touched the Cairn Stones, but no portal opened.");
        }
        MarkStonesOpened();
        Log("Entering the portal to Tristram.");
        bot.UseObject(ObjectId.PermanentTownPortal, until: () => bot.ReadPlayer()?.Area == AreaId.Tristram);
        if (!bot.WaitForArea(AreaId.Tristram, seconds: 10))
            throw new AutomationStoppedException("The portal did not lead to Tristram.");
    }

    private void FreeCain()
    {
        var bot = Services.Bot;
        Log("Freeing Cain in Tristram.");
        var cage = bot.PresetPosition(ObjectId.CainGibbet) ?? throw new AutomationStoppedException("Tristram has no cage for Cain.");
        bot.WalkTo(cage, arriveWithin: 8);
        bot.FightNearby(25);
        if (!bot.UseObject(ObjectId.CainGibbet, until: Done))
            Log("Clicked Cain's cage, but the quest log has not moved on yet.");
        bot.TravelTo(AreaId.RogueEncampment);
    }
}
