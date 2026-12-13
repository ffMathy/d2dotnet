using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;
using Microsoft.Extensions.DependencyInjection;

// Stage 69 (step 20) of docs/architecture.md: what the SampleBot's QuestRunner (Quests.cs) was made of, hand-built here:
// the quests' catalogue, the gold farming and the Countess runs placed beside it, the levelling, the level wanted, what comes
// before each try (the library's ActivityPreparation, was the ILegacyGoalRunner seam), the goal runner with its interrupt
// handlers, the run a difficulty at a time (the library's QuestRunner) and the GameAgent (was round the ILegacyAgent seam:
// the town visit, the portal home and the retreat are the roles now). They stay hand-built until step 21: the quests'
// services, the farm's roles, the town visits and the session they take are (convention (b)); the selector and the
// activities' context are the provider's, and the GoalHost registers these from here.
internal sealed partial class Bot
{
    // Broke (below 1,000 gold past level 10): gold farmed to 5,000 before anything else (quests, rewards, waypoints, the Leaf
    // staff); then played on until it falls below that again. (5,000, not 50,000: the user's call; the Leaf staff costs
    // about 1,000.) (Stage 69: GoldFarmQuest's constants.)
    private const int GoldStartBelow = 1_000, GoldFromLevel = 11;

    /// <summary>What every activity of the run shares (the reporter its reasons go to): the provider's.</summary>
    public ActivityContext ActivityContext => field ??= _services.GetRequiredService<ActivityContext>();

    /// <summary>The library's catalogue of the quests (shared by the run and the <see cref="Agent"/>), made once.</summary>
    public QuestCatalog Catalog => field ??= QuestCatalog.Build(QuestServices, BotStores.QuestProgress, Items, Movement, Mobilities);

    /// <summary>What the Countess runs keep between them (the runs left, the next round, the target).</summary>
    public BossRunState CountessState { get; } = new();

    private FarmRoles FarmRoles => field ??= new FarmRoles(reader, ActMap, Traveler, Explorer, Loot, Session);

    // Broke (below 1,000 gold past level 10): gold farmed before anything else. Countess runs (three at a time) for a
    // runeword worth having whose missing runes she drops often, right after Akara's respec.
    private IReadOnlyList<PlacedActivity> Extras => field ??=
    [
        PlacedActivity.First(new GoldFarmRun(FarmRoles, PlayerRead, Waypoints, TownTasks, new FarmingMode(FieldMode, Shrines, Loot), data, Funds,
            new GoldFarmOptions { StartBelow = GoldStartBelow, StopAt = GoldFarmOptions.DefaultStopAt, FromLevel = GoldFromLevel },
            new BotLogger<GoldFarmRun>())),
        PlacedActivity.AfterActivity(new BossRun(FarmRoles, InventoryKeeper, Runewords, Bosses, Clock, BossRuns.CountessForRunewordRunes, CountessState,
            new BossRunOptions { MinimumLevel = 12 }, new BotLogger<BossRun>()), a => a is RespecActivity),
    ];

    /// <summary>The run's goal: every quest of the difficulty, with the gold farming and the Countess runs in their places.</summary>
    public IGoal QuestGoal => field ??= Goals.CompleteDifficulty(QuestScope.AllQuests, Catalog, Extras);

    private IReadOnlyList<IActivity> QuestActivities => field ??= PlacedActivity.Place(Catalog.All, Extras);

    private LevellingQuests LevellingQuests => field ??= new LevellingQuests(Catalog, ActivityContext);

    /// <summary>Where she levels: the guide's areas for her level, the best of the act's.</summary>
    public LevellingAreaSelector LevellingAreas => field ??= new LevellingAreaSelector(ActMap, Traveler, PlayerRead, Waypoints, LevellingQuests, data,
        GuideLevellingPlan.Instance, AreaDifficulty);

    // The panels' clicks of the run's preparation: the points spent and the books read (the old QuestRunner's own).
    private GameUi RunUi => field ??= NewUi();

    /// <summary>The levelling below the level an activity wants.</summary>
    public LevellingActivity Levelling => field ??= new LevellingActivity(new LevellingRoles(reader, PlayerRead, Traveler, Explorer, LevellingQuests, Retreater,
        Portals, Session, RunPoints), LevellingAreas, AreaDifficulty, new BotLogger<LevellingActivity>());

    private D2Dotnet.Automation.Build.PointSpender RunPoints => field ??= PointsOn(RunUi);

    /// <summary>What comes before each try, its proofs and the ways out of it.</summary>
    public ActivityPreparation Preparation => field ??= new ActivityPreparation(new ActivityPreparationRoles
    {
        Reader = reader,
        Player = PlayerRead,
        Act = ActMap,
        Grid = PlayerGrid,
        Clock = Clock,
        Aim = ScreenAim,
        Dialogs = Npcs,
        Npcs = Npcs,
        Traveler = Traveler,
        Portals = TownPortal,
        Corpse = CorpsePickup,
        Waypoints = Waypoints,
        Healer = Healer,
        Points = RunPoints,
        Hotkeys = Hotkeys,
        Profile = () => Profile,
        Movement = Movement,
        Loot = Loot,
        Inventory = InventoryUi,
        Ui = RunUi,
        Visits = TownTasks,
        LeaveBelow = () => Upkeep.LeaveBelow,
        FieldMode = FieldMode,
        Hook = hook,
        Retreat = Retreater,
        Session = Session,
        Death = Death,
        Levelling = Levelling,
        Proof = Heart.Trail,
        QuestLog = QuestLog,
        Screenshots = Screenshots,
        Events = _services.GetRequiredService<D2Dotnet.Automation.Diagnostics.IAutomationEvents>(),
    }, QuestActivities, new BotLogger<ActivityPreparation>());

    /// <summary>The goal runner, with its interrupt handlers: the run's and the <see cref="Agent"/>'s.</summary>
    public GoalRunner GoalRunner => field ??= NewGoalRunner();

    private GoalRunner NewGoalRunner()
    {
        var levels = new EscalatingLevelPolicy(ActMap, reader, data, GuideLevellingPlan.Instance, Levelling, AreaDifficulty, logger: new BotLogger<EscalatingLevelPolicy>());
        return new GoalRunner(_services.GetRequiredService<IActivitySelector>(),
            GoalRunner.DefaultHandlers(Preparation, levels, new BotLogger<NeedTownInterruptHandler>(), new BotLogger<StuckInterruptHandler>()),
            new UnexpectedErrorHandler(Preparation, logger: new BotLogger<UnexpectedErrorHandler>()),
            levels, BotDiagnostics.Reporter, Preparation, new BotLogger<GoalRunner>());
    }

    /// <summary>The quests in the order the bot does them, a difficulty after the other.</summary>
    public QuestRunner Quests => field ??= new QuestRunner(GoalRunner, QuestGoal, Catalog, QuestActivities, Preparation, ActivityContext, new BotLogger<QuestRunner>());

    /// <summary>
    /// The library's easy methods (stage 59) round this bot: the library's catalogue of quests (Act 1 to 5), run by this
    /// runner, so a script's activity gets the town chores before it and the same interrupt handlers.
    /// </summary>
    public D2Dotnet.Automation.GameAgent Agent => field ??= new D2Dotnet.Automation.GameAgent(QuestServices, Catalog, GoalRunner, ActivityContext,
        TownTasks, Healer, TownPortal, Retreater, Runewords, RunewordCrafter);
}
