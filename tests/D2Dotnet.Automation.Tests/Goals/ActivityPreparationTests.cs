using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act5;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using AllGoals = D2Dotnet.Automation.Goals.Goals;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>
/// Stage 69 (step 20) of the architecture's migration: what comes before each try (<see cref="ActivityPreparation"/>, the SampleBot's
/// QuestRunner's loop round the goal runner) in its order, with its one-time lines, and the run a difficulty at a time
/// (<see cref="QuestRunner"/>).
/// </summary>
public sealed class ActivityPreparationTests
{
    private static readonly string[] EveryTry = ["heal below 90", "points", "bind"];

    // (8,800 gold spent in Harrogath on what costs half of it a town before; run4009 15:10:07-24, 24 December 2026.)
    [Theory]
    [InlineData(2.0, true, AreaId.PandemoniumFortress)]
    [InlineData(1.0, true, AreaId.Harrogath)] // the siege lifted
    [InlineData(2.0, false, AreaId.Harrogath)] // nowhere else to go
    public void The_chores_before_a_quest_are_done_in_its_town_or_the_last_one_that_asks_less(double malah, bool beenElsewhere, AreaId town) =>
        Assert.Equal(town, ActivityPreparation.ChoresTown(ActId.Act5, _ => beenElsewhere, npc => npc == MonsterId.Malah ? malah : 1));

    // With a town visit to come, the character is healed after it: its shop trip talks to the healer anyway (run2737).
    private static readonly string[] BeforeVisit = ["points", "bind"];

    private static readonly ItemId[] KeptItems =
    [
        ItemId.BookOfSkill, ItemId.HoradricCube, ItemId.StaffOfKings, ItemId.AmuletOfTheViper, ItemId.HoradricStaff,
        ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart, ItemId.KhalimsFlail, ItemId.KhalimsWill, ItemId.ScrollOfResistance,
    ];

    private static IEnumerable<string> Kept => KeptItems.Select(i => $"KeepQuestItem {i}");

    // (Packs met five times at plain chests of the Durance of Hate, driven out four times: run4132-run4134, 26 December 2026.)
    [Fact]
    public void A_quest_tried_again_goes_past_the_plain_chests()
    {
        var rig = new Rig(AreaId.LutGholein);
        rig.Preparation.Trying(rig.Quest);
        Assert.False(rig.Field.LeavesPlainChests);
        rig.Preparation.Trying(rig.Quest);
        Assert.True(rig.Field.LeavesPlainChests);
        rig.Preparation.Trying(new Radament());
        Assert.False(rig.Field.LeavesPlainChests);
    }

    [Fact]
    public async Task The_first_preparation_looks_at_the_game_once_then_the_town_s_chores()
    {
        var rig = new Rig(AreaId.LutGholein);

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);

        Assert.Equal(["CloseDialog", "calibrate", "pick up the corpse", "remember LutGholein", "Proof timing", .. BeforeVisit, .. Kept, "visit full", "heal below 90"], rig.Bot.Calls);
        Assert.Equal(["Quest log:", "Rewards waiting:", "Timings:", "Level 30:", "Skills:", "Waypoints missing:"],
            rig.Log.Lines.Select(l => l[..(l.IndexOf(':', StringComparison.Ordinal) + 1)]));

