using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

/// <summary>One quest the bot can do.</summary>
internal interface IQuest
{
    QuestId Id { get; }

    /// <summary>The character level the bot wants before trying the quest; below it, it levels in the act's wilderness first.</summary>
    int MinimumLevel { get; }

    /// <summary>True when there is nothing left for the bot to do: the quest is done, or its goal is (and only the reward is left).</summary>
    bool IsDone(Bot bot);

    /// <summary>Who gives the reward once the goal is met (talked to while the log says it is pending), or null.</summary>
    MonsterId[] RewardGivers => [];

    /// <summary>What the task is, for the log and the overlay (the bot's own tasks borrow a quest's id).</summary>
    string Title => Id.ToString();

    // (Stage 64: asynchronous, as the library's activities it runs are.)
    Task RunAsync(Bot bot, CancellationToken cancellationToken = default);
}

/// <summary>
/// A quest whose goal is to clear a level (the Den of Evil) or to kill one monster in it (Blood Raven in the Burial
/// Grounds): see the library's <see cref="D2Dotnet.Automation.Quests.ClearAreaQuest"/>.
/// </summary>
// Stage 54 of docs/architecture.md: moved verbatim to the library's Quests.ClearAreaQuest; Act 1's are its Quests.Act1
// classes (DenOfEvil, SistersBurialGrounds, ForgottenTower, SistersToTheSlaughter), the later acts' the shape with this
// list's arguments until their stages (stage 55: Act 2's Radament is Quests.Act2.RadamentsLair; stage 57: Act 4's Izual is
// Quests.Act4.TheFallenAngel; stage 58: Act 5's Shenk is Quests.Act5.SiegeOnHarrogath). A forwarder until stage 69
// (its place, its id and its title are the list's).
internal sealed class ClearAreaQuest(QuestId id, AreaId area, int minimumLevel, MonsterId giver, MonsterId? boss = null, string? superUnique = null) : IQuest
{
    public QuestId Id => id;

    public int MinimumLevel => minimumLevel;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    // The giver has the reward once the goal is met (Tyrael's two skill points for Izual, Atma's for Radament).
    public MonsterId[] RewardGivers => [giver];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);

    // The quest made anew round the bot asking (it keeps nothing of its own): Acts 1, 2, 4 and 5's by its class, the others by the shape.
    private D2Dotnet.Automation.Quests.ClearAreaQuest RunOf(Bot bot) => id switch
    {
        QuestId.Act1DenOfEvil => new D2Dotnet.Automation.Quests.Act1.DenOfEvil(bot.QuestServices, bot),
        QuestId.Act1SistersBurialGrounds => new D2Dotnet.Automation.Quests.Act1.SistersBurialGrounds(bot.QuestServices, bot),
        QuestId.Act1TheForgottenTower => new D2Dotnet.Automation.Quests.Act1.ForgottenTower(bot.QuestServices, bot),
        QuestId.Act1SistersToTheSlaughter => new D2Dotnet.Automation.Quests.Act1.SistersToTheSlaughter(bot.QuestServices, bot),
        QuestId.Act2RadamentsLair => new D2Dotnet.Automation.Quests.Act2.RadamentsLair(bot.QuestServices, bot),
        QuestId.Act4TheFallenAngel => new D2Dotnet.Automation.Quests.Act4.TheFallenAngel(bot.QuestServices, bot),
        QuestId.Act5SiegeOnHarrogath => new D2Dotnet.Automation.Quests.Act5.SiegeOnHarrogath(bot.QuestServices, bot),
        _ => new D2Dotnet.Automation.Quests.ClearAreaQuest(bot.QuestServices, bot, id, area, minimumLevel, giver, boss, superUnique),
    };
}

/// <summary>What the forwarders of the moved quests share (stage 54).</summary>
internal static class MovedQuests
{
    /// <summary>The goal runner's context, as the forwarders of stage 52 made it.</summary>
    public static ActivityContext Context => new(BotDiagnostics.Reporter);
}

