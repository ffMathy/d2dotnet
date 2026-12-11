using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of docs/architecture.md: the SampleBot's SummonerQuest and Act2.ToCanyon (QuestsAct2.cs), moved verbatim onto
// QuestActivity: the bot's calls are the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Reader's reads the seam's
// reads, bot.Fight the seam's Fight), Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the
// services' clock with the same name. The way into the Arcane Sanctuary is QuestSteps.TakeObjectPortal (the travel to the
// palace cellars' third level, the walk to the portal's preset within 6, the click until she is there, the wait), as stage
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
    public static async Task ToCanyonAsync(QuestServices services, ILegacyActQuests acts, string name, bool killSummoner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(acts);
        var bot = services.Bot;
        if (bot.Player().Area != AreaId.ArcaneSanctuary)
        {
            await new QuestSteps(services, name)
                .Travel(AreaId.PalaceCellarLevel3)
                .TakeObjectPortal(ObjectId.ArcaneSanctuaryPortal, AreaId.ArcaneSanctuary)
                .RunAsync(cancellationToken).ConfigureAwait(false);
        }

        // Its waypoint stands by the portal's landing: taken (the journey here was by portal, not by travelling, which
        // takes waypoints on the way, so it was never activated).
        await bot.ActivateWaypointHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var journal = bot.PresetPosition(ObjectId.YetAnotherTome) ?? throw new NavigationStuckException("The Arcane Sanctuary has no journal.");
        QuestSteps.Log(services.Logger, $"To Horazon's Journal at {journal}.");
        await bot.WalkToAsync(journal, arriveWithin: 12, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (killSummoner && bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Summoner && m.IsEnemy) is { } summoner)
        {
            QuestSteps.Log(services.Logger, "The Summoner found.");
            bot.Proof("the Summoner found");
            await acts.FightAsync(summoner.Id, seconds: 120, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.UseObjectAsync(ObjectId.YetAnotherTome, until: () => bot.ReadObjects().Any(o => o.IsRedPortal), cancellationToken: cancellationToken).ConfigureAwait(false);
        await services.Clock.DelayAsync(TimeSpan.FromMilliseconds(1500), "Act2.ToCanyon", cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!await bot.UseObjectAsync(ObjectId.PermanentTownPortal, until: () => bot.ReadPlayer()?.Area == AreaId.CanyonOfTheMagi, cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException("Could not take the journal's portal to the Canyon of the Magi.");
        await bot.WaitForAreaAsync(AreaId.CanyonOfTheMagi, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.ActivateWaypointHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The Arcane Sanctuary and the Summoner: through the palace cellars to the sanctuary's portal, to where the level
/// places Horazon's Journal (the Summoner stands by it), the Summoner killed, the journal read; its red portal leads to
/// the Canyon of the Magi, whose waypoint is then taken (activated on arrival).
/// </summary>
public sealed class TheSummoner : QuestActivity
{
    private readonly ILegacyActQuests _acts;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public TheSummoner(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act2TheSummoner;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Services.Bot.QuestState(QuestId.Act2TheSummoner) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0)
        && _acts.HasWaypoint(Services.Bot.Player(), AreaId.CanyonOfTheMagi);

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        await ArcaneSanctuary.ToCanyonAsync(Services, _acts, LogName, killSummoner: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        Services.Bot.Proof("in the Canyon of the Magi");
    }
}
