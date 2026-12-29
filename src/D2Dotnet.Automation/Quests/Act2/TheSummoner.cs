using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of the architecture's migration: the SampleBot's SummonerQuest and Act2.ToCanyon (QuestsAct2.cs), moved verbatim onto
// QuestActivity: the bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Reader's reads and
// bot.Fight), Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the
// services' clock with the same name. The way into the Arcane Sanctuary is QuestSteps.TakeObjectPortal (the travel to the
// palace cellars' third level, the walk to the portal's preset within 6, the click until the character is there, the wait), as stage
// 53 lifted it from here; its failure reads "Could not take the ArcaneSanctuaryPortal to ArcaneSanctuary." The journal's red
// portal stays as it was (it is opened by the journal, not placed, and waited for).

/// <summary>
/// The way to the Canyon of the Magi through the Arcane Sanctuary: the palace cellars, the sanctuary's portal, Horazon's
/// Journal (the Summoner killed on the way when asked), its red portal.
/// </summary>
public static class ArcaneSanctuary
{
    /// <summary>
    /// To the Canyon of the Magi through the Arcane Sanctuary, the Summoner killed on the way with
    /// <paramref name="killSummoner"/>; the sanctuary's and the canyon's waypoints taken. Lines start with <paramref name="name"/>.
    /// </summary>
    // (Its journeys, walks, fights and clicks nested.)
    public static async Task ToCanyonAsync(QuestServices services, string name, bool killSummoner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        var bot = services;
        // (By its waypoint once that is taken: through the palace's cellar again and again, a minute and three packs each time, with
        // the waypoint activated at the first arrival, run3951 21:07:27 and run3952 21:15:13, 23 December 2026.)
        if (bot.Player().Area != AreaId.ArcaneSanctuary && bot.HasWaypoint(bot.Player(), AreaId.ArcaneSanctuary))
            await bot.TravelAsync(AreaId.ArcaneSanctuary, cancellationToken).ConfigureAwait(false);
        if (bot.Player().Area != AreaId.ArcaneSanctuary)
        {
            await new QuestSteps(services, name)
                .Travel(AreaId.PalaceCellarLevel3)
                .TakeObjectPortal(ObjectId.ArcaneSanctuaryPortal, AreaId.ArcaneSanctuary)
                .RunAsync(cancellationToken).ConfigureAwait(false);
        }

        // Its waypoint stands by the portal's landing: taken (the journey here was by portal, not by travelling, which
        // takes waypoints on the way, so it was never activated).
        await services.Steps.MarkAsync("the waypoint by the sanctuary's landing", cancellationToken).ConfigureAwait(false);
        await bot.ActivateWaypointAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var journal = bot.PresetPosition(ObjectId.YetAnotherTome) ?? throw new NavigationStuckException("The Arcane Sanctuary has no journal.");
        QuestSteps.Log(services.Logger, $"To Horazon's Journal at {journal}.");
        await bot.WalkAsync(journal, arriveWithin: 12, what: "Horazon's Journal", cancellationToken: cancellationToken).ConfigureAwait(false);
        if (killSummoner && bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Summoner && m.IsEnemy) is { } summoner)
        {
            QuestSteps.Log(services.Logger, "The Summoner found.");
            bot.Proof("the Summoner found");
            await services.Steps.MarkAsync("fighting the Summoner", cancellationToken).ConfigureAwait(false);
            await services.KillUnitAsync(summoner, "the Summoner", 120, cancellationToken).ConfigureAwait(false);
        }

        await bot.FightRoundObjectAsync(20, cancellationToken).ConfigureAwait(false);
        await bot.UseObjectAsync(ObjectId.YetAnotherTome, until: () => bot.ReadObjects().Any(o => o.IsRedPortal), cancellationToken: cancellationToken).ConfigureAwait(false);
        // (Until the portal has risen, its mode 2; 1.5 s, the fixed wait it was, caps it.)
        await services.Clock.OpenedAsync(bot.ReadObjects, o => o.IsRedPortal, TimeSpan.FromMilliseconds(1500), "Act2.ToCanyon", cancellationToken).ConfigureAwait(false);
        bool through = default;
        through = await bot.UseObjectAsync(ObjectId.PermanentTownPortal, until: () => bot.ReadPlayer()?.Area == AreaId.CanyonOfTheMagi, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!through)
            throw new NavigationStuckException("Could not take the journal's portal to the Canyon of the Magi.");
        await bot.WaitForAreaAsync(AreaId.CanyonOfTheMagi, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
        await services.Steps.MarkAsync("the canyon's waypoint", cancellationToken).ConfigureAwait(false);
        await bot.ActivateWaypointAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The Arcane Sanctuary and the Summoner: through the palace cellars to the sanctuary's portal, to where the level
/// places Horazon's Journal (the Summoner stands by it), the Summoner killed, the journal read; its red portal leads to
/// the Canyon of the Magi, whose waypoint is then taken (activated on arrival).
/// </summary>
public sealed class TheSummoner : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    /// <summary>The quest through <paramref name="services"/>.</summary>
    public TheSummoner(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act2TheSummoner;

    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override AreaId? BossLevel => AreaId.ArcaneSanctuary;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Services.QuestState(QuestId.Act2TheSummoner) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0)
        && Services.HasWaypoint(Services.Player(), AreaId.CanyonOfTheMagi);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        await ArcaneSanctuary.ToCanyonAsync(Services, LogName, killSummoner: true, cancellationToken).ConfigureAwait(false);
        Services.Proof("in the Canyon of the Magi");
    }
}