/// <summary>The Search for Cain: see the library's <see cref="D2Dotnet.Automation.Quests.Act1.SearchForCain"/>.</summary>
// Stage 54 of docs/architecture.md: moved verbatim to the library's Quests.Act1.SearchForCain. A forwarder until stage 69.
internal sealed class SearchForCainQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act1.SearchForCain RunOf(Bot bot) => new(bot.QuestServices, bot, BotStores.QuestProgress);

    public QuestId Id => QuestId.Act1TheSearchForCain;

    // "Visit Cain and Akara in the Rogue Encampment": Akara gives the reward.
    public MonsterId[] RewardGivers => [MonsterId.Akara];

    public int MinimumLevel => Bot.DeadlyBelowLevel;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);

    /// <summary>Goes to Tristram through the Cairn Stones' portal (opening it when it is not open): for Tristram runs.</summary>
    public static Task EnterTristramAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).EnterTristramAsync(cancellationToken);
}

/// <summary>Tools of the Trade: see the library's <see cref="D2Dotnet.Automation.Quests.Act1.ToolsOfTheTrade"/>.</summary>
// Stage 54 of docs/architecture.md: moved to the library's Quests.Act1.ToolsOfTheTrade, on QuestSteps' FetchFrom and
// DeliverTo. A forwarder until stage 69.
internal sealed class ToolsOfTheTradeQuest : IQuest
{
    public QuestId Id => QuestId.Act1ToolsOfTheTrade;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act1.ToolsOfTheTrade(bot.QuestServices).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act1.ToolsOfTheTrade(bot.QuestServices).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>To the next act once its last quest is done: see the library's <see cref="D2Dotnet.Automation.Quests.TravelEast"/>.</summary>
// Stage 54 of docs/architecture.md: moved verbatim to the library's Quests.TravelEast. A forwarder until stage 69 (its
// place, its id and its title are the list's; LegacyQuestActivity still knows it by its type).
internal sealed class TravelEastQuest(QuestId after, MonsterId guide, AreaId nextTown) : IQuest
{
    public string Title => $"To {nextTown} with {guide}";

    // Logged and counted as the quest whose end it follows.
    public QuestId Id => after;

    public int MinimumLevel => 1;

    private D2Dotnet.Automation.Quests.TravelEast RunOf(Bot bot) => new(bot.QuestServices, bot, after, guide, nextTown);

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>
/// An old quest as an activity the goal runner chooses (stage 51 of docs/architecture.md): its checks and its run, with
/// the bot. Ready at all times (the quests have no readiness of their own yet); one adapter a quest, so the runner's "the
/// same quest again" holds. Goes when the quests move into the library (stages 54 to 58).
/// </summary>
// (Stage 52: an IQuestActivity, so the library's EscalatingLevelPolicy counts by its quest and asks the guide's level
// for it, as QuestRunner did by IQuest.Id, the way on to the next act left out as before; the gold farming is an
// IFundsActivity, which the selector puts first while a purchase waits for gold.)
internal class LegacyQuestActivity(IQuest quest, Bot bot) : IQuestActivity
{
    /// <summary>The quest as an activity: the gold farming as the activity that answers requests for gold.</summary>
    public static LegacyQuestActivity Of(IQuest quest, Bot bot) =>
        quest is GoldFarmQuest ? new LegacyFundsActivity(quest, bot) : new LegacyQuestActivity(quest, bot);

    /// <summary>The quest.</summary>
    public IQuest Quest => quest;

    QuestId IQuestActivity.Quest => quest.Id;

    public bool WaitsForGuideLevel => quest is not (TravelEastQuest or HellGateQuest);

    public string Title => quest.Title;

    public string LogName => quest.Id.ToString();

    public bool IsDone(ActivityContext context) => quest.IsDone(bot);

    public Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

    public int MinimumLevel(ActivityContext context) => quest.MinimumLevel;

    public IReadOnlyList<MonsterId> RewardGivers => quest.RewardGivers;

    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => quest.RunAsync(bot, cancellationToken);
}

/// <summary>The gold farming as an activity: put first while a purchase waits for gold (stage 52).</summary>
internal sealed class LegacyFundsActivity(IQuest quest, Bot bot) : LegacyQuestActivity(quest, bot), D2Dotnet.Automation.Farming.IFundsActivity;

/// <summary>Every quest the bot knows, in its order (stage 51: the goal the runner runs, a difficulty at a time).</summary>
internal sealed class LegacyQuestGoal(IReadOnlyList<LegacyQuestActivity> activities) : IGoal
{
    public string Name => "Every quest the bot knows";

    public bool IsAchieved(ActivityContext context) => activities.All(a => a.IsDone(context));

