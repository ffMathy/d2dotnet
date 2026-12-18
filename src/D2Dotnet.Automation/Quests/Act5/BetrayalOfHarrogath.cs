using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's BetrayalOfHarrogathQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity: the bot's calls became the ILegacyQuestSteps seam's (Boss.Fight its FightBoss, the walk's fight on the way its
// WalkTo's), Bot.Log the quest's logger, Stuck a NavigationStuckException, IsDone (Act3.GoalMet) QuestActivity's default.

/// <summary>
/// Betrayal of Harrogath: Nihlathak in the Halls of Vaught (through Anya's red portal in town to his temple), killed,
/// and Anya told (she personalizes an item).
/// </summary>
public sealed class BetrayalOfHarrogath(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5BetrayalOfHarrogath;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Drehya];

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Betrayal of Harrogath: to Nihlathak in the Halls of Vaught.");
        var here = bot.ReadPlayer()?.Area;
        if (here is not (AreaId.NihlathaksTemple or AreaId.HallsOfAnguish or AreaId.HallsOfPain or AreaId.HallsOfVaught))
        {
            // No way on foot from Harrogath: the red portal to his temple, which Anya opens by her once she is told
            // in town (the travel stopped with "No route from Harrogath to HallsOfVaught").
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.TalkTo(MonsterId.Drehya, new StrongBox<bool>(), 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (!bot.ReadObjects().Any(o => o.IsRedPortal))
                throw new NavigationStuckException("Anya opened no red portal to Nihlathak's Temple.");
            q.Log("Betrayal of Harrogath: through Anya's red portal to Nihlathak's Temple.");
            var through = new StrongBox<bool>();
            await foreach (var mark in bot.UseObject(ObjectId.PermanentTownPortal, through, until: () => bot.ReadPlayer()?.Area == AreaId.NihlathaksTemple)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (!through.Value)
                throw new NavigationStuckException("The red portal did not take her to Nihlathak's Temple.");
        }

        await foreach (var mark in bot.Travel(AreaId.HallsOfVaught)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (bot.PresetPosition(ObjectId.NihlathakWildernessStartPositionName) is { } spot)
        {
            await foreach (var mark in bot.Walk(spot, arriveWithin: 20, until: () => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak), what: "Nihlathak's hall")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
        else
        {
            await foreach (var mark in bot.Explore(() => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        await foreach (var mark in bot.KillBoss(m => m.IsEnemy && m.Class == MonsterId.Nihlathak, "Nihlathak", new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!IsDone(q.Context))
        {
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.TalkTo(MonsterId.Drehya, new StrongBox<bool>(), 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        q.Log(IsDone(q.Context) ? $"{Quest}: the goal is met." : $"{Quest}: the quest log has not moved on.");
    }
}
