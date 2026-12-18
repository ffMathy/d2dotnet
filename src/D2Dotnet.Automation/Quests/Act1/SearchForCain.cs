using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act1;

// Stage 54 of the architecture's migration: the SampleBot's SearchForCainQuest (Quests.cs), moved verbatim onto QuestActivity:
// the bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Session.NewGame is NewGame), the static
// BotStores.QuestProgress the IQuestProgressStore given, Bot.Log the quest's logger, BotStopped its library name
// (AutomationStoppedException), Clock.Sleep the services' clock with the same names.

/// <summary>
/// The Search for Cain: the Scroll of Inifuss from the tree in the Dark Wood, Akara reads it (it becomes the Key to the
/// Cairn Stones), the five stones in the Stony Field open a portal to Tristram, and Cain's cage there is opened.
/// </summary>
public sealed class SearchForCain : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 4;

    private static readonly ImmutableArray<ObjectId> Stones =
    [
        ObjectId.CairnStoneAlpha, ObjectId.CairnStoneBeta, ObjectId.CairnStoneGamma,
        ObjectId.CairnStoneDelta, ObjectId.CairnStoneLambda, ObjectId.CairnStoneTheta,
    ];

    // (Bot.FightRange: monsters nearer than this are fought.)
    private const int FightRange = 18;

    // A cap on the wait for the red portal after the stones' rounds: it rises as the last stone's light ends, and the game
    // gives no sign of that ahead (1.5 s a round was waited before, and was enough).
    private static readonly TimeSpan PortalRises = TimeSpan.FromSeconds(3);

    private readonly IQuestProgressStore _progress;

    /// <summary>The quest through <paramref name="services"/>, the stones' opening kept in <paramref name="progress"/>.</summary>
    public SearchForCain(QuestServices services, IQuestProgressStore progress)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(progress);
        _progress = progress;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act1TheSearchForCain;

    // "Visit Cain and Akara in the Rogue Encampment": Akara gives the reward.
    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Akara];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.ScrollOfInifuss];

    // Rakanishu, lightning enchanted, guards the Cairn Stones. The quest once waited for level 13 for him, a forecast; nothing
    // foreseen holds a quest back any more (the user, 17 December 2026), so it comes when the quest's own level allows.
    /// <inheritdoc/>
    public override int MinimumLevel(ActivityContext context) => base.MinimumLevel(context);

    // Done once Cain is free: the quest log moves on to the reward (Cain is then in the camp).
    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Done();

    private bool Done() =>
        Services.QuestState(Quest) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0);

    private void Log(string line) => QuestSteps.Log(Services.Logger, line);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        var bot = Services;
        Log($"{Quest}: status {bot.QuestState(Quest)} ({(ushort)bot.QuestState(Quest):X4}).");
        if (bot.Player().Area != AreaId.Tristram)
        {
            // Once the stones opened, the key is gone and the stones open again without it (in any later game).
            if (!bot.HasItem(ItemId.ScrollOfInifuss) && !bot.HasItem(ItemId.KeyToTheCairnStones) && !StonesOpened())
            {
                // Neither the scroll nor its key, the stones perhaps opened before unnoticed (in Nightmare the key was
                // gone after a try the bot took for failed, and the tree gave nothing in any later game): the stones
                // first, the tree only when they stay shut.
                Log("Neither the scroll nor the key: trying the Cairn Stones without them first.");
                var shut = new StrongBox<AutomationStoppedException?>();
                Routine stonesFirst = Routines.Do("", ct => OpenThePortal(ct));
                await Services.Runner.Scope.PullAsync(stonesFirst.Then(Routines.Do("", ct => FreeCain(ct))).Catching<AutomationStoppedException>(shut), cancellationToken).ConfigureAwait(false);
                if (shut.Value is null)
                    return;
                Log($"{shut.Value.Message} The scroll, then.");

                await FetchTheScroll(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            if (bot.HasItem(ItemId.ScrollOfInifuss))
            {
                Log("Taking the Scroll of Inifuss to Akara.");
                await Services.Runner.Scope.PullAsync(bot.Travel(AreaId.RogueEncampment), cancellationToken).ConfigureAwait(false);
                await Services.Runner.Scope.PullAsync(bot.TalkTo(MonsterId.Akara, new StrongBox<bool>(), 4), cancellationToken).ConfigureAwait(false);
            }

            await OpenThePortal(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await FreeCain(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task FetchTheScroll(CancellationToken cancellationToken, bool retried = false)
    {
        var bot = Services;
        Log("Fetching the Scroll of Inifuss from the tree in the Dark Wood.");
        await Services.Runner.Scope.PullAsync(bot.Travel(AreaId.DarkWood), cancellationToken).ConfigureAwait(false);
        var tree = bot.PresetPosition(ObjectId.InifussTree) ?? throw new AutomationStoppedException("The Dark Wood has no Tree of Inifuss.");
        await Services.Runner.Scope.PullAsync(bot.WalkToGuarded(tree, arriveWithin: 8, "the Tree of Inifuss"), cancellationToken).ConfigureAwait(false);
        await Services.Runner.Scope.PullAsync(bot.FightNearby(FightRange), cancellationToken).ConfigureAwait(false);
        var used1 = new StrongBox<bool>();
        await Services.Runner.Scope.PullAsync(bot.UseObject(ObjectId.InifussTree, used1, until: () => bot.ReadItems().Any(i => i.Class == ItemId.ScrollOfInifuss)), cancellationToken).ConfigureAwait(false);
        if (!used1.Value)
        {
            // The tree gives its scroll once a game (in Nightmare the scroll was gone after a try at the stones, and the
            // tree gave nothing more in that game): a new game, and the tree again.
            if (retried)
                throw new AutomationStoppedException("Could not use the Tree of Inifuss, in a new game too.");
            Log("The Tree of Inifuss gave nothing (used in this game): a new game, and the tree again.");
            await Services.Runner.Scope.PullAsync(Session.NewGames.Of(Services.Acts.NewGames), cancellationToken).ConfigureAwait(false);
            await FetchTheScroll(retried: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }
        // (The scroll falls from the tree: picked up once it lies.)
        await bot.UntilLandedAsync(cancellationToken).ConfigureAwait(false);
        await Services.Runner.Scope.PullAsync(bot.PickUp(15), cancellationToken).ConfigureAwait(false);
        if (!bot.HasItem(ItemId.ScrollOfInifuss))
            throw new AutomationStoppedException("The Scroll of Inifuss is not in the inventory.");
    }

    // The character opened the Cairn Stones once: a file per character and difficulty, as the quest status bits for it are
    // not known. (Per difficulty: in Nightmare the stones stayed shut for a key the file said was spent in Normal.)
    // (cairn-stones-<character>[-<difficulty>].txt, BotStores.QuestProgress.)
    private bool StonesOpened() => _progress.CairnStonesOpened(Services.Player().Name, Services.Difficulty);

    private void MarkStonesOpened() =>
        _progress.MarkCairnStonesOpened(Services.Player().Name, Services.Difficulty,
            $"{Services.QuestState(QuestId.Act1TheSearchForCain)}");

    /// <summary>Goes to Tristram through the Cairn Stones' portal (opening it when it is not open): for Tristram runs.</summary>
    public Task EnterTristramAsync(CancellationToken cancellationToken = default) => Services.Runner.RunAsync(Routines.Do("", EnterTristram), cancellationToken: cancellationToken);

    // (The way into Tristram as a routine: the journey and the walk to the stones nested.)
    private async Task EnterTristram(CancellationToken cancellationToken)
    {
        if (Services.Player().Area != AreaId.Tristram)
        {
            await OpenThePortal(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task OpenThePortal(CancellationToken cancellationToken)
    {
        var bot = Services;
        Log("Opening the portal at the Cairn Stones.");
        await Services.Runner.Scope.PullAsync(bot.Travel(AreaId.StonyField), cancellationToken).ConfigureAwait(false);
        var stones = bot.PresetPosition(ObjectId.CairnStoneAlpha) ?? throw new AutomationStoppedException("The Stony Field has no Cairn Stones.");
        await Services.Runner.Scope.PullAsync(bot.WalkToGuarded(stones, arriveWithin: 8, "the Cairn Stones"), cancellationToken).ConfigureAwait(false);
        await bot.Bus.InvokeAsync(new Combat.ClearAround(25), cancellationToken).ConfigureAwait(false); // Rakanishu and his pack guard the stones

        // Touch every stone, in rounds, until the red portal stands among them. The stones light one by one in the order on
        // the Scroll of Inifuss, and one touched out of its turn does nothing, with no reset (diablo.fandom.com/wiki/
        // Search_for_Cain; gamerant.com/diablo-2-resurrected-activate-cairn-stones): each dark stone is touched once a
        // round, and the rounds go on while one lights. (Each was clicked ten times, and three rounds were gone through
        // when none would light: with the key 2 minutes for five stones, run2942 19:29-19:31; without it, the stones shut,
        // 4 minutes of clicks that lit nothing before the scroll was fetched, run2933 17:36-17:40 and run2942 19:23-19:27.)
        var lit = true;
        for (var round = 0; round < Stones.Length && lit && !bot.ReadObjects().Any(o => o.IsRedPortal); round++)
        {
            // (Only the stones not lit yet: in Nightmare three stayed dark through three rounds of every stone, a lit
            // one touched again perhaps going dark.)
            var modes = Stones.ToDictionary(c => c, c => bot.ReadObjects().FirstOrDefault(o => o.Class == c)?.Mode);
            Log($"Cairn Stones, round {round + 1}: {string.Join(", ", modes.Select(m => $"{m.Key} {m.Value?.ToString() ?? "unseen"}"))}.");
            lit = false;
            foreach (var stone in Stones.Where(c => modes[c] is null or 0))
            {
                if (bot.ReadObjects().Any(o => o.IsRedPortal))
                    break;
                lit |= await bot.Bus.InvokeAsync<bool>(new TouchObject(stone, () => bot.ReadObjects().FirstOrDefault(o => o.Class == stone) is { Mode: not 0 }), cancellationToken).ConfigureAwait(false);
            }
        }

        // The portal rises after the last stone lights: waited for, not a time. (Capped: when it never rises the stones
        // stayed dark, and the lines below say so.)
        var risesBy = Services.Clock.Time.GetUtcNow() + PortalRises;
        while (!bot.ReadObjects().Any(o => o.IsRedPortal) && Services.Clock.Time.GetUtcNow() < risesBy)
            await Services.Clock.DelayAsync(TimeSpan.FromMilliseconds(25), "SearchForCainQuest.OpenThePortal", cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!bot.ReadObjects().Any(o => o.IsRedPortal))
        {
            Log($"Cairn Stones at the end: {string.Join(", ", Stones.Select(c => $"{c} {bot.ReadObjects().FirstOrDefault(o => o.Class == c)?.Mode.ToString() ?? "unseen"}"))}; "
                + $"the scroll {(bot.HasItem(ItemId.ScrollOfInifuss) ? "carried" : "not carried")}, the key {(bot.HasItem(ItemId.KeyToTheCairnStones) ? "carried" : "not carried")}.");
            throw new AutomationStoppedException("Touched the Cairn Stones, but no portal opened.");
        }
        MarkStonesOpened();
        Log("Entering the portal to Tristram.");
        await Services.Runner.Scope.PullAsync(bot.UseObject(ObjectId.PermanentTownPortal, new StrongBox<bool>(), until: () => bot.ReadPlayer()?.Area == AreaId.Tristram), cancellationToken).ConfigureAwait(false);
        if (!await bot.WaitForAreaAsync(AreaId.Tristram, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new AutomationStoppedException("The portal did not lead to Tristram.");
    }

    private async Task FreeCain(CancellationToken cancellationToken)
    {
        var bot = Services;
        Log("Freeing Cain in Tristram.");
        var cage = bot.PresetPosition(ObjectId.CainGibbet) ?? throw new AutomationStoppedException("Tristram has no cage for Cain.");
        await Services.Runner.Scope.PullAsync(bot.Walk(cage, arriveWithin: 8, what: "Cain's cage"), cancellationToken).ConfigureAwait(false);
        await Services.Runner.Scope.PullAsync(bot.FightNearby(25), cancellationToken).ConfigureAwait(false);
        var used2 = new StrongBox<bool>();
        await Services.Runner.Scope.PullAsync(bot.UseObject(ObjectId.CainGibbet, used2, until: Done), cancellationToken).ConfigureAwait(false);
        if (!used2.Value)
            Log("Clicked Cain's cage, but the quest log has not moved on yet.");
        await Services.Runner.Scope.PullAsync(bot.Travel(AreaId.RogueEncampment), cancellationToken).ConfigureAwait(false);
    }
}
