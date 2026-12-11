using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// Stage 54 of docs/architecture.md: the SampleBot's TravelEastQuest (Quests.cs), moved verbatim onto QuestActivity: the
// bot's calls are the ILegacyQuestSteps and ILegacyActQuests seams' (the walk with fight: false is
// WalkWithoutFighting, UseObject with only: UseObjectUnit, bot.Cinematics.SkipArrival and Shop.ChooseOption the seam's),
// Stuck its library name (NavigationStuckException). Act 1's Warriv east (Quests.Act1's catalogue entry), and Act 2's
// and Act 4's ways on through the SampleBot's forwarder until their stages.

/// <summary>
/// To the next act once its last quest is done: Warriv's "Go East" (in Act 1), and the like further on. Done once the
/// player stands in the next act.
/// </summary>
public sealed class TravelEast : QuestActivity
{
    private readonly ILegacyActQuests _acts;
    private readonly QuestId _after;
    private readonly MonsterId _guide;
    private readonly AreaId _nextTown;

    /// <summary>To <paramref name="nextTown"/> with <paramref name="guide"/> once <paramref name="after"/> is done.</summary>
    public TravelEast(QuestServices services, ILegacyActQuests acts, QuestId after, MonsterId guide, AreaId nextTown)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        (_acts, _after, _guide, _nextTown) = (acts, after, guide, nextTown);
    }

    /// <inheritdoc/>
    public override string Title => $"To {_nextTown} with {_guide}";

    // Logged and counted as the quest whose end it follows.
    /// <inheritdoc/>
    public override QuestId Quest => _after;

    // (The way on does not wait for the guide's level: QuestRunner's LegacyQuestActivity left it out, stage 52.)
    /// <inheritdoc/>
    public override bool WaitsForGuideLevel => false;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => _acts.Data.Levels.Find(_nextTown)?.Act is { } act && _acts.HasBeenInAct(act);

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        var (guide, nextTown) = (_guide, _nextTown);
        q.Log($"To {nextTown} with {guide}.");
        await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
        // The act's closing cinematic plays once the way is picked (three and a half minutes for Act 1's): skipped with
        // Space every 3 seconds while no menu is open (Space only closes panels in the game; Escape would open its menu).
        async Task<bool> ArrivedAsync(CancellationToken cancellationToken) => bot.ReadPlayer()?.Area == nextTown || _acts.ReadMenus().LoadingScreen
                          || await _acts.WaitThroughCinematicAsync(nextTown, seconds: 3, cancellationToken: cancellationToken).ConfigureAwait(false);
        // Diablo dead, Tyrael opens a red portal beside him to Harrogath, and his menu offers no way east: through the
        // portal (3.5 minutes of menu tries got nowhere). Any portal but a town portal near the guide.
        if (bot.ReadMonsters().FirstOrDefault(m => m.Class == guide) is { } npc
            && bot.ReadObjects().FirstOrDefault(o => o.Class != ObjectId.TownPortal && o.Class.ToString().Contains("Portal", StringComparison.Ordinal)
                && o.Position.DistanceTo(npc.Position) < 15) is { } portal)
        {
            q.Log($"{guide}'s {portal.Class} ({(int)portal.Class}) at {portal.Position}: through it to {nextTown}.");
            // Walking onto it takes her through; the walk stops the moment the area changes (inside UseObject's walk the
            // closing cinematic played out all 7.5 minutes, the area already Harrogath, nothing skipping it).
            bool Through() => bot.ReadPlayer()?.Area == nextTown || _acts.ReadMenus().LoadingScreen;
            await _acts.WalkWithoutFightingAsync(portal.Position, arriveWithin: 2, until: Through, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!Through())
                await _acts.UseObjectUnitAsync(portal.Class, portal.Id, until: Through, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (Through())
            {
                // The cinematics play with the area already the next town: Space every 2 s for 14 s skips them (in the
                // game Space only closes panels). (Stage 33: the library's Interaction.Cinematics.)
                await _acts.SkipArrivalAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        if (bot.ReadPlayer()?.Area != nextTown && !await ArrivedAsync(cancellationToken).ConfigureAwait(false) && !await _acts.ChooseOptionAsync(guide, ArrivedAsync, settle: 3, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException($"Could not pick {guide}'s way to {nextTown}.");
        await _acts.WaitThroughCinematicAsync(nextTown, seconds: 300, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.WaitForAreaAsync(nextTown, seconds: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof($"in {nextTown}");
    }
}