    public IEnumerable<IActivity> Candidates(ActivityContext context) => activities;
}

/// <summary>The quests in the order the bot does them; it runs the first one that is not done.</summary>
// Stage 51 of docs/architecture.md: the loop of Run and NextAlive moved verbatim to the library's Goals.GoalRunner, the
// catch ladder to its interrupt handlers, Next to its PriorityActivitySelector; Run forwards to it a difficulty at a time.
// What the loop did round each try that has not moved yet is this class's, through the ILegacyGoalRunner seam, and the
// level wanted (the guide's boss level, the beatings, the hard tries) through IRequiredLevelPolicy, until stage 52.
// Stage 52: the level wanted moved verbatim to the library's Goals.EscalatingLevelPolicy, the levelling (LevelUp,
// GuideAreas, BestLevellingAreas, EasierElsewhere and the too-hard memory) to Activities.LevellingActivity,
// LevellingAreaSelector and AreaDifficultyMemory, which read the world through the ILegacyLevelling seam this class
// implements; the selector reads the gold farming's requests (GoldFarmQuest.Funds) instead of asking twice over.
internal sealed class QuestRunner : ILegacyGoalRunner, ILegacyLevelling
{
    private readonly Bot bot;
    private readonly GameUi ui;
    private readonly LegacyQuestGoal _goal;
    private readonly ActivityContext _context;
    private readonly GoalRunner _runner;
    private readonly LevellingAreaSelector _areas;
    private readonly LevellingActivity _levelling;

    public QuestRunner(Bot bot)
    {
        this.bot = bot;
        ui = bot.NewUi();
        _goal = new LegacyQuestGoal(Activities(bot));
        _context = new ActivityContext(BotDiagnostics.Reporter);
        var memory = new AreaDifficultyMemory(BotStores.TooHardToLevel);
        _areas = new LevellingAreaSelector(this, bot.Data, GuideLevellingPlan.Instance, memory);
        _levelling = new LevellingActivity(this, _areas, memory, new BotLogger<LevellingActivity>());
        var levels = new EscalatingLevelPolicy(this, bot.Data, GuideLevellingPlan.Instance, _levelling, memory, logger: new BotLogger<EscalatingLevelPolicy>());
        _runner = new GoalRunner(new PriorityActivitySelector(GoldFarmQuest.Funds),
            GoalRunner.DefaultHandlers(this, levels, new BotLogger<NeedTownInterruptHandler>(), new BotLogger<StuckInterruptHandler>()),
            new UnexpectedErrorHandler(this, logger: new BotLogger<UnexpectedErrorHandler>()),
            levels, BotDiagnostics.Reporter, this, new BotLogger<GoalRunner>());
    }

    private D2Dotnet.Automation.GameAgent? _agent;

    /// <summary>
    /// The library's easy methods (stage 59) round this bot: the library's catalogue of quests (Act 1 to 5, made once for
    /// the agent), run by this runner, so a script's activity gets the town chores before it and the same interrupt handlers.
    /// </summary>
    public D2Dotnet.Automation.GameAgent Agent => _agent ??= new D2Dotnet.Automation.GameAgent(bot.QuestServices, bot,
        D2Dotnet.Automation.Quests.QuestCatalog.Build(bot.QuestServices, bot, BotStores.QuestProgress, bot.Items, bot.Movement, bot.Mobilities),
        _runner, _context, bot, bot.Runewords, bot.RunewordCrafter);

    /// <summary>The quests as the goal runner's activities, in their order.</summary>
    public static List<LegacyQuestActivity> Activities(Bot bot) => Quests.Select(q => LegacyQuestActivity.Of(q, bot)).ToList();

