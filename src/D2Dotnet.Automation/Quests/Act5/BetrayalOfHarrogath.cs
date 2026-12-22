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
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Drehya];

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Betrayal of Harrogath: to Nihlathak in the Halls of Vaught.");
        var here = bot.ReadPlayer()?.Area;
        if (here is not (AreaId.NihlathaksTemple or AreaId.HallsOfAnguish or AreaId.HallsOfPain or AreaId.HallsOfVaught))
        {
            // No way on foot from Harrogath: the red portal to their temple, which Anya opens by them once the character is told
            // in town (the travel stopped with "No route from Harrogath to HallsOfVaught").
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.Drehya, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Waited for, not read once at the speech's end: three tries in the game the character freed Anya in found none, run3786
            // 15:13:51-15:14:08, and the next game's first did. The cap: the game tells nothing of a portal to come.)
            if (!bot.ReadObjects().Any(o => o.IsRedPortal)
                && !await bot.Clock.UntilAsync(() => bot.ReadObjects().Any(o => o.IsRedPortal), TimeSpan.FromSeconds(8), "Betrayal.RedPortal", cancellationToken).ConfigureAwait(false))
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
