using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of docs/architecture.md: the SampleBot's SevenTombsQuest and Act2.TrueTomb (QuestsAct2.cs), moved verbatim onto
// QuestActivity: the bot's calls are the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Act.Act the act she is in,
// bot.Act.Find(tomb)'s presets LevelPlaces, bot.ImbueUi's clicks the seam's Imbue members, InventoryPanel.Open
// OpenInventory), Bot.Log the quest's logger, Stuck a NavigationStuckException, BotStopped its library name
// (AutomationStoppedException), Clock.Sleep the services' clock with the same names and DateTime.UtcNow its time. The way
// to the canyon is the Summoner's (ArcaneSanctuary.ToCanyon).

/// <summary>
/// The Seven Tombs: the true tomb is the one whose level places the Horadric Orifice; the staff goes into the orifice,
/// the way down to Duriel opens beside it; Duriel killed, Tyrael talked to in his lair, then Jerhyn in town.
/// </summary>
public sealed class SevenTombs : QuestActivity
{
    private readonly ILegacyActQuests _acts;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public SevenTombs(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act2TheSevenTombs;

    /// <summary>The tomb whose level places the Horadric Orifice, among the act's seven.</summary>
    public static AreaId? TrueTomb(ILegacyActQuests acts)
    {
        ArgumentNullException.ThrowIfNull(acts);
        return Enumerable.Range((int)AreaId.TalRashasTomb1, 7).Select(i => (AreaId)i)
            .Where(a => acts.LevelPlaces(a, ObjectId.HoradricOrifice))
            .Select(a => (AreaId?)a).FirstOrDefault();
    }

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Services.Bot.QuestState(QuestId.Act2TheSevenTombs) is var status
        // (Duriel dead, Tyrael and Jerhyn talked to: the primary goal is met, 0x2334, and the quest log says to talk to
        // Meshif, which the journey east does.)
        && (status.IsGoalMet()
            // (Tyrael talked to, the quest log saying to talk to Meshif: InProgress4 and 5, 0x0F34 in Nightmare, with no
            // primary goal bit; not taken as done, she left for a new game and fought Duriel again.)
            || (status & (QuestStatus.InProgress4 | QuestStatus.InProgress5)) == (QuestStatus.InProgress4 | QuestStatus.InProgress5));

    private void Log(string line) => QuestSteps.Log(Services.Logger, line);

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        // (From another act, Lut Gholein first: the tombs are found in the map of the act she is in. After a restart she
        // woke in Act 1 for a reward, the tombs were looked for there, and the bot stopped five times in a row.)
        if (_acts.CurrentAct != ActId.Act2)
            await bot.TravelToAsync(AreaId.LutGholein, cancellationToken: cancellationToken).ConfigureAwait(false);
        var tomb = TrueTomb(_acts) ?? throw new AutomationStoppedException("No tomb of the act places the Horadric Orifice.");
        Log($"The Seven Tombs: the true tomb is {tomb}.");
        // Back from town after a flight: through her portal, Duriel as hurt as she left him.
        if (bot.Player().Area != AreaId.DurielsLair)
            await _acts.ReturnThroughPortalAsync(AreaId.DurielsLair, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.Player().Area != AreaId.DurielsLair)
        {
            if (!_acts.HasWaypoint(bot.Player(), AreaId.CanyonOfTheMagi))
                await ArcaneSanctuary.ToCanyonAsync(Services, _acts, LogName, killSummoner: false, cancellationToken).ConfigureAwait(false);
            await bot.TravelToAsync(tomb, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!StaffProgress.StaffPlaced(bot))
                await PlaceStaffAsync
(cancellationToken: cancellationToken).ConfigureAwait(false);
            await EnterLairAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // A way out first, opened where she lands (Duriel is a few steps off): a flight is a walk into it then, not a
        // cast under his blows, and the way back keeps the life he lost.
        if (bot.ReadMonsters().Any(m => m.Class == MonsterId.Duriel && m.IsEnemy))
            await _acts.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Duriel && m.IsEnemy) is { } duriel)
        {
            Log($"Duriel found (life {duriel.LifePercent}%).");
            bot.Proof("Duriel found");
            await _acts.FightAsync(duriel.Id, seconds: 180, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // Tyrael waits behind the lair's door.
        if (bot.ReadMonsters().All(m => m.Class != MonsterId.Duriel || !m.IsEnemy))
        {
            bot.Proof("Duriel dead");
            // (Their speeches let run in full: cut short, the quest was not done, and Duriel was fought again.)
            await bot.TalkToAsync(MonsterId.Tyrael, speech: 25, cancellationToken: cancellationToken).ConfigureAwait(false);
            Log($"After Tyrael: {bot.QuestState(QuestId.Act2TheSevenTombs)}.");
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.Jerhyn, speech: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
            Log($"After Jerhyn: {bot.QuestState(QuestId.Act2TheSevenTombs)}.");
            _acts.ProofQuestLog("after Duriel");
        }
    }

    // The staff into the orifice: the orifice clicked opens the ImbueItemsPanel (imbueitemspanelhd.json, a left panel)
    // with the inventory; the staff picked up there and dropped into the region, then the button. (Stage 22 of
    // docs/architecture.md: the panel's clicks and positions are the library's ImbuePanel, Bot.ImbueUi.)
    private async Task PlaceStaffAsync(CancellationToken cancellationToken)
    {
        var bot = Services.Bot;
        var orifice = bot.PresetPosition(ObjectId.HoradricOrifice) ?? throw new NavigationStuckException("This tomb has no orifice.");
        await bot.WalkToAsync(orifice, arriveWithin: 5, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!await bot.UseObjectAsync(ObjectId.HoradricOrifice, until: _acts.ImbuePanelOpen, cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException("The orifice's panel did not open.");
        await Services.Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        await _acts.OpenInventoryAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var staff = bot.ReadItems().FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.HoradricStaff)
            ?? throw new NavigationStuckException("No Horadric Staff in the inventory.");
        await _acts.ImbuePickUpAsync(staff, "SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        await _acts.ImbueDropAsync("SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("the staff dropped on the orifice");
        // The button (the staff in the slot is the orifice's item then: owned by no one, no longer the player's).
        await _acts.ImbueAcceptAsync("SevenTombsQuest.PlaceStaff", cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("the orifice's button");
        _acts.ClosePanels();
        await _acts.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!StaffProgress.StaffPlaced(bot))
            throw new NavigationStuckException("The staff did not go into the orifice.");
        Log("The Horadric Staff is in the orifice.");
        bot.Proof("the staff in the orifice");
    }

    // Down the way to Duriel that opens by the orifice.
    private async Task EnterLairAsync(CancellationToken cancellationToken)
    {
        var bot = Services.Bot;
        // (By the orifice: the way down opens beside it; in a later game she arrives at the tomb's entrance.)
        if (bot.PresetPosition(ObjectId.HoradricOrifice) is { } orifice && bot.Player().Position.DistanceTo(orifice) > 12)
        {
            await bot.WalkToAsync(orifice, arriveWithin: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var deadline = Services.Clock.Time.GetUtcNow().AddSeconds(15);
        while (Services.Clock.Time.GetUtcNow() < deadline && !bot.ReadObjects().Any(o => o.Class == ObjectId.DurielsLairPortal))
            await Services.Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "SevenTombsQuest.EnterLair", cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!await bot.UseObjectAsync(ObjectId.DurielsLairPortal, until: () => bot.ReadPlayer()?.Area == AreaId.DurielsLair, cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException("Could not go down to Duriel.");
        await bot.WaitForAreaAsync(AreaId.DurielsLair, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