    public static IReadOnlyList<IQuest> Quests { get; } =
    [
        // Broke (below 1,000 gold past level 10): gold farmed to 10,000 before anything else.
        new GoldFarmQuest(),
        new ClearAreaQuest(QuestId.Act1DenOfEvil, AreaId.DenOfEvil, minimumLevel: 3, MonsterId.Akara),
        new RespecQuest(),
        // Countess runs (three at a time) for a runeword worth having whose missing runes she drops often.
        new CountessRunesQuest(),
        // A Sorceress's Leaf staff (Tir and Ral in a 2-socket staff) from level 19.
        new ClearAreaQuest(QuestId.Act1SistersBurialGrounds, AreaId.BurialGrounds, minimumLevel: 7, MonsterId.Kashya, MonsterId.BloodRaven),
        new SearchForCainQuest(),
        new ClearAreaQuest(QuestId.Act1TheForgottenTower, AreaId.TowerCellarLevel5, minimumLevel: 10, MonsterId.Akara, superUnique: "TheCountess"),
        new ToolsOfTheTradeQuest(),
        new ClearAreaQuest(QuestId.Act1SistersToTheSlaughter, AreaId.CatacombsLevel4, minimumLevel: 1, MonsterId.Akara, MonsterId.Andariel),
        new RewardsQuest(ActId.Act1),
        new WaypointsQuest(ActId.Act1),
        new TravelEastQuest(QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein),

        // Act 2: Radament (a skill point: his Book of Skill read), the three pieces of the Horadric Staff and the staff,
        // the Summoner (and with him the Canyon of the Magi), the true tomb and Duriel, then by boat to Act 3.
        new ClearAreaQuest(QuestId.Act2RadamentsLair, AreaId.SewersLevel3Act2, minimumLevel: 1, MonsterId.Atma, MonsterId.Radament),
        // (Stage 55: the fetches are the library's Quests.Act2 classes, each with its area, container and done rule: the
        // Horadric Cube from the Halls of the Dead 3 until carried; the Staff of Kings from the Maggot Lair 3 and the Amulet
        // of the Viper from the Claw Viper Temple 2 until carried or the staff is made or used.)
        new FetchQuestItem(QuestId.Act2TheHoradricStaff, ItemId.HoradricCube),
        new FetchQuestItem(QuestId.Act2TheHoradricStaff, ItemId.StaffOfKings),
        new FetchQuestItem(QuestId.Act2TaintedSun, ItemId.AmuletOfTheViper),
        new TransmuteStaffQuest(),
        new SummonerQuest(),
        new SevenTombsQuest(),
        new RewardsQuest(ActId.Act2),
        new WaypointsQuest(ActId.Act2),
        new TravelEastQuest(QuestId.Act2TheSevenTombs, MonsterId.Meshif, AreaId.KurastDocks),

        // Act 3, every quest: Khalim's Will (his eye, brain and heart from their chests, his flail from the High Council at
        // Travincal, transmuted), the Gidbinn to Ormus, Lam Esen's Tome to Alkor, the Golden Bird (a Jade Figurine to
        // Meshif, the bird to Alkor, his Potion of Life drunk), the council dead (the Blackened Temple), the Compelling Orb
        // smashed with the will, Mephisto in the Durance of Hate, and his Hell Gate to Act 4.
        new KhalimPartQuest(AreaId.SpiderCavern, ItemId.KhalimsEye),
        new KhalimPartQuest(AreaId.FlayerDungeonLevel3, ItemId.KhalimsBrain),
        new KhalimPartQuest(AreaId.SewersLevel2Act3, ItemId.KhalimsHeart),
        new GidbinnQuest(),
        new LamEsensTomeQuest(),
        new GoldenBirdQuest(),
        new KhalimsFlailQuest(),
        new BlackenedTempleQuest(),
        new TransmuteWillQuest(),
        new CompellingOrbQuest(),
        new MephistoQuest(),
        new RewardsQuest(ActId.Act3),
        new WaypointsQuest(ActId.Act3),
        new HellGateQuest(),

        // Act 4, every quest: Izual in the Plains of Despair (Tyrael's two skill points), the Hellforge (Mephisto's
        // Soulstone smashed), the seals of the Chaos Sanctuary and Diablo, then Tyrael's way to Harrogath.
        new ClearAreaQuest(QuestId.Act4TheFallenAngel, AreaId.PlainsOfDespair, minimumLevel: 1, MonsterId.Tyrael2, MonsterId.Izual),
        new HellForgeQuest(),
        new TerrorsEndQuest(),
        new RewardsQuest(ActId.Act4),
        new WaypointsQuest(ActId.Act4),
        new TravelEastQuest(QuestId.Act4TerrorsEnd, MonsterId.Tyrael2, AreaId.Harrogath),

        // Act 5, every quest: Shenk in the Bloody Foothills (Larzuk's socket), the barbarians freed in the Frigid
        // Highlands (Qual-Kehk's runes), Anya thawed (Malah's Scroll of Resistance), Nihlathak (Anya's personalizing),
        // the Ancients on Arreat Summit, and Baal.
        // Shenk the Overseer is "Siege Boss" in superuniques.txt (by "Shenk the Overseer" the name matched none, and Dac Farren,
        // the level's other super unique, was taken for him).
        new ClearAreaQuest(QuestId.Act5SiegeOnHarrogath, AreaId.BloodyFoothills, minimumLevel: 1, MonsterId.Larzuk, superUnique: "Siege Boss"),
        new RescueOnMountArreatQuest(),
        new PrisonOfIceQuest(),
        new BetrayalOfHarrogathQuest(),
        new RiteOfPassageQuest(),
        new RewardsQuest(ActId.Act5),
        new WaypointsQuest(ActId.Act5),
        new EveOfDestructionQuest(),
    ];

