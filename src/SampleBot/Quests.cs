using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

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
    private readonly IGoal _goal;
    private readonly ActivityContext _context;
    private readonly GoalRunner _runner;
    private readonly LevellingAreaSelector _areas;
    private readonly LevellingActivity _levelling;

    public QuestRunner(Bot bot)
    {
        this.bot = bot;
        ui = bot.NewUi();
        _context = new ActivityContext(BotDiagnostics.Reporter);
        Catalog = QuestCatalog.Build(bot.QuestServices, bot, BotStores.QuestProgress, bot.Items, bot.Movement, bot.Mobilities);
        // Broke (below 1,000 gold past level 10): gold farmed before anything else. Countess runs (three at a time) for a
        // runeword worth having whose missing runes she drops often, right after Akara's respec.
        var goldFarm = new GoldFarmRun(bot, bot.Data, bot.Funds,
            new GoldFarmOptions { StartBelow = GoldStartBelow, StopAt = GoldFarmOptions.DefaultStopAt, FromLevel = GoldFromLevel },
            new BotLogger<GoldFarmRun>());
        var countess = new BossRun(bot, Clock, BossRuns.CountessForRunewordRunes, CountessState, new BossRunOptions { MinimumLevel = 12 },
            new BotLogger<BossRun>());
        PlacedActivity[] extras = [PlacedActivity.First(goldFarm), PlacedActivity.AfterActivity(countess, a => a is RespecActivity)];
        _goal = Goals.CompleteDifficulty(QuestScope.AllQuests, Catalog, extras);
        _activities = PlacedActivity.Place(Catalog.All, extras);
        var memory = new AreaDifficultyMemory(BotStores.TooHardToLevel);
        _areas = new LevellingAreaSelector(this, bot.Data, GuideLevellingPlan.Instance, memory);
        _levelling = new LevellingActivity(this, _areas, memory, new BotLogger<LevellingActivity>());
        var levels = new EscalatingLevelPolicy(this, bot.Data, GuideLevellingPlan.Instance, _levelling, memory, logger: new BotLogger<EscalatingLevelPolicy>());
        _runner = new GoalRunner(new PriorityActivitySelector(bot.Funds),
            GoalRunner.DefaultHandlers(this, levels, new BotLogger<NeedTownInterruptHandler>(), new BotLogger<StuckInterruptHandler>()),
            new UnexpectedErrorHandler(this, logger: new BotLogger<UnexpectedErrorHandler>()),
            levels, BotDiagnostics.Reporter, this, new BotLogger<GoalRunner>());
    }

    private D2Dotnet.Automation.GameAgent? _agent;

    /// <summary>
    /// The library's easy methods (stage 59) round this bot: the library's catalogue of quests (Act 1 to 5, made once for
    /// the agent), run by this runner, so a script's activity gets the town chores before it and the same interrupt handlers.
    /// </summary>
    // (Stage 69: the catalogue is the run's own, made once.)
    public D2Dotnet.Automation.GameAgent Agent => _agent ??= new D2Dotnet.Automation.GameAgent(bot.QuestServices, bot, Catalog,
        _runner, _context, bot, bot.Runewords, bot.RunewordCrafter);

    /// <summary>
    /// Every quest the bot knows, in its order, as the goal runner's activities: the library's catalogue (Act 1 to 5, the
    /// rewards, the waypoints and the way on to the next act among them) with the gold farming first and the Countess runs
    /// right after Akara's respec.
    /// </summary>
    // (Stage 69 of docs/architecture.md: the quest list of IQuest forwarders (Quests, QuestsAct2 to QuestsAct5, RewardsQuest,
    // GoldFarmQuest, CountessRunesQuest) went: its quests were the library's, made anew round the bot at each ask; the list
    // is now the library's QuestCatalog and Goals.CompleteDifficulty with the two placed beside it, each made once. The
    // DecisionGoldenTests' QuestRunner golden file pins the list and the picks.)
    public IReadOnlyList<IActivity> Activities => _activities;

    /// <summary>The library's catalogue of the quests (shared with the <see cref="Agent"/>).</summary>
    public QuestCatalog Catalog { get; }

    /// <summary>What the Countess runs keep between them (the runs left, the next round, the target).</summary>
    public BossRunState CountessState { get; } = new();

    // Broke (below 1,000 gold past level 10): gold farmed to 5,000 before anything else (quests, rewards, waypoints, the Leaf
    // staff); then played on until it falls below that again. (5,000, not 50,000: the user's call; the Leaf staff costs
    // about 1,000.) (Stage 69: GoldFarmQuest's constants.)
    private const int GoldStartBelow = 1_000, GoldFromLevel = 11;

    private readonly IReadOnlyList<IActivity> _activities;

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
        await bot.InventoryUi.OpenAsync(cancellationToken: cancellationToken);
        ui.ClickRightPanel(bot.InventoryUi.CentreOf(book), right: true);
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(800), "QuestRunner.ReadBooks", cancellationToken);
        await bot.InventoryUi.CloseAsync(cancellationToken: cancellationToken);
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
        // (Stage 69: the activities that count by a quest, as the old list's quests all did.)
        foreach (var quest in _activities.OfType<IQuestActivity>())
        {
            var status = bot.Reader.ReadQuests().GetValueOrDefault(quest.Quest);
            // (Only the givers of this town: a reward left in an earlier act waits for a trip back there.)
            if (quest.RewardGivers.Count == 0 || (status & QuestStatus.RewardPending) == 0 || quest.Quest.Act() != bot.Act.Act
                || !_rewardsAsked.Add(quest.Quest))
                continue;
            Bot.Log($"{quest.Quest}: the reward is waiting ({status}); talking to {string.Join(", ", quest.RewardGivers)}.");
            foreach (var giver in quest.RewardGivers)
                await bot.TalkToAsync(giver, speech: 5, cancellationToken: cancellationToken);
            bot.ProofQuestLog($"{quest.Quest} reward");
        }
    }

    // (Stage 52: moved verbatim to the library's LevellingAreaSelector; a forwarder for Program.cs's look until stage 69.)
    internal List<AreaId> GuideAreas(int characterLevel) => _areas.GuideAreas(characterLevel);

    /// <summary>The first quest that is not done, or null when every quest the bot knows is.</summary>
    // (Stage 51: the selector's, PriorityActivitySelector, which asks twice over as this did; NextAlive and the error count
    // went to the GoalRunner.)
    public IActivity? Next() => _runner.Next(_goal, _context)?.Activity;

    /// <summary>The quest an activity counts by (an <see cref="IQuestActivity"/>'s), else its log name: for the log and --plan.</summary>
    public static string IdOf(IActivity activity) => activity is IQuestActivity quest ? quest.Quest.ToString() : activity.LogName;

    // ---- The goal runner's seam (stage 51): QuestRunner.Run's loop body round each try, moved here verbatim ----

    // (Stage 59: by the activity, not the old quest it adapts, so the GameAgent's library activities run through the same
    // runner: the same title, the same gold farming, the same id in the pictures' names for every adapted quest.)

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
        await bot.Hotkeys.EnsureBoundAsync(D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(bot.Profile, bot.Movement.RequiredSkills), cancellationToken: cancellationToken);
        await CollectRewardsAsync(cancellationToken: cancellationToken);
        await ReadBooksAsync(cancellationToken: cancellationToken);
        if (bot.Player().Area == bot.Town && !choresDone)
            await bot.VisitTownAsync(bot.QuickReturn ? D2Dotnet.Automation.Town.TownVisitProfile.Quick : D2Dotnet.Automation.Town.TownVisitProfile.Full, ui, cancellationToken: cancellationToken);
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

    async Task ILegacyGoalRunner.ExitAndRetryAsync(string reason, CancellationToken cancellationToken) => await bot.Session.ExitAndRetryAsync(reason, cancellationToken: cancellationToken);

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
        QuestId.Act1TheSearchForCain => _activities.OfType<D2Dotnet.Automation.Quests.Act1.SearchForCain>().First().IsDone(_context),
        QuestId.Act5EveOfDestruction => _activities.OfType<D2Dotnet.Automation.Quests.Act5.EveOfDestruction>().All(q => q.IsDone(_context)),
        _ => _activities.Any(a => a is IQuestActivity q && q.Quest == quest && a.IsDone(_context)),
    };

    bool ILegacyLevelling.IsAvoided(AreaId area) => bot.IsAvoided(area);

    async Task ILegacyLevelling.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken) => await bot.TravelToAsync(area, fight, cancellationToken: cancellationToken);

    async Task ILegacyLevelling.EnterTristramAsync(CancellationToken cancellationToken) => await _activities.OfType<D2Dotnet.Automation.Quests.Act1.SearchForCain>().First().EnterTristramAsync(cancellationToken);

    async Task ILegacyLevelling.ExploreLevelAsync(Func<bool>? until, CancellationToken cancellationToken) => await bot.Explorer.ExploreAsync(until, cancellationToken: cancellationToken);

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
        Bot.Log($"Every quest the bot knows is done ({string.Join(", ", _activities.Select(IdOf))}).");

        // The difficulty's end: Tyrael and his red portal, then the next difficulty (Normal, Nightmare, Hell), from its
        // first quest. (Stage 58: the library's Quests.Act5.NextDifficulty, moved verbatim; Hell's end returns. Stage 69:
        // the catalogue's.)
        if (!await Catalog.NextDifficulty(QuestScope.AllQuests).AdvanceAsync(cancellationToken))
            return;
        await RunAsync(cancellationToken: cancellationToken);
    }
}
