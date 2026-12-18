using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of docs/architecture.md: the SampleBot's SummonerQuest and Act2.ToCanyon (QuestsAct2.cs), moved verbatim onto
// QuestActivity: the bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Reader's reads and
// bot.Fight), Bot.Log the quest's logger, Stuck a NavigationStuckException, Clock.Sleep the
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
    public static Task ToCanyonAsync(QuestServices services, string name, bool killSummoner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Runner.RunAsync(ToCanyon(services, name, killSummoner), cancellationToken: cancellationToken);
    }

    /// <summary>The way to the Canyon of the Magi (<see cref="ToCanyonAsync"/>) as a routine: its journeys, walks, fights and clicks nested.</summary>
    /// <param name="services">The quests' services.</param>
    /// <param name="name">What the log's lines start with.</param>
    /// <param name="killSummoner">Whether the Summoner is killed on the way.</param>
    public static Routine ToCanyon(QuestServices services, string name, bool killSummoner)
    {
        ArgumentNullException.ThrowIfNull(services);
        return ct => ToCanyonCore(services, name, killSummoner, ct);
    }

    private static async IAsyncEnumerable<RoutineMark> ToCanyonCore(QuestServices services, string name, bool killSummoner,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = services;
        if (bot.Player().Area != AreaId.ArcaneSanctuary)
        {
            await foreach (var mark in new QuestSteps(services, name)
                .Travel(AreaId.PalaceCellarLevel3)
                .TakeObjectPortal(ObjectId.ArcaneSanctuaryPortal, AreaId.ArcaneSanctuary)
                .Run()(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        // Its waypoint stands by the portal's landing: taken (the journey here was by portal, not by travelling, which
        // takes waypoints on the way, so it was never activated).
        yield return new RoutineMark("the waypoint by the sanctuary's landing");
        await foreach (var mark in bot.ActivateWaypoint(new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        var journal = bot.PresetPosition(ObjectId.YetAnotherTome) ?? throw new NavigationStuckException("The Arcane Sanctuary has no journal.");
        QuestSteps.Log(services.Logger, $"To Horazon's Journal at {journal}.");
        await foreach (var mark in bot.Walk(journal, arriveWithin: 12, what: "Horazon's Journal")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (killSummoner && bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Summoner && m.IsEnemy) is { } summoner)
        {
            QuestSteps.Log(services.Logger, "The Summoner found.");
            bot.Proof("the Summoner found");
            yield return new RoutineMark("fighting the Summoner");
            await foreach (var mark in services.KillUnit(summoner, "the Summoner", 120, new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        await foreach (var mark in bot.FightNearby(20)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in bot.UseObject(ObjectId.YetAnotherTome, new StrongBox<bool>(), until: () => bot.ReadObjects().Any(o => o.IsRedPortal))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        // (Until the portal has risen, its mode 2; 1.5 s, the fixed wait it was, caps it.)
        await services.Clock.OpenedAsync(bot.ReadObjects, o => o.IsRedPortal, TimeSpan.FromMilliseconds(1500), "Act2.ToCanyon", cancellationToken).ConfigureAwait(false);
        var through = new StrongBox<bool>();
        await foreach (var mark in bot.UseObject(ObjectId.PermanentTownPortal, through, until: () => bot.ReadPlayer()?.Area == AreaId.CanyonOfTheMagi)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!through.Value)
            throw new NavigationStuckException("Could not take the journal's portal to the Canyon of the Magi.");
        await bot.WaitForAreaAsync(AreaId.CanyonOfTheMagi, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
        yield return new RoutineMark("the canyon's waypoint");
        await foreach (var mark in bot.ActivateWaypoint(new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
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
    public override bool IsDone(ActivityContext context) =>
        Services.QuestState(QuestId.Act2TheSummoner) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0)
        && Services.HasWaypoint(Services.Player(), AreaId.CanyonOfTheMagi);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        await foreach (var mark in ArcaneSanctuary.ToCanyon(Services, LogName, killSummoner: true)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        Services.Proof("in the Canyon of the Magi");
    }
}
