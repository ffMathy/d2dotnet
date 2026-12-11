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
    protected override void RunQuest(QuestContext q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        // (From another act, Lut Gholein first: the tombs are found in the map of the act she is in. After a restart she
        // woke in Act 1 for a reward, the tombs were looked for there, and the bot stopped five times in a row.)
        if (_acts.CurrentAct != ActId.Act2)
            bot.TravelTo(AreaId.LutGholein);
        var tomb = TrueTomb(_acts) ?? throw new AutomationStoppedException("No tomb of the act places the Horadric Orifice.");
        Log($"The Seven Tombs: the true tomb is {tomb}.");
        // Back from town after a flight: through her portal, Duriel as hurt as she left him.
        if (bot.Player().Area != AreaId.DurielsLair)
            _acts.ReturnThroughPortal(AreaId.DurielsLair);
        if (bot.Player().Area != AreaId.DurielsLair)
        {
            if (!_acts.HasWaypoint(bot.Player(), AreaId.CanyonOfTheMagi))
                ArcaneSanctuary.ToCanyon(Services, _acts, LogName, killSummoner: false);
            bot.TravelTo(tomb);
            if (!StaffProgress.StaffPlaced(bot))
                PlaceStaff();
            EnterLair();
        }

        // A way out first, opened where she lands (Duriel is a few steps off): a flight is a walk into it then, not a
        // cast under his blows, and the way back keeps the life he lost.
        if (bot.ReadMonsters().Any(m => m.Class == MonsterId.Duriel && m.IsEnemy))
            _acts.OpenPortalHere();
        if (bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Duriel && m.IsEnemy) is { } duriel)
        {
            Log($"Duriel found (life {duriel.LifePercent}%).");
            bot.Proof("Duriel found");
            _acts.Fight(duriel.Id, seconds: 180);
        }

        // Tyrael waits behind the lair's door.
        if (bot.ReadMonsters().All(m => m.Class != MonsterId.Duriel || !m.IsEnemy))
        {
            bot.Proof("Duriel dead");
            // (Their speeches let run in full: cut short, the quest was not done, and Duriel was fought again.)
            bot.TalkTo(MonsterId.Tyrael, speech: 25);
            Log($"After Tyrael: {bot.QuestState(QuestId.Act2TheSevenTombs)}.");
            bot.TravelTo(bot.Town);
            bot.TalkTo(MonsterId.Jerhyn, speech: 20);
            Log($"After Jerhyn: {bot.QuestState(QuestId.Act2TheSevenTombs)}.");
            _acts.ProofQuestLog("after Duriel");
        }
    }

    // The staff into the orifice: the orifice clicked opens the ImbueItemsPanel (imbueitemspanelhd.json, a left panel)
    // with the inventory; the staff picked up there and dropped into the region, then the button. (Stage 22 of
    // docs/architecture.md: the panel's clicks and positions are the library's ImbuePanel, Bot.ImbueUi.)
    private void PlaceStaff()
    {
        var bot = Services.Bot;
        var orifice = bot.PresetPosition(ObjectId.HoradricOrifice) ?? throw new NavigationStuckException("This tomb has no orifice.");
        bot.WalkTo(orifice, arriveWithin: 5);
        bot.FightNearby(20);
        if (!bot.UseObject(ObjectId.HoradricOrifice, until: _acts.ImbuePanelOpen))
            throw new NavigationStuckException("The orifice's panel did not open.");
        Services.Clock.Sleep(TimeSpan.FromMilliseconds(400), "SevenTombsQuest.PlaceStaff");
        _acts.OpenInventory();
        var staff = bot.ReadItems().FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.HoradricStaff)
            ?? throw new NavigationStuckException("No Horadric Staff in the inventory.");
        _acts.ImbuePickUp(staff, "SevenTombsQuest.PlaceStaff");
        _acts.ImbueDrop("SevenTombsQuest.PlaceStaff");
        bot.Proof("the staff dropped on the orifice");
        // The button (the staff in the slot is the orifice's item then: owned by no one, no longer the player's).
        _acts.ImbueAccept("SevenTombsQuest.PlaceStaff");
        bot.Proof("the orifice's button");
        _acts.ClosePanels();
        _acts.ClearCursor();
        if (!StaffProgress.StaffPlaced(bot))
            throw new NavigationStuckException("The staff did not go into the orifice.");
        Log("The Horadric Staff is in the orifice.");
        bot.Proof("the staff in the orifice");
    }

    // Down the way to Duriel that opens by the orifice.
    private void EnterLair()
    {
        var bot = Services.Bot;
        // (By the orifice: the way down opens beside it; in a later game she arrives at the tomb's entrance.)
        if (bot.PresetPosition(ObjectId.HoradricOrifice) is { } orifice && bot.Player().Position.DistanceTo(orifice) > 12)
        {
            bot.WalkTo(orifice, arriveWithin: 6);
            bot.FightNearby(20);
        }

        var deadline = Services.Clock.Time.GetUtcNow().AddSeconds(15);
        while (Services.Clock.Time.GetUtcNow() < deadline && !bot.ReadObjects().Any(o => o.Class == ObjectId.DurielsLairPortal))
            Services.Clock.Sleep(TimeSpan.FromMilliseconds(500), "SevenTombsQuest.EnterLair");
        if (!bot.UseObject(ObjectId.DurielsLairPortal, until: () => bot.ReadPlayer()?.Area == AreaId.DurielsLair))
            throw new NavigationStuckException("Could not go down to Duriel.");
        bot.WaitForArea(AreaId.DurielsLair, seconds: 10);
    }
}