        // The second: no first look, no one-time lines; the chores just done are not done again.
        rig.Bot.Calls.Clear();
        rig.Log.Lines.Clear();
        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: true);
        Assert.Equal(["pick up the corpse", "remember LutGholein", .. EveryTry, .. Kept], rig.Bot.Calls);
        Assert.Empty(rig.Log.Lines);

        // A new run (the next difficulty's) calibrates again, and logs nothing again.
        rig.Bot.Calls.Clear();
        rig.Preparation.BeginRun();
        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: true);
        Assert.Equal(["CloseDialog", "calibrate"], rig.Bot.Calls.Take(2));
        Assert.Empty(rig.Log.Lines);
    }

    [Fact]
    public async Task Their_own_weapon_is_worn_again_before_anything_else_is_begun_in_the_field_too()
    {
        // (The will still in hand after the orb: the walk to Mephisto began in Travincal with it.)
        var rig = new Rig(AreaId.LutGholein);
        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);
        rig.Bot.MoveTo(AreaId.RockyWaste);
        rig.Bot.Carry(ItemId.GnarledStaff, new UnitId(9));
        rig.Bot.Wear(new UnitId(10), ItemId.KhalimsWill);
        rig.Bot.Store.RememberOldWeapon("Ayla", new UnitId(9));
        rig.Bot.Calls.Clear();

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);

        Assert.Equal("WearOldWeapon KhalimsWill 9", rig.Bot.Calls[0]);
        Assert.Equal(ItemId.GnarledStaff, rig.Bot.Worn());
        Assert.Null(rig.Bot.Store.OldWeapon("Ayla"));
    }

    [Fact]
    public async Task A_quick_return_makes_the_quick_visit_once()
    {
        var rig = new Rig(AreaId.LutGholein);
        rig.Retreat.QuickReturn = true;

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);
        Assert.Equal("visit quick", rig.Bot.Calls[^2]);
        Assert.False(rig.Retreat.QuickReturn);

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);
        Assert.Equal("visit full", rig.Bot.Calls[^2]);
    }

    [Fact]
    public async Task A_boss_s_drop_the_character_had_to_leave_is_fetched_after_the_town_s_chores_before_anything_else()
    {
        var rig = new Rig(AreaId.LutGholein);
        rig.Bot.PortalBackTo = AreaId.DurielsLair;
        rig.Services.Acts.Owed.Owe(new OwedDrop("Duriel", AreaId.DurielsLair, FakeQuestBot.Start));

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);

        Assert.Equal(["visit full", "heal below 90", "ReturnThroughPortal DurielsLair", "FightNearby 20", "PickUpNearby 30"], rig.Bot.Calls.TakeLast(5));
    }

    [Fact]
    public async Task A_start_out_of_town_goes_to_town_first_by_portal()
    {
        var rig = new Rig(AreaId.RockyWaste);

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);

        Assert.Equal(["CloseDialog", "calibrate", "portal home", "pick up the corpse"], rig.Bot.Calls.Take(4));
        Assert.Equal("Started out of town: in LutGholein for the town chores first.", rig.Log.Lines[0]);
    }

    [Fact]
    public async Task A_start_out_of_town_with_no_portal_goes_by_the_act_s_way()
    {
        var rig = new Rig(AreaId.RockyWaste) { Portal = false };

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);

        Assert.Equal(["CloseDialog", "calibrate", "portal home", "TravelTo LutGholein", "pick up the corpse"], rig.Bot.Calls.Take(5));
        Assert.Equal("Started out of town in RockyWaste, and no town portal took them: to LutGholein by waypoint or on foot for the town chores first.", rig.Log.Lines[0]);
    }

    [Fact]
    public async Task Hurt_in_the_field_the_character_goes_home_as_from_any_start_out_of_town()
    {
        var rig = new Rig(AreaId.RockyWaste);
        rig.Bot.Put("MainPlayer", rig.Bot.Player() with { Stats = new StatList([new Stat(StatId.Life, 20), new Stat(StatId.MaxLife, 100)]) });

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: false);

        Assert.Equal(["CloseDialog", "calibrate", "portal home"], rig.Bot.Calls.Take(3)); // (the healer is there)
    }

    [Fact]
    public async Task A_waiting_reward_is_asked_of_its_givers_once_and_only_in_its_act_s_town()
    {
        var rig = new Rig(AreaId.LutGholein);
        rig.Bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardPending);
        rig.Bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.RewardPending);

        await rig.Preparation.CollectRewardsAsync();
        await rig.Preparation.CollectRewardsAsync();

        Assert.Equal(["TalkTo Atma 5", "ProofQuestLog Act2RadamentsLair reward"], rig.Bot.Calls);
        Assert.Equal(["Act2RadamentsLair: the reward is waiting (RewardPending); talking to Atma."], rig.Log.Lines);

        // Out of town, no one is asked.
        var field = new Rig(AreaId.RockyWaste);
        field.Bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardPending);
        await field.Preparation.CollectRewardsAsync();
        Assert.Empty(field.Bot.Calls);
    }

    [Fact]
    public async Task A_reward_given_on_an_anvil_is_not_talked_for()
    {
        // (Run 1059: Larzuk and Anya talked to eleven times, the reward waiting after each.)
        var rig = new Rig(AreaId.Harrogath);
        rig.Bot.Act = ActId.Act5;
        rig.Bot.SetQuest(QuestId.Act5BetrayalOfHarrogath, QuestStatus.RewardPending);

        await rig.Preparation.CollectRewardsAsync();

        Assert.Empty(rig.Bot.Calls);
    }

    [Fact]
    public async Task The_rewards_waiting_are_told_at_the_start_and_to_the_panel_before_each_activity()
    {
        var rig = new Rig(AreaId.LutGholein);
        rig.Bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: true);
        Assert.Contains("Rewards waiting: Charsi's imbue (needs a plain item without sockets).", rig.Log.Lines);
        Assert.Equal(["Charsi's imbue"], rig.Rewards);

        rig.Bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardGranted);
        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: true);
        Assert.Empty(rig.Rewards);
    }

    [Fact]
    public async Task A_book_carried_is_read_with_a_right_click_in_the_inventory()
    {
        var rig = new Rig(AreaId.LutGholein);
        rig.Bot.Carry(ItemId.BookOfSkill);

        await rig.Preparation.PrepareAsync(rig.Quest, choresDone: true);

        Assert.Equal(["PressKey 73", "right click"], rig.Bot.Calls.TakeLast(2));
        Assert.Equal("Reading the BookOfSkill.", rig.Log.Lines[^1]);
    }

    [Fact]
    public async Task Trying_an_activity_names_it_keeps_the_potions_while_gold_is_farmed_and_tells_what_the_hook_blocked()
    {
        var rig = new Rig(AreaId.LutGholein);
        var gold = new Gold();

        rig.Preparation.Trying(gold);
        Assert.True(rig.Field.NoPotions);
        Assert.Empty(rig.Log.Lines);

        rig.BlockedNow = new BlockedCalls(3, 2, 1);
        rig.Preparation.Trying(rig.Quest);
        rig.Preparation.Trying(rig.Quest);
        Assert.False(rig.Field.NoPotions);
        Assert.Equal(["Input hook: the game asked 3 times to move the cursor, 2 to clip it, 1 to take the focus; all blocked."], rig.Log.Lines);
        Assert.Equal(["Gold", "Radament", "Radament"], rig.Titles);

        await rig.Preparation.CompletedAsync(rig.Quest);
        Assert.Equal(["ProofQuestLog Act2RadamentsLair done"], rig.Bot.Calls);
    }

    // ---- The run, a difficulty at a time ----

    [Fact]
    public async Task The_run_does_the_goal_then_the_rewards_then_the_next_difficulty_until_Hell_is_done()
    {
        var rig = new GameAgentFakes.Rig(AreaId.LutGholein);
        var log = new Lines<QuestRunner>();
        rig.Bot.OnStart = _ =>
        {
            // (The next difficulty's quests are not done.)
            rig.Den.Done = rig.Cube.Done = rig.Staff.Done = false;
            return true;
        };
        rig.Bot.On = Difficulty.Nightmare;
        var goal = AllGoals.CompleteEachDifficulty(QuestScope.AllQuests, rig.Catalog, []);
        var runner = new QuestRunner(rig.Runner, goal, rig.Catalog, rig.Catalog.All, rig.Preparation, rig.Context, log);

        Assert.Equal("Den", runner.Next()?.Title);
        await runner.RunAsync();

        string[] difficulty =
        [
            "begin run", "prepare Den", "start Den", "done Den", "prepare Cube", "start Cube", "done Cube", "prepare Staff", "start Staff", "done Staff",
            "collect rewards",
        ];
        Assert.Equal([.. difficulty, .. difficulty], rig.Preparation.Log);
        Assert.Null(runner.Next());
        Assert.Equal(Difficulty.Hell, rig.Bot.On);
        Assert.Equal(Enumerable.Repeat("Every quest the bot knows is done (Act1DenOfEvil, Act2TheHoradricStaff, Act2TheHoradricStaff).", 2), log.Kept);
    }

    [Theory]
    [InlineData("act")]
    [InlineData("difficulty")]
    [InlineData("game up to Nightmare")]
    [InlineData("level 30")]
    public async Task A_goal_of_one_s_own_ends_the_run_no_next_difficulty_begun(string kind)
    {
        var rig = new GameAgentFakes.Rig(AreaId.LutGholein);
        rig.Bot.OnStart = _ => throw new InvalidOperationException("A game on the next difficulty was begun.");
        rig.Bot.On = Difficulty.Nightmare;
        var goal = kind switch
        {
            "act" => AllGoals.CompleteAct(ActId.Act1, QuestScope.AllQuests, rig.Catalog),
            "difficulty" => AllGoals.CompleteDifficulty(QuestScope.AllQuests, rig.Catalog),
            "game up to Nightmare" => AllGoals.CompleteGame(Difficulty.Nightmare, QuestScope.AllQuests, rig.Catalog),
            _ => new OneActivity(rig.Den),
        };
        var log = new Lines<QuestRunner>();

        await new QuestRunner(rig.Runner, goal, rig.Catalog, rig.Catalog.All, rig.Preparation, rig.Context, log).RunAsync();

        Assert.True(goal.IsAchieved(rig.Context));
        Assert.Equal(Difficulty.Nightmare, rig.Bot.On);
        Assert.Single(rig.Preparation.Log, "begin run");
        Assert.Equal("collect rewards", rig.Preparation.Log[^1]);
        Assert.Equal([$"Nothing is left to do for the goal: {goal.Name}."], log.Kept);
    }

    private sealed class OneActivity(IActivity only) : IGoal
    {
        public string Name => "level 30";

        public bool IsAchieved(ActivityContext context) => only.IsDone(context);

        public IEnumerable<IActivity> Candidates(ActivityContext context) => [only];
    }

    [Fact]
    public void An_activity_counts_by_its_quest_or_else_its_log_name()
    {
        Assert.Equal("Act2RadamentsLair", QuestRunner.IdOf(new Radament()));
        Assert.Equal("GoldFarm", QuestRunner.IdOf(new Gold()));
    }

    [Fact]
    public void No_migration_seam_is_left()
    {
        Assert.DoesNotContain(typeof(QuestRunner).Assembly.GetTypes(), t => t.Namespace == "D2Dotnet.Automation.Migration");
    }

    // ---- Fakes ----

    private sealed class Lines<T> : ILogger<T>
    {
        public List<string> Kept { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Kept.Add(formatter(state, exception));
    }

    private sealed class Radament : IQuestActivity
    {
        public string Title => "Radament";

        public string LogName => "Radament";

        public QuestId Quest => QuestId.Act2RadamentsLair;

        public bool WaitsForGuideLevel => false;

        public IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Atma];

        public bool IsDone(ActivityContext context) => false;

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Den : IQuestActivity
    {
        public string Title => "Den";

        public string LogName => "Den";

        public QuestId Quest => QuestId.Act1DenOfEvil;

        public bool WaitsForGuideLevel => false;

        public IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Akara];

        public bool IsDone(ActivityContext context) => false;

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Gold : IFundsActivity
    {
        public string Title => "Gold";

        public string LogName => "GoldFarm";

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public bool IsDone(ActivityContext context) => false;

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Rig : IAimCalibration, ICorpsePickup, IWaypointRegistry, IPointSpender, ISkillHotkeys, ITownPortalTrips,
        IInputHook, IGameInput, IClientArea, IUiCalibrationStore
    {
        public Rig(AreaId area)
        {
            Bot = new FakeQuestBot(area);
            Services = Bot.Services(Log.Logger, equipment: true);
            Retreat = new Retreat(new RetreatOptions(), Bot.Clock, () => Bot.Player(), RecordingBus.Over(this, Bot), new Lazy<ITraveler>(Bot));
            var events = new AutomationEventBus();
            events.Subscribe<ActivityStarted>(e => Titles.Add(e.Title));
            events.Subscribe<RewardsWaiting>(e => Rewards = e.Rewards);
            var keys = new KeyBindings { Inventory = new KeyBinding(new Key(0x49, 0), default) };
            Preparation = new ActivityPreparation(new ActivityPreparationRoles
            {
                Reader = Bot.Reader,
                Player = Bot.Heart,
                Act = Bot,
                Grid = Bot,
                Clock = Bot.Clock,
                Aim = this,
                Dialogs = Bot,
                Traveler = Bot,
                Bus = RecordingBus.Over(this, Bot),
                Corpse = this,
                Waypoints = this,
                Points = this,
                Hotkeys = this,
                Profile = () => Profiles.FireSorceress,
                Movement = new GoalFakes.StillMovement(),
                Loot = Bot,
                Inventory = new InventoryPanel(Bot.Reader, this, () => keys, Bot.Clock, HdLayout.Default),
                Ui = new GameUi(Bot.Reader, Bot.Database, this, this, Bot.Player, () => keys, Bot.Clock, this,
                    message => throw new InvalidOperationException(message), HdLayout.Default),
                Equipment = Services.Equipment!,
                BossLoot = Services.BossLoot,
                Rewards = Services.Rewards,
                FieldMode = Field,
                Hook = this,
                Retreat = Retreat,
                // (The ways out and the levelling are one call each, tested at their own: no test here goes there.)
                Session = null!,
                Death = null!,
                Levelling = null!,
                Proof = Bot.Trail,
                QuestLog = Bot,
                Screenshots = Bot,
                Events = events,
            }, [new Den(), Quest, new BetrayalOfHarrogath(Services)], Log.Logger);
        }

        public FakeQuestBot Bot { get; }

        public QuestServices Services { get; }

        public Retreat Retreat { get; }

        public FieldMode Field { get; } = new();

        public ActivityPreparation Preparation { get; }

        public IActivity Quest { get; } = new Radament();

        public PreparationLog Log { get; } = new();

        public IReadOnlyList<string> Rewards { get; private set; } = [];

        public List<string> Titles { get; } = [];

        public bool Portal { get; init; } = true;

        public BlockedCalls BlockedNow { get; set; }

        BlockedCalls IInputHook.Blocked => BlockedNow;

        public void Calibrate() => Bot.Calls.Add("calibrate");

        public Task PickUpCorpseAsync(CancellationToken cancellationToken = default) => Note("pick up the corpse");

        public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default) => Note($"heal below {below}");

        public Task SpendPointsAsync(CancellationToken cancellationToken = default) => Note("points");

        public Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken = default) => Note(profile == TownVisitProfile.Quick ? "visit quick" : "visit full");

        public Task<int> EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default)
        {
            Bot.Calls.Add("bind");
            return Task.FromResult(0);
        }

        public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default)
        {
            Bot.Calls.Add("portal home");
            if (Portal)
                Bot.MoveTo(AreaId.LutGholein);
            return Task.FromResult(Portal);
        }

        private Task Note(string call)
        {
            Bot.Calls.Add(call);
            return Task.CompletedTask;
        }

        public int ScrollsCarried() => throw new NotSupportedException();

        public Task<bool> TakePortalBackAsync(AreaId destination, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void ForgetPortal() => throw new NotSupportedException();

        // ---- Their waypoints: the fake bot's, the town the character stands in recorded ----

        public IReadOnlySet<AreaId> Known(MainPlayer player) => Bot.Have;

        public bool Has(MainPlayer player, AreaId area) => Bot.Have.Contains(area);

        public bool HasBeenInAct(ActId act, ActId current) => act <= current;

        public IReadOnlyList<AreaId> WaypointsOf(ActId act) => Bot.WaypointsOf(act);

        public void Remember(AreaId area) => Bot.Calls.Add($"remember {area}");

        public bool Forget(AreaId area) => throw new NotSupportedException();

        // ---- The clicks and keys ----

        void IInputHook.Aim((int X, int Y) screen) => throw new NotSupportedException();

        void IInputHook.Shift(bool down) => throw new NotSupportedException();

        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 3840, 2160);

        public UiCalibration Load(int width, int height) => throw new IOException("Not calibrated.");

        public void Save(int width, int height, UiCalibration calibration) => throw new NotSupportedException();

        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick() => Bot.Calls.Add("left click");

        public void RightClick() => Bot.Calls.Add("right click");

        public void ShiftLeftClick() => Bot.Calls.Add("shift left click");

        public void RightClickStandingStill() => Bot.Calls.Add("right click standing still");

        public void PressKey(int virtualKey) => Bot.Calls.Add($"PressKey {virtualKey}");

        public void ShiftPressKey(int virtualKey) => Bot.Calls.Add($"ShiftPressKey {virtualKey}");

        public void TypeText(string text) => Bot.Calls.Add($"TypeText {text}");

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }

    private sealed class PreparationLog
    {
        public Lines<ActivityPreparation> Logger { get; } = new();

        public List<string> Lines => Logger.Kept;
    }
}
