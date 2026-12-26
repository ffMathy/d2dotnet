
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of the architecture's migration: Radament's Lair, of the ClearAreaQuest shape, with QuestRunner.Quests' arguments
// (Quests.cs).

/// <summary>Radament's Lair: Radament killed in the sewers' third level, then Atma (a skill point: their Book of Skill read).</summary>
public sealed class RadamentsLair(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act2RadamentsLair, AreaId.SewersLevel3Act2, MonsterId.Atma, MonsterId.Radament)
{
    // The book came, or a second kill brought none: nothing more to be had. Kept across restarts: the game notes the reward some while after the
    // book is read, and one who leaves within the second, as Brakka did for a trip to Normal, never has it noted; the bot started again killed
    // Radament once more, for no book. (Run4147 05:16:22 and run4148 05:29:58, 26 December 2026: the point of the first was there.)
    private bool _settled;

    private bool Settled => _settled |= Services.Acts.Store?.Get<bool?>(Key) == true;

    private StoreKey Key => StoreKey.ForCharacterDifficulty("radament-book-had", Services.Player().Name, Services.Difficulty);

    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    /// <summary>True once Radament is dead and their Book of Skill read, carried, or not to be had.</summary>
    // (The quest log's reward is granted when the book is read, and in the next game no longer says pending: 230 quest logs of characters that
    // read it all say granted, Ysmira's only completed, run4020, 24 December 2026; one left lying in an old game is dropped by Radament again:
    // almarsguides.com's Radament's Lair. Seen so, run4021 19:41:57, 24 December 2026. A kill that brings none all the same is the last.)
    public override bool IsDone(ActivityContext context) => base.IsDone(context) && (!BookLeft || Settled);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var again = BookLeft;
        if (again)
            q.Log("Radament is dead, but their Book of Skill was never read: killing them again for it.");
        await base.Steps(q, cancellationToken).ConfigureAwait(false);
        // (The book came, or a second kill brought none. The quest log says that the reward is granted some while after the book is read: asked
        // right after, it sent the character to look for a third Radament, run4021 19:42:43, 24 December 2026.)
        var came = Services.HasItem(ItemId.BookOfSkill);
        _settled = came || again;
        if (_settled)
            Services.Acts.Store?.Set<bool?>(Key, true);
        if (again && !came)
            q.Log("No Book of Skill from Radament this time: left at that.");
    }

    private bool BookLeft => Services.QuestState(Quest) is var state && state.IsGoalMet() && (state & QuestStatus.RewardGranted) == 0
        && !Services.HasItem(ItemId.BookOfSkill);
}
