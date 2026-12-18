using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of docs/architecture.md: the SampleBot's SevenTombsQuest and Act2.TrueTomb (QuestsAct2.cs), moved verbatim onto
// QuestActivity: the bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Act.Act the act she is in,
// bot.Act.Find(tomb)'s presets LevelPlaces, bot.ImbueUi's clicks the Imbue members, InventoryPanel.Open
// OpenInventory), Bot.Log the quest's logger, Stuck a NavigationStuckException, BotStopped its library name
// (AutomationStoppedException), Clock.Sleep the services' clock with the same names and DateTime.UtcNow its time. The way
// to the canyon is the Summoner's (ArcaneSanctuary.ToCanyon).

/// <summary>
/// The Seven Tombs: the true tomb is the one whose level places the Horadric Orifice; the staff goes into the orifice,
/// the way down to Duriel opens beside it; Duriel killed, Tyrael talked to in his lair, then Jerhyn in town.
/// </summary>
public sealed class SevenTombs : QuestActivity
{
    /// <summary>The quest through <paramref name="services"/>.</summary>
    public SevenTombs(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act2TheSevenTombs;

    /// <summary>The tomb whose level places the Horadric Orifice, among the act's seven.</summary>
    public static AreaId? TrueTomb(QuestServices services)
    {
        return Enumerable.Range((int)AreaId.TalRashasTomb1, 7).Select(i => (AreaId)i)
            .Where(a => services.LevelPlaces(a, ObjectId.HoradricOrifice))
            .Select(a => (AreaId?)a).FirstOrDefault();
    }

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        !IsReopened && Services.QuestState(QuestId.Act2TheSevenTombs) is var status
        // (Duriel dead, Tyrael and Jerhyn talked to: the primary goal is met, 0x2334, and the quest log says to talk to
        // Meshif, which the journey east does.)
        && (status.IsGoalMet()
            // (Tyrael talked to, the quest log saying to talk to Meshif: InProgress4 and 5, 0x0F34 in Nightmare, with no
            // primary goal bit; not taken as done, she left for a new game and fought Duriel again.)
            || (status & (QuestStatus.InProgress4 | QuestStatus.InProgress5)) == (QuestStatus.InProgress4 | QuestStatus.InProgress5));

    private void Log(string line) => QuestSteps.Log(Services.Logger, line);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        // (From another act, Lut Gholein first: the tombs are found in the map of the act she is in. After a restart she
        // woke in Act 1 for a reward, the tombs were looked for there, and the bot stopped five times in a row.)
        if (Services.CurrentAct != ActId.Act2)
            await foreach (var mark in bot.Travel(AreaId.LutGholein)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        var tomb = TrueTomb(Services) ?? throw new AutomationStoppedException("No tomb of the act places the Horadric Orifice.");
        Log($"The Seven Tombs: the true tomb is {tomb}.");
        // Back from town after a flight: through her portal, Duriel as hurt as she left him.
        if (bot.Player().Area != AreaId.DurielsLair)
            await Services.ReturnThroughPortalAsync(AreaId.DurielsLair, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.Player().Area != AreaId.DurielsLair)
        {
            using var finding = LogLine(1);
            if (!Services.HasWaypoint(bot.Player(), AreaId.CanyonOfTheMagi))
                await foreach (var mark in ArcaneSanctuary.ToCanyon(Services, LogName, killSummoner: false)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            await foreach (var mark in bot.Travel(tomb)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (!StaffProgress.StaffPlaced(bot))
                await foreach (var mark in PlaceStaff(cancellationToken: cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            await foreach (var mark in EnterLair(cancellationToken: cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        // A way out first, opened where she lands (Duriel is a few steps off): a flight is a walk into it then, not a
        // cast under his blows, and the way back keeps the life he lost.
        if (bot.ReadMonsters().Any(m => m.Class == MonsterId.Duriel && m.IsEnemy))
            await Services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Duriel && m.IsEnemy) is { } duriel)
        {
            using var killing = LogLine(2);
            Log($"Duriel found (life {duriel.LifePercent}%).");
            bot.Proof("Duriel found");
            await foreach (var mark in Services.KillUnit(duriel, "Duriel", 180, new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        // Tyrael waits behind the lair's door.
        if (bot.ReadMonsters().All(m => m.Class != MonsterId.Duriel || !m.IsEnemy))
        {
            // (Their speeches let run in full: cut short, the quest was not done, and Duriel was fought again.)
            using (LogLine(3))
                await bot.MustTalkToAsync(MonsterId.Tyrael, speech: 25, cancellationToken: cancellationToken).ConfigureAwait(false);
            Log($"After Tyrael: {bot.QuestState(QuestId.Act2TheSevenTombs)}.");
            using var jerhyn = LogLine(4);
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await bot.MustTalkToAsync(MonsterId.Jerhyn, speech: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
            Log($"After Jerhyn: {bot.QuestState(QuestId.Act2TheSevenTombs)}.");
            Services.ProofQuestLog("after Duriel");
        }
    }

    // The staff into the orifice: the orifice clicked opens the ImbueItemsPanel (imbueitemspanelhd.json, a left panel)
    // with the inventory; the staff picked up there and dropped into the region, then the button. (Stage 22 of
    // docs/architecture.md: the panel's clicks and positions are the library's ImbuePanel, Bot.ImbueUi.)
    private async IAsyncEnumerable<RoutineMark> PlaceStaff([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = Services;
        var orifice = bot.PresetPosition(ObjectId.HoradricOrifice) ?? throw new NavigationStuckException("This tomb has no orifice.");
        await foreach (var mark in bot.Walk(orifice, arriveWithin: 5)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in bot.FightNearby(20)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        var used3 = new StrongBox<bool>();
        await foreach (var mark in bot.UseObject(ObjectId.HoradricOrifice, used3, until: Services.ImbuePanelOpen)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!used3.Value)
            throw new NavigationStuckException("The orifice's panel did not open.");
        // (The panel is seen shown; it takes a click once drawn.)
        await Services.Clock.DelayAsync(GameFrames.ClickTaken, "SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        await Services.OpenInventoryAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var staff = bot.ReadItems().FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.HoradricStaff)
            ?? throw new NavigationStuckException("No Horadric Staff in the inventory.");
        await Services.ImbuePickUpAsync(staff, "SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        await Services.ImbueDropAsync("SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("the staff dropped on the orifice");
        // The button (the staff in the slot is the orifice's item then: owned by no one, no longer the player's).
        await Services.ImbueAcceptAsync("SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("the orifice's button");
        Services.ClosePanels();
        await Services.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!StaffProgress.StaffPlaced(bot))
            throw new NavigationStuckException("The staff did not go into the orifice.");
        Log("The Horadric Staff is in the orifice.");
        bot.Proof("the staff in the orifice");
    }

    // Down the way to Duriel that opens by the orifice.
    private async IAsyncEnumerable<RoutineMark> EnterLair([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = Services;
        // (By the orifice: the way down opens beside it; in a later game she arrives at the tomb's entrance.)
        if (bot.PresetPosition(ObjectId.HoradricOrifice) is { } orifice && bot.Player().Position.DistanceTo(orifice) > 12)
        {
            await foreach (var mark in bot.Walk(orifice, arriveWithin: 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.FightNearby(20)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        // (Until the way down is there; looked at every 500 ms before.)
        await Services.Clock.UntilAsync(() => bot.ReadObjects().Any(o => o.Class == ObjectId.DurielsLairPortal), TimeSpan.FromSeconds(15),
            "SevenTombsQuest.EnterLair", cancellationToken).ConfigureAwait(false);
        var used4 = new StrongBox<bool>();
        await foreach (var mark in bot.UseObject(ObjectId.DurielsLairPortal, used4, until: () => bot.ReadPlayer()?.Area == AreaId.DurielsLair)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!used4.Value)
            throw new NavigationStuckException("Could not go down to Duriel.");
        await bot.WaitForAreaAsync(AreaId.DurielsLair, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