    // A Book of Skill (Radament's) carried: read (a right click in the inventory), for its skill point.
    private async Task ReadBooksAsync(CancellationToken cancellationToken)
    {
        bot.QuestItems.UnionWith([ItemId.BookOfSkill, ItemId.HoradricCube, ItemId.StaffOfKings, ItemId.AmuletOfTheViper, ItemId.HoradricStaff,
            ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart, ItemId.KhalimsFlail, ItemId.KhalimsWill, ItemId.ScrollOfResistance]);
        // (And Malah's Scroll of Resistance: +10 to every resistance.)
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory
                && i.Class is ItemId.BookOfSkill or ItemId.ScrollOfResistance) is not { } book)
            return;
        Bot.Log($"Reading the {book.Class}.");
        await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
        ui.ClickRightPanel(InventoryPanel.CentreOf(book), right: true);
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(800), "QuestRunner.ReadBooks", cancellationToken);
        await InventoryPanel.CloseAsync(bot, cancellationToken: cancellationToken);
    }

    private bool _statesLogged;

    // What the input hook had blocked when last logged.
    private BlockedCalls _blockedLogged;

    // Rewards already asked for in this run: each is asked for once.
    private readonly HashSet<QuestId> _rewardsAsked = [];

    /// <summary>Talks to the givers of the rewards the quest log says are waiting (in town only).</summary>
    private async Task CollectRewardsAsync(CancellationToken cancellationToken)
    {
        if (bot.Player().Area != bot.Town)
            return;
        foreach (var quest in Quests)
        {
            var status = bot.Reader.ReadQuests().GetValueOrDefault(quest.Id);
            // (Only the givers of this town: a reward left in an earlier act waits for a trip back there.)
            if (quest.RewardGivers.Length == 0 || (status & QuestStatus.RewardPending) == 0 || quest.Id.Act() != bot.Act.Act
                || !_rewardsAsked.Add(quest.Id))
                continue;
            Bot.Log($"{quest.Id}: the reward is waiting ({status}); talking to {string.Join(", ", quest.RewardGivers)}.");
            foreach (var giver in quest.RewardGivers)
                await bot.TalkToAsync(giver, speech: 5, cancellationToken: cancellationToken);
            bot.ProofQuestLog($"{quest.Id} reward");
        }
    }

    // (Stage 52: moved verbatim to the library's LevellingAreaSelector; a forwarder for Program.cs's look until stage 69.)
    internal List<AreaId> GuideAreas(int characterLevel) => _areas.GuideAreas(characterLevel);

    /// <summary>The first quest that is not done, or null when every quest the bot knows is.</summary>
    // (Stage 51: the selector's, PriorityActivitySelector, which asks twice over as this did; NextAlive and the error count
    // went to the GoalRunner.)
    public IQuest? Next() => (_runner.Next(_goal, _context)?.Activity as LegacyQuestActivity)?.Quest;

    // ---- The goal runner's seam (stage 51): QuestRunner.Run's loop body round each try, moved here verbatim ----

    // (Stage 59: by the activity, not the old quest it adapts, so the GameAgent's library activities run through the same
    // runner: the same title, the same gold farming, the same id in the pictures' names for every adapted quest.)
    private static string IdOf(IActivity activity) => activity is IQuestActivity quest ? quest.Quest.ToString() : activity.LogName;

    int? ILegacyGoalRunner.ReadLevel() => bot.Reader.ReadMainPlayer()?.Level;

    int ILegacyGoalRunner.Level() => bot.Player().Level;

    void ILegacyGoalRunner.Trying(IActivity activity)
    {
        // (The overlay's panel names it at its top: stage 68, the ActivityStarted its CharacterPanel takes, was Overlay.Quest.)
        BotDiagnostics.Events.Publish(new D2Dotnet.Automation.Diagnostics.ActivityStarted(activity.Title));
        // Gold farming: no potions bought or drunk, its town chores included.
        bot.NoPotions = activity is D2Dotnet.Automation.Farming.IFundsActivity;
        if (bot.Hook?.Blocked is { } blocked && blocked != _blockedLogged)
        {
            _blockedLogged = blocked;
            Bot.Log($"Input hook: the game asked {blocked.CursorMoves} times to move the cursor, {blocked.CursorClips} to clip it, {blocked.FocusGrabs} to take the focus; all blocked.");
        }
    }

    async Task ILegacyGoalRunner.PrepareAsync(IActivity activity, bool choresDone, CancellationToken cancellationToken)
    {
        if (!_calibrated)
        {
            await bot.CloseDialogAsync(cancellationToken: cancellationToken); // a dialog or shop left open by an earlier run
            bot.Calibrate();
            _calibrated = true;
        }

        // Hurt out in the field (a stopped run): a new game.
        if (bot.Player() is { LifePercent: { } hurtLife } hurt && hurtLife < bot.LeaveBelow && hurt.Area != bot.Town)
            throw new LowLife($"Life is at {hurt.LifePercent}%.");
        // A run that starts out in the field (the bot started again mid-game): to town first, so the town chores
        // look at what any quest needs before it, as they do in a new game (which starts in town) and on every
        // later quest. Run2592, started again in the Pit mid gold farming, went from there straight to Khalim's
        // Will with no mercenary (the chores' "Gold farming first: a mercenary" went with the old process) and
        // died at the High Council 8 s into Travincal.
        // With no tome or scroll, or a portal that does not take her, the way the act gives (a waypoint, the walk,
        // else a new game, which starts in town); checked done only once she is there, so a retreat or a death on
        // the way checks again.
        if (!_startChecked)
        {
            var startArea = bot.Player().Area;
            if (startArea != bot.Town && !await bot.TownPortalHomeAsync("started out of town: to town for the chores first", cancellationToken: cancellationToken))
            {
                Bot.Log($"Started out of town in {startArea}, and no town portal took her: to {bot.Town} by waypoint or on foot for the town chores first.");
                await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            }
            if (bot.Player().Area != startArea)
                Bot.Log($"Started out of town: in {bot.Player().Area} for the town chores first.");
            _startChecked = bot.Player().Area == bot.Town;
        }
        if (bot.Player().Area == bot.Town)
        {
            await bot.PickUpCorpseAsync(cancellationToken: cancellationToken); // a corpse a new game brought to town
            bot.RememberTown();
        }

        if (!_statesLogged)
        {
            _statesLogged = true;
            var states = bot.Reader.ReadQuests();
            Bot.Log("Quest log: " + string.Join(", ", Enum.GetValues<QuestId>().Select(q => $"{q} {states.GetValueOrDefault(q)}")) + ".");
            // How long the reads the fight repeats take (a slow one delays every reaction).
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
                bot.Reader.ReadMonsters();
            var monstersMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (var i = 0; i < 20; i++)
                bot.GridHere();
            var gridMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (var i = 0; i < 20; i++)
                bot.Player();
            var playerMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            bot.Proof("timing", log: false);
            var proofMs = watch.Elapsed.TotalMilliseconds;
            Bot.Log($"Timings: ReadMonsters {monstersMs:F1} ms, GridHere {gridMs:F1} ms, Player {playerMs:F1} ms, a screenshot {proofMs:F0} ms ({bot.Reader.ReadMonsters().Count} monsters).");
            var me = bot.Player();
            Bot.Log($"Level {me.Level}: strength {me.BaseStats.GetValue(StatId.Strength)}, dexterity {me.BaseStats.GetValue(StatId.Dexterity)}, "
                    + $"vitality {me.BaseStats.GetValue(StatId.Vitality)}, energy {me.BaseStats.GetValue(StatId.Energy)}; life {me.GetStat(StatId.MaxLife)}, "
                    + $"mana {me.GetStat(StatId.MaxMana)}; resistances fire {me.GetStat(StatId.FireResist) ?? 0}, cold {me.GetStat(StatId.ColdResist) ?? 0}, "
                    + $"lightning {me.GetStat(StatId.LightningResist) ?? 0}, poison {me.GetStat(StatId.PoisonResist) ?? 0}; "
                    + $"faster cast rate {me.GetStat(StatId.FasterCastRate) ?? 0}.");
            Bot.Log("Skills: " + string.Join(", ", bot.Player().Skills.Where(k => k.Value.Level > 0)
                .OrderByDescending(k => k.Value.Level).Select(k => $"{k.Key} {k.Value.Level}")) + ".");
            Bot.Log("Waypoints missing: " + string.Join(", ", Enum.GetValues<ActId>().Where(bot.HasBeenInAct)
                .SelectMany(a => bot.WaypointsOf(a)).Where(w => !bot.HasWaypoint(bot.Player(), w))) + ".");
        }
        await bot.HealInTownAsync(cancellationToken: cancellationToken);
        await CharacterBuild.SpendPointsAsync(bot, ui, cancellationToken: cancellationToken);
        await bot.Hotkeys.EnsureBoundAsync(ClassCombat.SkillsToBind(bot), cancellationToken: cancellationToken);
        await CollectRewardsAsync(cancellationToken: cancellationToken);
        await ReadBooksAsync(cancellationToken: cancellationToken);
        if (bot.Player().Area == bot.Town && !choresDone)
            await bot.VisitTownAsync(bot.QuickReturn ? D2Dotnet.Automation.Activities.TownVisitProfile.Quick : D2Dotnet.Automation.Activities.TownVisitProfile.Full, ui, cancellationToken: cancellationToken);
        bot.QuickReturn = false;
    }

    async Task ILegacyGoalRunner.LevelUpAsync(int level, CancellationToken cancellationToken) => await _levelling.LevelUpAsync(level, cancellationToken: cancellationToken);

    void ILegacyGoalRunner.Starting(IActivity activity)
    {
        bot.Proof($"{IdOf(activity)} start");
        // (The overlay's panel names it at its top: stage 68, the ActivityStarted its CharacterPanel takes, was Overlay.Quest.)
        BotDiagnostics.Events.Publish(new D2Dotnet.Automation.Diagnostics.ActivityStarted(activity.Title));
        _levelling.ActivityStarting();
    }

    void ILegacyGoalRunner.Completed(IActivity activity) => bot.ProofQuestLog($"{IdOf(activity)} done");

    async Task ILegacyGoalRunner.ExitAndRetryAsync(string reason, CancellationToken cancellationToken) => await bot.ExitAndRetryAsync(reason, cancellationToken: cancellationToken);

    async Task ILegacyGoalRunner.RetreatAsync(string reason, CancellationToken cancellationToken) => await bot.RetreatAsync(reason, cancellationToken: cancellationToken);

    async Task ILegacyGoalRunner.RespawnAsync(Died death, CancellationToken cancellationToken) => await bot.RespawnAsync(death, cancellationToken: cancellationToken);

    void ILegacyGoalRunner.ClearWalkBlocks() => bot.GridHere().ClearBlocks();

    void ILegacyGoalRunner.Screenshot(string reason) => bot.Screenshot(reason);

    // ---- The levelling's seam (stage 52): the world LevellingActivity, LevellingAreaSelector and EscalatingLevelPolicy read ----

    D2Dotnet.Maps.GeneratedAct ILegacyLevelling.Act => bot.Act;

    AreaId ILegacyLevelling.Town => bot.Town;

    MainPlayer ILegacyLevelling.Player() => bot.Player();

    MainPlayer? ILegacyLevelling.ReadPlayer() => bot.Reader.ReadMainPlayer();

    IReadOnlyList<Monster> ILegacyLevelling.ReadMonsters() => bot.Reader.ReadMonsters();

    bool ILegacyLevelling.HasWaypoint(MainPlayer player, AreaId area) => bot.HasWaypoint(player, area);

    bool ILegacyLevelling.HasBeenInAct(ActId act) => bot.HasBeenInAct(act);

    // The quest list's checks as GuideAreas and PalaceOpen asked them.
    bool ILegacyLevelling.QuestDone(QuestId quest) => quest switch
    {
        QuestId.Act1TheSearchForCain => Quests.OfType<SearchForCainQuest>().First().IsDone(bot),
        QuestId.Act5EveOfDestruction => Quests.OfType<EveOfDestructionQuest>().All(q => q.IsDone(bot)),
        _ => Quests.Any(q => q.Id == quest && q.IsDone(bot)),
    };

    bool ILegacyLevelling.IsAvoided(AreaId area) => bot.IsAvoided(area);

    async Task ILegacyLevelling.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken) => await bot.TravelToAsync(area, fight, cancellationToken: cancellationToken);

    async Task ILegacyLevelling.EnterTristramAsync(CancellationToken cancellationToken) => await SearchForCainQuest.EnterTristramAsync(bot, cancellationToken: cancellationToken);

    async Task ILegacyLevelling.ExploreLevelAsync(Func<bool>? until, CancellationToken cancellationToken) => await bot.ExploreLevelAsync(until, cancellationToken: cancellationToken);

    async Task ILegacyLevelling.RetreatAsync(string reason, CancellationToken cancellationToken) => await bot.RetreatAsync(reason, cancellationToken: cancellationToken);

    void ILegacyLevelling.ForgetPortal() => bot.ForgetPortal();

    Task ILegacyLevelling.NewGameAsync(CancellationToken cancellationToken) => bot.Session.NewGameAsync(cancellationToken: cancellationToken);

    async Task ILegacyLevelling.SpendPointsAsync(CancellationToken cancellationToken) => await CharacterBuild.SpendPointsAsync(bot, ui, cancellationToken: cancellationToken);

    // Whether the bot's place on the screen was measured in this run (a difficulty's), and whether the run's start out of
    // town was looked at (Prepare): QuestRunner.Run's locals, set again at each difficulty's run.
    private bool _calibrated;
    private bool _startChecked;

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        _calibrated = false;
        _startChecked = false;
        await _runner.RunAsync(_goal, _context, cancellationToken: cancellationToken);

        await CollectRewardsAsync(cancellationToken: cancellationToken);
        Bot.Log($"Every quest the bot knows is done ({string.Join(", ", Quests.Select(q => q.Id))}).");

        // The difficulty's end: Tyrael and his red portal, then the next difficulty (Normal, Nightmare, Hell), from its
        // first quest. (Stage 58: the library's Quests.Act5.NextDifficulty, moved verbatim; Hell's end returns.)
        if (!await new D2Dotnet.Automation.Quests.Act5.NextDifficulty(bot.QuestServices, bot, Activities(bot)).AdvanceAsync(cancellationToken))
            return;
        await RunAsync(cancellationToken: cancellationToken);
    }
}

