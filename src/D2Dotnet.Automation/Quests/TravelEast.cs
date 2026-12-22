using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// Stage 54 of the architecture's migration: the SampleBot's TravelEastQuest (Quests.cs), moved verbatim onto QuestActivity: the
// bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (the walk with fight: false is
// WalkWithoutFighting, UseObject with only: UseObjectUnit, bot.Cinematics.SkipArrival and Shop.ChooseOption),
// Stuck its library name (NavigationStuckException). Act 1's Warriv east (Quests.Act1's catalogue entry), and Act 2's
// and Act 4's ways on since their stages (55 and 57).

/// <summary>
/// To the next act once its last quest is done: Warriv's "Go East" (in Act 1), and the like further on. Done once the
/// player stands in the next act.
/// </summary>
public sealed class TravelEast : QuestActivity
{
    private readonly QuestId _after;
    private readonly MonsterId _guide;
    private readonly AreaId _nextTown;

    /// <summary>To <paramref name="nextTown"/> with <paramref name="guide"/> once <paramref name="after"/> is done.</summary>
    public TravelEast(QuestServices services, QuestId after, MonsterId guide, AreaId nextTown)
        : base(services)
    {
        (_after, _guide, _nextTown) = (after, guide, nextTown);
    }

    /// <summary>
    /// The guide's menu offers no way on: only a portal beside them leads there, opened in a game where <c>after</c>'s boss
    /// was killed (Tyrael's red portal to Harrogath). With none standing, the quest is taken up again at once.
    /// </summary>
    public bool OnlyByPortal { get; init; }

    /// <inheritdoc/>
    public override string Title => $"To {_nextTown} with {_guide}";

    // The quest whose end it follows.
    /// <inheritdoc/>
    public override QuestId Quest => _after;

    /// <inheritdoc/>
    public override string LogName => $"{_after.Act()}To{_nextTown}";

    /// <inheritdoc/>
    public override bool IsErrand => true;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Services.Data.Levels.Find(_nextTown)?.Act is { } act && Services.HasBeenInAct(act);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        var (guide, nextTown) = (_guide, _nextTown);
        q.Log($"To {nextTown} with {guide}.");
        await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
        // The act's closing cinematic plays once the way is picked (three and a half minutes for Act 1's): skipped with
        // Space every 3 seconds while no menu is open (Space only closes panels in the game; Escape would open its menu).
        async Task<bool> ArrivedAsync(CancellationToken cancellationToken) => bot.ReadPlayer()?.Area == nextTown || Services.ReadMenus().LoadingScreen
                          || await Services.WaitThroughCinematicAsync(nextTown, seconds: 3, cancellationToken: cancellationToken).ConfigureAwait(false);
        // Diablo dead, Tyrael opens a red portal beside them to Harrogath, and their menu offers no way east: through the
        // portal (3.5 minutes of menu tries got nowhere). Any portal but a town portal near the guide.
        // (Units are read only near them: from Jamella's the character saw neither Tyrael nor their portal, judged there was none, and
        // killed Diablo once more for it; run3783, 14:36:41, 21 December 2026. So to where the level places the guide first.)
        if (OnlyByPortal && !bot.ReadMonsters().Any(m => m.Class == guide)
            && bot.NpcPresets().Where(p => p.ClassId == (int)guide).Select(p => (Point?)p.Position).FirstOrDefault() is { } home)
            await Services.Bus.InvokeAsync(new WalkTo(Services.Grid.GridHere(), home, ArriveWithin: 8, Fight: false,
                () => bot.ReadMonsters().FirstOrDefault(m => m.Class == guide) is { } seen && bot.ReadPlayer()?.Position.DistanceTo(seen.Position) <= 12), cancellationToken).ConfigureAwait(false);
        if (bot.ReadMonsters().FirstOrDefault(m => m.Class == guide) is { } npc
            && bot.ReadObjects().FirstOrDefault(o => o.Class != ObjectId.TownPortal && o.Class.ToString().Contains("Portal", StringComparison.Ordinal)
                && o.Position.DistanceTo(npc.Position) < 15) is { } portal)
        {
            q.Log($"{guide}'s {portal.Class} ({(int)portal.Class}) at {portal.Position}: through it to {nextTown}.");
            // Walking onto it takes them through; the walk stops the moment the area changes (inside UseObject's walk the
            // closing cinematic played out all 7.5 minutes, the area already Harrogath, nothing skipping it).
            bool Through() => bot.ReadPlayer()?.Area == nextTown || Services.ReadMenus().LoadingScreen;
            await Services.Bus.InvokeAsync(new WalkTo(Services.Grid.GridHere(), portal.Position, ArriveWithin: 2, Fight: false, Through), cancellationToken).ConfigureAwait(false);
            if (!Through())
                await Services.Bus.InvokeAsync<bool>(new UseObject(portal.Class, Through, portal.Id), cancellationToken).ConfigureAwait(false);
            if (Through())
            {
                // The cinematics play with the area already the next town: Space every 2 s for 14 s skips them (in the
                // game Space only closes panels). (Stage 33: the library's Interaction.Cinematics.)
                await Services.SkipArrivalAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        // (Nothing waited through before the guide is asked: nothing picked, no cinematic plays; that wait was 3 s each time.)
        // (Tyrael's menu never offers Harrogath: 40 s of menu tries every new game before Terror's End was taken up again,
        // run3781 and run3782, 21 December 2026; 3.5 minutes of them in Brakka's first.)
        if (bot.ReadPlayer()?.Area != nextTown && !Services.ReadMenus().LoadingScreen && (OnlyByPortal || !await Services.ChooseOptionAsync(guide, ArrivedAsync, settle: 3, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false)))
        {
            // The guide would not take them: the quest before it is not over in the game's eyes, whatever its log's goal bit
            // says (Meshif after Duriel, with Tyrael and Jerhyn not talked to). Taken up again: its try ends with them.
            Services.Reopened.Add(_after);
            q.Log(OnlyByPortal ? $"No portal by {guide} to {nextTown} in this game: {_after} taken up again first."
                : $"{guide} would not take them to {nextTown}: {_after} taken up again first.");
            throw new NavigationStuckException($"Could not pick {guide}'s way to {nextTown}.");
        }
        await Services.WaitThroughCinematicAsync(nextTown, seconds: 300, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.WaitForAreaAsync(nextTown, seconds: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof($"in {nextTown}");
    }
}
