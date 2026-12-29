using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of the architecture's migration: the SampleBot's SevenTombsQuest and Act2.TrueTomb (QuestsAct2.cs), moved verbatim onto
// QuestActivity: the bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Act.Act the act the character is in,
// bot.Act.Find(tomb)'s presets LevelPlaces, bot.ImbueUi's clicks the Imbue members, InventoryPanel.Open
// OpenInventory), Bot.Log the quest's logger, Stuck a NavigationStuckException, BotStopped its library name
// (AutomationStoppedException), Clock.Sleep the services' clock with the same names and DateTime.UtcNow its time. The way
// to the canyon is the Summoner's (ArcaneSanctuary.ToCanyon).

/// <summary>
/// The Seven Tombs: the true tomb is the one whose level places the Horadric Orifice; the staff goes into the orifice,
/// the way down to Duriel opens beside it; Duriel killed, Tyrael talked to in their lair, then Jerhyn in town.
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

    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override AreaId? BossLevel => AreaId.CanyonOfTheMagi;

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
            // primary goal bit; not taken as done, the character left for a new game and fought Duriel again.)
            || (status & (QuestStatus.InProgress4 | QuestStatus.InProgress5)) == (QuestStatus.InProgress4 | QuestStatus.InProgress5)
            // (Jerhyn talked to after Tyrael: bit 4, which this quest's flags set for that, not for entering an area; the
            // game's quest log reads "Talk to Meshif." at 0x0034. The Warlock went back to Duriel's lair some 70 times so,
            // 19 December 2026. kolbot-SoloPlay moves on to Meshif on the same bit: Core/Quest.js, Scripts/duriel.js.)
            || (status & JerhynTalkedTo) != 0);

    // This quest's bit 4 (the enum's EnterFirstArea, a name that holds for other quests).
    private const QuestStatus JerhynTalkedTo = QuestStatus.EnterFirstArea;

    private void Log(string line) => QuestSteps.Log(Services.Logger, line);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        // (From another act, Lut Gholein first: the tombs are found in the map of the act the character is in. After a restart the character
        // woke in Act 1 for a reward, the tombs were looked for there, and the bot stopped five times in a row.)
        if (Services.CurrentAct != ActId.Act2)
            await bot.TravelAsync(AreaId.LutGholein, cancellationToken).ConfigureAwait(false);
        var tomb = TrueTomb(Services) ?? throw new AutomationStoppedException("No tomb of the act places the Horadric Orifice.");
        Log($"The Seven Tombs: the true tomb is {tomb}.");
        // Back from town after a flight: through their portal, Duriel as hurt as the character left them.
        if (bot.Player().Area != AreaId.DurielsLair)
            await Services.ReturnThroughPortalAsync(AreaId.DurielsLair, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.Player().Area != AreaId.DurielsLair)
        {
            using var finding = LogLine(1);
            if (!Services.HasWaypoint(bot.Player(), AreaId.CanyonOfTheMagi))
                await ArcaneSanctuary.ToCanyonAsync(Services, LogName, killSummoner: false, cancellationToken).ConfigureAwait(false);
            await bot.TravelAsync(tomb, cancellationToken).ConfigureAwait(false);
            if (!StaffProgress.StaffPlaced(bot))
                await PlaceStaff(cancellationToken: cancellationToken).ConfigureAwait(false);
            await EnterLair(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // A way out first, opened where the character lands (Duriel is a few steps off): a flight is a walk into it then, not a
        // cast under their blows, and the way back keeps the life they lost.
        if (bot.ReadMonsters().Any(m => m.Class == MonsterId.Duriel && m.IsEnemy))
            await Services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Duriel && m.IsEnemy) is { } duriel)
        {
            using var killing = LogLine(2);
            Log($"Duriel found (life {duriel.LifePercent}%); the quest's flags 0x{(ushort)bot.QuestState(QuestId.Act2TheSevenTombs):X4}.");
            bot.Proof("Duriel found");
            await Services.KillUnitAsync(duriel, "Duriel", 180, cancellationToken).ConfigureAwait(false);
            // (What their death set: the Warlock's quest stayed at 0x24 through Duriel and Tyrael, 19 December 2026, and every
            // later try; the flags at each step tell which step the game did not count.)
            Log($"After Duriel: the quest's flags 0x{(ushort)bot.QuestState(QuestId.Act2TheSevenTombs):X4}.");
        }

        // Tyrael waits behind the lair's door.
        if (bot.ReadMonsters().All(m => m.Class != MonsterId.Duriel || !m.IsEnemy))
        {
            // (The talk counts in this game only: two that did not, runs 3816 and 3862, were followed by a new game on the way home, before Jerhyn.
            // Heard for 25 s or for 60 made no difference.)
            using (LogLine(3))
                await bot.MustTalkToAsync(MonsterId.Tyrael, speech: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Until their portal stands: the game's answer to the talk. The cap is for one that never comes.)
            await Services.Clock.UntilAsync(() => bot.ReadObjects().Any(o => o.IsRedPortal || o.IsPortal), TimeSpan.FromSeconds(3),
                "SevenTombs.TyraelsPortal", cancellationToken).ConfigureAwait(false);
            // (Tyrael opens a red portal to Lut Gholein once their talk counts: whether it stands tells the game's answer.)
            var portals = bot.ReadObjects().Where(o => o.IsRedPortal || o.IsPortal)
                .Select(o => $"{(o.IsRedPortal ? "a red portal" : "a town portal")} {bot.Player().Position.DistanceTo(o.Position):F0} away").ToList();
            var tyrael = bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.Tyrael);
            Log($"After Tyrael: {bot.QuestState(QuestId.Act2TheSevenTombs)} (0x{(ushort)bot.QuestState(QuestId.Act2TheSevenTombs):X4}); "
                + $"Tyrael {(tyrael is null ? "not in sight" : $"{bot.Player().Position.DistanceTo(tyrael.Position):F1} away")}; "
                + $"{(portals.Count == 0 ? "no portal" : string.Join(", ", portals))}.");
            using var jerhyn = LogLine(4);
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            await bot.MustTalkToAsync(MonsterId.Jerhyn, speech: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Clicked away, a speech mostly moves its quest on like one heard out: 45 of 63 in the logs; where it has not, it is heard out.)
            if (!bot.QuestState(QuestId.Act2TheSevenTombs).HasFlag(QuestStatus.PrimaryGoalCompleted))
                await bot.MustTalkToAsync(MonsterId.Jerhyn, speech: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
            Log($"After Jerhyn: {bot.QuestState(QuestId.Act2TheSevenTombs)}.");
            await Services.ProofQuestLogAsync("after Duriel", cancellationToken).ConfigureAwait(false);
        }
    }

    // The staff into the orifice: the orifice clicked opens the ImbueItemsPanel (imbueitemspanelhd.json, a left panel)
    // with the inventory; the staff picked up there and dropped into the region, then the button. (Stage 22 of
    // .claude/rules/design.md: the panel's clicks and positions are the library's ImbuePanel, Bot.ImbueUi.)
    private async Task PlaceStaff(CancellationToken cancellationToken)
    {
        var bot = Services;
        var orifice = bot.PresetPosition(ObjectId.HoradricOrifice) ?? throw new NavigationStuckException("This tomb has no orifice.");
        await bot.WalkAsync(orifice, arriveWithin: 5, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.FightRoundObjectAsync(20, cancellationToken).ConfigureAwait(false);
        bool used3 = default;
        used3 = await bot.UseObjectAsync(ObjectId.HoradricOrifice, until: Services.ImbuePanelOpen, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!used3)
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
    private async Task EnterLair(CancellationToken cancellationToken)
    {
        var bot = Services;
        // (By the orifice: the way down opens beside it; in a later game the character arrives at the tomb's entrance.)
        if (bot.PresetPosition(ObjectId.HoradricOrifice) is { } orifice && bot.Player().Position.DistanceTo(orifice) > 12)
        {
            await bot.WalkAsync(orifice, arriveWithin: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.FightRoundObjectAsync(20, cancellationToken).ConfigureAwait(false);
        }

        // (Until the way down is there. The cap is over the orifice's light show, which nothing in the game says the length of: the staff in at
        // 09:53:53, the way there at some 09:54:09, and a wait of 15 s given up just before it; run3906, 23 December 2026.)
        await Services.Clock.UntilAsync(() => bot.ReadObjects().Any(o => o.Class == ObjectId.DurielsLairPortal), TimeSpan.FromSeconds(30),
            "SevenTombsQuest.EnterLair", cancellationToken).ConfigureAwait(false);
        await bot.ManaUpForAsync("Duriel", cancellationToken).ConfigureAwait(false);
        bool used4 = default;
        used4 = await bot.UseObjectAsync(ObjectId.DurielsLairPortal, until: () => bot.ReadPlayer()?.Area == AreaId.DurielsLair, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!used4)
            throw new NavigationStuckException("Could not go down to Duriel.");
        await bot.WaitForAreaAsync(AreaId.DurielsLair, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