/// <summary>A boss fought until dead.</summary>
// (Stage 36 of docs/architecture.md: Boss.Fight is the library's Combat.BossFighter with its PlainBossTactic and, in an act
// boss's level, PortalFirstBossTactic, moved verbatim and built in Bot.Combat.cs; a forwarder until stage 69.)
internal static class Boss
{
    /// <summary>
    /// The boss (in sight) fought until dead: a fight ends when it is out of sight a moment (Andariel's "lost after
    /// 0.9 s"), so back to where it was last seen, and again; in an act boss's level with her own town portal standing.
    /// False when it is still alive (or never seen).
    /// </summary>
    public static Task<bool> FightAsync(Bot bot, Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) => bot.Bosses.FightAsync(isBoss, name, cancellationToken: cancellationToken);
}

/// <summary>
/// Every waypoint of the act activated before going on to the next act: see the library's
/// <see cref="D2Dotnet.Automation.Activities.CollectWaypointsActivity"/>.
/// </summary>
// Stage 54 of docs/architecture.md: moved verbatim to the library's Activities.CollectWaypointsActivity; the waypoints that
// could not be activated in the run stay here (the quest's field was). A forwarder until stage 69.
internal sealed class WaypointsQuest(ActId act) : IQuest
{
    public string Title => $"{act}: every waypoint";

