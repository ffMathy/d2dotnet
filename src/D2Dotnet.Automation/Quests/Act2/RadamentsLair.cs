
using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of the architecture's migration: Radament's Lair, of the ClearAreaQuest shape, with QuestRunner.Quests' arguments
// (Quests.cs).

/// <summary>Radament's Lair: Radament killed in the sewers' third level, then Atma (a skill point: their Book of Skill read).</summary>
public sealed class RadamentsLair(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act2RadamentsLair, AreaId.SewersLevel3Act2, MonsterId.Atma, MonsterId.Radament)
{
    // Killed again in this run of the bot, and no book lay there: nothing more to be had.
    private bool _noBook;

    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    /// <summary>True once Radament is dead and their Book of Skill read, carried, or not to be had.</summary>
    // (The quest log's reward is granted when the book is read, and in the next game no longer says pending: 230 quest logs of characters that
    // read it all say granted, Ysmira's only completed, run4020, 24 December 2026; one left lying in an old game is dropped by Radament again:
    // almarsguides.com's Radament's Lair. Others say it is not, so a kill that brings none is the last.)
    public override bool IsDone(ActivityContext context) => base.IsDone(context) && (_noBook || !BookLeft);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        if (BookLeft)
            q.Log("Radament is dead, but their Book of Skill was never read: killing them again for it.");
        await base.Steps(q, cancellationToken).ConfigureAwait(false);
        _noBook = BookLeft;
        if (_noBook)
            q.Log("No Book of Skill from Radament this time: left at that.");
    }

    private bool BookLeft => Services.QuestState(Quest) is var state && state.IsGoalMet() && (state & QuestStatus.RewardGranted) == 0
        && !Services.HasItem(ItemId.BookOfSkill);
}
