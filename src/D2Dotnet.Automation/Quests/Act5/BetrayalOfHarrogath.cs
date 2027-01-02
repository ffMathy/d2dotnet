using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the SampleBot's BetrayalOfHarrogathQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity: the bot's calls became the ILegacyQuestSteps seam's (Boss.Fight its FightBoss, the walk's fight on the way its
// WalkTo's), Bot.Log the quest's logger, Stuck a NavigationStuckException, IsDone (Act3.GoalMet) QuestActivity's default.

/// <summary>
/// Betrayal of Harrogath: Nihlathak in the Halls of Vaught (through Anya's red portal in town to their temple), killed,
/// and Anya told (the character personalizes an item).
/// </summary>
public sealed class BetrayalOfHarrogath(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5BetrayalOfHarrogath;

    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override AreaId? BossLevel => AreaId.HallsOfVaught;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Drehya];

    /// <summary>Not yet while Anya is still frozen: the red portal to Nihlathak is theirs to open. The waypoint of the Halls of Pain is a way without them.</summary>
    // (The Prison of Ice left for a higher level, Harrogath was searched for Anya for 50 s at each try, five speeches of theirs waited for; run4520 15:36:25-15:38:25, 30 December 2026.)
    public override Activities.Readiness Readiness(Activities.ActivityContext context) =>
        !Services.QuestState(QuestId.Act5PrisonOfIce).IsGoalMet() && !(Services.ReadPlayer() is { } me && Services.HasWaypoint(me, AreaId.HallsOfPain))
            ? Activities.Readiness.NotYet("Anya, who opens the way to Nihlathak, is still frozen")
            : base.Readiness(context);

    // Anya's speeches before the portal (three seen), the click that ends the last, and one to spare.
    private const int MostTalks = 5;

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Betrayal of Harrogath: to Nihlathak in the Halls of Vaught.");
        var here = bot.ReadPlayer()?.Area;
        // (With the waypoint of the Halls of Pain the red portal is a way round: through it, back to town by portal and then by waypoint, half a minute at each try;
        // run4409 06:57:49-06:58:18, 29 December 2026.)
        if (here is not (AreaId.NihlathaksTemple or AreaId.HallsOfAnguish or AreaId.HallsOfPain or AreaId.HallsOfVaught) && !bot.HasWaypoint(bot.Player(), AreaId.HallsOfPain)
            // (Home from a fight at the temple's stairs, their own portal back standing: seven seconds to Anya's instead, and the temple walked through again; run4667 11:11:47,
            // 2 January 2027.)
            && !await bot.ReturnThroughPortalAsync(AreaId.NihlathaksTemple, cancellationToken).ConfigureAwait(false)
            && !await bot.ReturnThroughPortalAsync(AreaId.HallsOfAnguish, cancellationToken).ConfigureAwait(false))
        {
            // No way on foot from Harrogath: the red portal to their temple, which Anya opens by them once the character is told
            // in town (the travel stopped with "No route from Harrogath to HallsOfVaught").
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            // Just freed, Anya has several speeches: thanks, their gift, then Nihlathak's deal, and only after that one is the portal there.
            // Talked to again on the spot until it is. (Waited for 8 s beside them after one talk, the quest was begun again twice, with a
            // walk to the shop between: run3884 23:57:41-23:58:27, and run3786 15:13:51-15:14:08.)
            bool Portal() => bot.ReadObjects().Any(o => o.IsRedPortal);
            for (var talk = 0; talk < MostTalks && !Portal(); talk++)
            {
                await bot.TalkToAsync(MonsterId.Drehya, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
                // (The cap: the game tells nothing of a portal to come.)
                await bot.Clock.UntilAsync(Portal, TimeSpan.FromSeconds(1), "Betrayal.RedPortal", cancellationToken).ConfigureAwait(false);
            }

            if (!Portal())
                throw new NavigationStuckException("Anya opened no red portal to Nihlathak's Temple.");
            q.Log("Betrayal of Harrogath: through Anya's red portal to Nihlathak's Temple.");
            bool through = default;
            through = await bot.UseObjectAsync(ObjectId.PermanentTownPortal, until: () => bot.ReadPlayer()?.Area == AreaId.NihlathaksTemple, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!through)
                throw new NavigationStuckException("The red portal did not take them to Nihlathak's Temple.");
        }

        await bot.TravelAsync(AreaId.HallsOfVaught, cancellationToken).ConfigureAwait(false);
        if (bot.PresetPosition(ObjectId.NihlathakWildernessStartPositionName) is { } spot)
        {
            await bot.WalkAsync(spot, arriveWithin: 20, until: () => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak), what: "Nihlathak's hall", cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await bot.ExploreAsync(() => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await bot.KillBossAsync(m => m.IsEnemy && m.Class == MonsterId.Nihlathak, "Nihlathak", cancellationToken).ConfigureAwait(false);
        if (!IsDone(q.Context))
        {
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.Drehya, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        q.Log(IsDone(q.Context) ? $"{Quest}: the goal is met." : $"{Quest}: the quest log has not moved on.");
    }
}