    // A waypoint that could not be activated in this run: not tried again (the quest would never end).
    private readonly HashSet<AreaId> _failed = [];

    // Logged as the act's last quest.
    public QuestId Id => Enum.GetValues<QuestId>().Last(q => q.Act() == act);

    public int MinimumLevel => 1;

    private CollectWaypointsActivity RunOf(Bot bot) => new(bot.QuestServices, bot, act, _failed);

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>
/// The Den of Evil's reward used once: Akara resets every stat and skill point (see the library's
/// <see cref="RespecActivity"/>).
/// </summary>
// Stage 54 of docs/architecture.md: moved verbatim to the library's Activities.RespecActivity. A forwarder until stage 69.
internal sealed class RespecQuest : IQuest
{
    public string Title => "Respec at Akara";

    public QuestId Id => QuestId.Act1DenOfEvil;

    public int MinimumLevel => 1;

    private static RespecActivity RunOf(Bot bot) => new(bot.QuestServices, bot, BotStores.QuestProgress);

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    /// <summary>True when her build asks for the reset now (see <see cref="RespecActivity.Wanted"/>).</summary>
    internal static bool Wanted(D2Dotnet.Automation.Characters.CharacterProfile profile, MainPlayer player, Difficulty difficulty, Func<QuestId, bool> completed) =>
        RespecActivity.Wanted(profile, player, difficulty, completed);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}
