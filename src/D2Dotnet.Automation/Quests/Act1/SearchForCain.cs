using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act1;

// Stage 54 of the architecture's migration: the SampleBot's SearchForCainQuest (Quests.cs), moved verbatim onto QuestActivity:
// the bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Session.NewGame is NewGame), the static
// BotStores.QuestProgress the QuestProgress given, Bot.Log the quest's logger, BotStopped its library name
// (AutomationStoppedException), Clock.Sleep the services' clock with the same names.

/// <summary>
/// The Search for Cain: the Scroll of Inifuss from the tree in the Dark Wood, Akara reads it (it becomes the Key to the
/// Cairn Stones), the five stones in the Stony Field open a portal to Tristram, and Cain's cage there is opened.
/// </summary>
public sealed class SearchForCain : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 4;

    // (Five: the sixth in the ring, Theta, answers no click, objects.txt's Selectable0 and OperateFn are 0 for it. Touched as well, it
    // was waited on three seconds a round, run3944 19:27:03-19:27:16, 23 December 2026.)
    private static readonly ImmutableArray<ObjectId> Stones =
    [
        ObjectId.CairnStoneAlpha, ObjectId.CairnStoneBeta, ObjectId.CairnStoneGamma,
        ObjectId.CairnStoneDelta, ObjectId.CairnStoneLambda,
    ];

    // (Bot.FightRange: monsters nearer than this are fought.)
    private const int FightRange = 18;

    // A cap on the wait for the red portal after the stones' rounds: it rises six to seven seconds after the last stone's light, when its
    // lightning has struck, and the game gives no sign of that ahead. (Three seconds, and the character left the game six seconds after
    // the last stone lit, the scroll spent, run3944 19:27:13-19:27:19, 23 December 2026.)
    private static readonly TimeSpan PortalRises = TimeSpan.FromSeconds(15);

    // The same when stones stayed dark: it may rise from what the character did not see lit, and is not waited for long.
    private static readonly TimeSpan PortalRisesUnlit = TimeSpan.FromSeconds(3);

    private readonly QuestProgress _progress;

    /// <summary>The quest through <paramref name="services"/>, the stones' opening kept in <paramref name="progress"/>.</summary>
    public SearchForCain(QuestServices services, QuestProgress progress)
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

    // Rakanishu, lightning enchanted, guards the Cairn Stones. The quest once waited for level 13 for them, a forecast; nothing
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
        // (Nor the stones again with their own portal to Tristram standing in town.)
        if (bot.Player().Area != AreaId.Tristram && !await bot.ReturnThroughPortalAsync(AreaId.Tristram, cancellationToken).ConfigureAwait(false))
        {
            // Once the stones opened, the key is gone and the stones open again without it (in any later game). Never opened by
            // what is noted, the scroll comes first: only the key opens them the first time. The stones without either are the last
            // resort, for a character whose tree gives nothing any more (in Nightmare the key was gone after a try the bot took
            // for failed): they opened unnoticed. (The stones came first, and Osmund, at level 5 with no mana, walked into
            // Rakanishu's pack for stones that could not open: 85 to 44 % in 2 s, and out of the game; run3894 08:00:52, 23
            // December 2026. Kessra did it at every try, run3809-3810, 21 December.)
            if (!bot.HasItem(ItemId.ScrollOfInifuss) && !bot.HasItem(ItemId.KeyToTheCairnStones) && !StonesOpened()
                && !await FetchTheScroll(cancellationToken).ConfigureAwait(false))
            {
                Log("The Tree of Inifuss gave nothing in a new game too: the Cairn Stones without the key, perhaps opened before.");
            }
            if (bot.HasItem(ItemId.ScrollOfInifuss))
            {
                Log("Taking the Scroll of Inifuss to Akara.");
                await bot.TravelAsync(AreaId.RogueEncampment, cancellationToken).ConfigureAwait(false);
                await bot.TalkToAsync(MonsterId.Akara, 4, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await OpenThePortal(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await FreeCain(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // False when the tree gives no scroll, in a new game either.
    private async Task<bool> FetchTheScroll(CancellationToken cancellationToken, bool retried = false)
    {
        var bot = Services;
        Log("Fetching the Scroll of Inifuss from the tree in the Dark Wood.");
        await bot.TravelAsync(AreaId.DarkWood, cancellationToken).ConfigureAwait(false);
        var tree = bot.PresetPosition(ObjectId.InifussTree) ?? throw new AutomationStoppedException("The Dark Wood has no Tree of Inifuss.");
        bool Given() => bot.ReadItems().Any(i => i.Class is ItemId.ScrollOfInifuss or ItemId.KeyToTheCairnStones);
        var used1 = await bot.SnatchAsync(ObjectId.InifussTree, tree, "Tree of Inifuss", Given, ItemId.ScrollOfInifuss, cancellationToken).ConfigureAwait(false);
        if (!used1)
        {
            await bot.WalkToGuardedAsync(tree, arriveWithin: 8, "the Tree of Inifuss", cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.FightRoundObjectAsync(FightRange, cancellationToken).ConfigureAwait(false);
            used1 = await bot.UseObjectAsync(ObjectId.InifussTree, until: Given, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!used1)
        {
            // The tree gives its scroll once a game (in Nightmare the scroll was gone after a try at the stones, and the
            // tree gave nothing more in that game): a new game, and the tree again.
            if (retried)
                return false;
            Log("The Tree of Inifuss gave nothing (used in this game): a new game, and the tree again.");
            await Services.Acts.NewGames.NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return await FetchTheScroll(retried: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        // (Read by Akara already, on a trip to town to sell what lay about the tree: a word with Akara for potions, and the scroll was the key to the stones. "Not in the inventory",
        // and the bot stopped with the key in the bag; run4563 02:41:46-02:42:21, 31 December 2026.)
        if (!bot.HasItem(ItemId.KeyToTheCairnStones) && !await bot.PickUpQuestItemAsync(ItemId.ScrollOfInifuss, cancellationToken: cancellationToken).ConfigureAwait(false)
            && !bot.HasItem(ItemId.KeyToTheCairnStones))
            throw new AutomationStoppedException("The Scroll of Inifuss is not in the inventory.");
        return true;
    }

    // The character opened the Cairn Stones once: the quest log's bit 4 says so (set in all nine files noted as the portal stood, and not
    // before the stones, "000C" at 19:26:26 and "001C" at 19:28:07, run3944-3945, 23 December 2026), and what the
    // bot saw itself. (Per difficulty: in Nightmare the stones stayed shut for a key spent in Normal.)
    private bool StonesOpened() => Services.QuestState(Quest).HasFlag(QuestStatus.EnterFirstArea)
        || _progress.CairnStonesOpened(Services.Player().Name, Services.Difficulty);

    private void MarkStonesOpened() =>
        _progress.MarkCairnStonesOpened(Services.Player().Name, Services.Difficulty);

    /// <summary>Goes to Tristram through the Cairn Stones' portal (opening it when it is not open): for Tristram runs.</summary>
    // (The journey and the walk to the stones nested.)
    public async Task EnterTristramAsync(CancellationToken cancellationToken = default)
    {
        if (Services.Player().Area != AreaId.Tristram && !await Services.ReturnThroughPortalAsync(AreaId.Tristram, cancellationToken).ConfigureAwait(false))
        {
            await OpenThePortal(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task OpenThePortal(CancellationToken cancellationToken)
    {
        var bot = Services;
        Log("Opening the portal at the Cairn Stones.");
        await bot.TravelAsync(AreaId.StonyField, cancellationToken).ConfigureAwait(false);
        var stones = bot.PresetPosition(ObjectId.CairnStoneAlpha) ?? throw new AutomationStoppedException("The Stony Field has no Cairn Stones.");
        await bot.WalkToGuardedAsync(stones, arriveWithin: 8, "the Cairn Stones", cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.FightRoundObjectAsync(25, cancellationToken).ConfigureAwait(false); // Rakanishu and their pack guard the stones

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
        var allLit = Stones.All(c => bot.ReadObjects().FirstOrDefault(o => o.Class == c) is { Mode: not 0 });
        // (Noted as they light, not when the portal is seen: the key is spent then, and the tree gives no second scroll. Left before the
        // portal rose, Aldren clicked the tree ten times in one game and again in the next, run3945 19:31, 23 December 2026.)
        if (allLit)
            MarkStonesOpened();
        var risesBy = Services.Clock.Time.GetUtcNow() + (allLit ? PortalRises : PortalRisesUnlit);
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
        await bot.UseObjectAsync(ObjectId.PermanentTownPortal, until: () => bot.ReadPlayer()?.Area == AreaId.Tristram, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!await bot.WaitForAreaAsync(AreaId.Tristram, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new AutomationStoppedException("The portal did not lead to Tristram.");
    }

    // Cain steps out of the cage and leaves for the camp by a portal of their own; a character gone from Tristram before that
    // leaves Cain there, and the camp has no Cain for the rest of that game: nobody to identify items, looked for at every
    // visit. (Thornwyn walked off to the red portal two seconds after the click, run3849 09:02:00, 22 December 2026, and
    // "Could not open DeckardCain5's dialog" at each visit after.) Waited for the unit to come and to be gone, each capped, as
    // nothing else in the game's memory says Cain has left.
    private async Task UntilCainHasLeft(CancellationToken cancellationToken)
    {
        var bot = Services;
        bool Here() => bot.ReadMonsters().Any(m => TownNpcs.DeckardCains.Contains(m.Class));
        var from = bot.Clock.Time.GetUtcNow();
        if (!await FightingUntil(Here, CainStepsOut, "SearchForCain.CainStepsOut", cancellationToken).ConfigureAwait(false))
        {
            Log("Cain was not seen out of the cage: on without waiting.");
            return;
        }

        var left = await FightingUntil(() => !Here(), CainLeaves, "SearchForCain.CainLeaves", cancellationToken).ConfigureAwait(false);
        Log($"Cain {(left ? "left for the camp" : "is still in Tristram")} after {(bot.Clock.Time.GetUtcNow() - from).TotalSeconds:F1} s.");
    }

    // Waited for with what comes at the character fought meanwhile. (Osmund stood still with three champion archers shooting at them,
    // run3900 08:22:39-08:22:42, 23 December 2026.)
    private async Task<bool> FightingUntil(Func<bool> met, TimeSpan atMost, string what, CancellationToken cancellationToken)
    {
        var until = Services.Clock.Time.GetUtcNow() + atMost;
        while (!met())
        {
            if (Services.Clock.Time.GetUtcNow() >= until)
                return false;
            if (Services.Enemies(Services.Player().Position, 15).Count > 0)
                await Services.FightNearbyAsync(15, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!met())
                await Services.Clock.DelayAsync(GameFrames.One, what, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    // Caps only: Cain steps out some four seconds after the click, once the cage has opened (with a cap of three the character was
    // gone just before, run3900 08:22:42), and is gone when a few words and the portal are done.
    private static readonly TimeSpan CainStepsOut = TimeSpan.FromSeconds(10), CainLeaves = TimeSpan.FromSeconds(20);

    private async Task FreeCain(CancellationToken cancellationToken)
    {
        var bot = Services;
        Log("Freeing Cain in Tristram.");
        var cage = bot.PresetPosition(ObjectId.CainGibbet) ?? throw new AutomationStoppedException("Tristram has no cage for Cain.");
        var used2 = await bot.SnatchAsync(ObjectId.CainGibbet, cage, "cage Cain hangs in", Done, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!used2)
        {
            await bot.WalkAsync(cage, arriveWithin: 8, what: "Cain's cage", cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.FightRoundObjectAsync(25, cancellationToken).ConfigureAwait(false);
            used2 = await bot.UseObjectAsync(ObjectId.CainGibbet, until: Done, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!used2)
            Log("Clicked Cain's cage, but the quest log has not moved on yet.");
        await UntilCainHasLeft(cancellationToken).ConfigureAwait(false);
        await bot.TravelAsync(AreaId.RogueEncampment, cancellationToken).ConfigureAwait(false);
    }
}
