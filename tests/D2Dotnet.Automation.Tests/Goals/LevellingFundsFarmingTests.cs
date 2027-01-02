using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Navigation;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>
/// Stage 52 of the architecture's migration: the levelling, the funds and the farm runs, moved out of the SampleBot's QuestRunner,
/// GoldFarmQuest and CountessRunesQuest. The level wanted (EscalatingLevelPolicy: the guide's boss level, raised every
/// second beating by the boss, a level more every third hard try, the 60 s debounce, the 2% boss-progress rule, gold
/// farming's flights not counted, the levelling's flights to the area memory); the guide (GuideLevellingPlan); the area
/// memory; the levelling's areas (Act 1 Normal's Den, Tristram or the tower; the easier waypoint areas) and its loop; the
/// funds requests and the selector putting gold farming first in place of the second ask; the gold farm's start and end
/// and its round; the Countess runs' rounds and their target worked out every 5 minutes.
/// </summary>
public sealed class LevellingFundsFarmingTests
{
    // (A Druid of level 23 with Act 3 done farmed the Catacombs, monster level 11, not the tombs, 17: run3870, 22 December
    // 2026. In Nightmare the tombs, 9 below a Sorceress of 58, cut some 1,200 rounds short.)
    [Theory]
    [InlineData(Difficulty.Normal, 17, 23, true)]
    [InlineData(Difficulty.Normal, 17, 21, false)]
    [InlineData(Difficulty.Nightmare, 49, 58, false)]
    [InlineData(Difficulty.Nightmare, 43, 58, true)]
    [InlineData(Difficulty.Hell, 71, 76, true)]
    [InlineData(Difficulty.Hell, 80, 80, false)]
    public void Gold_is_farmed_closer_to_their_level_in_normal_and_in_hell(Difficulty difficulty, int monsterLevel, int level, bool easy) =>
        Assert.Equal(easy, new GoldFarmOptions().IsEasy(difficulty, monsterLevel, level));

    private static readonly DateTimeOffset Noon = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    internal static MainPlayer Character(int level, AreaId area = AreaId.BloodMoor, Point? at = null) => new()
    {
        Class = CharacterClass.Sorceress,
        IsMainPlayer = true,
        Name = "Ayla",
        Area = area,
        Position = at ?? new Point(100, 100),
        Stats = new StatList([new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level)]),
    };

    private static Monster Boss(MonsterId kind, Point at, int lifePercent = 100) => new()
    {
        Id = new UnitId(7),
        Class = kind,
        Position = at,
        Type = MonsterType.Unique,
        Stats = new StatList([new Stat(StatId.Life, (int)Math.Ceiling(Monster.FullLife * lifePercent / 100.0))]),
    };

    internal sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    // (Stage 69, step 17: the ILegacyLevelling seam is retired; the fake of it became fakes of the roles the levelling takes
    // (the travel, the explore, the waypoints, the quests, a new game, the points), each step noted as before; the retreat
    // and the portal tracker are the real ones, the retreat's trip home by portal noted.)
    internal sealed class FakeLevelling : ITraveler, ILevelExplorer, IActMap, IWaypointRegistry, INewGames, ILevellingQuests, IPointSpender,
        ITownPortalTrips
    {
        private readonly FakeGame _game = new() { Player = Character(10) };

        public FakeLevelling()
        {
            Heart = FakeGame.Heart(() => Me);
            Retreat = new Retreat(new RetreatOptions(), new FakeClock(), () => Me, RecordingBus.Over(this),
                new Lazy<ITraveler>(() => this));
        }

        public HeartbeatPlayer Heart { get; }

        public Retreat Retreat { get; }

        public PortalTracker Portals { get; } = new();

        public GameReader Reader => _game.Reader;

        public Dictionary<QuestId, QuestStatus> Quests => _game.Quests;

        /// <summary>The levelling's roles, over this fake.</summary>
        public LevellingRoles Roles => new(Reader, Heart, this, this, this, Retreat, Portals, this, this) { Bus = RecordingBus.Over(this), Field = Field };

        public FieldMode Field { get; } = new();

        public List<bool> ClearingWhileExploring { get; } = [];

        public Action? OnExplore { get; set; }

        public List<string> Log { get; } = [];

        public GeneratedAct Act { get; set; } = new() { Act = ActId.Act1, Difficulty = Difficulty.Normal };

        public GeneratedAct? KnownAct => Act;

        public AreaId Town { get; set; } = AreaId.RogueEncampment;

        public MainPlayer Me
        {
            get => _game.Player!;
            set => _game.Player = value;
        }

        public List<Monster> Monsters => _game.Monsters;

        public HashSet<QuestId> Done { get; } = [];

        public HashSet<AreaId> Waypoints { get; } = [];

        public HashSet<ActId> ActsBeenIn { get; } = [ActId.Act1];

        // What each exploration does to their level (by area); a throw for an area too dangerous.
        public Dictionary<AreaId, int> LevelAfterExploring { get; } = [];

        public HashSet<AreaId> TooDangerous { get; } = [];

        public Action? OnNewGame { get; set; }

        /// <summary>Two retreats from <paramref name="area"/> in a row: the real retreat keeps away from it.</summary>
        public async Task AvoidAsync(AreaId area)
        {
            var me = Me;
            for (var i = 0; i < 2; i++)
            {
                Me = Me with { Area = area };
                await Retreat.ToTownAsync("Driven out.");
            }

            Me = me;
            Log.Clear();
        }

        public LevellingAreaSelector Selector(GameDatabase data, AreaDifficultyMemory memory) =>
            new(this, this, Heart, this, this, data, GuideLevellingPlan.Instance, memory)
            {
                Safe = Safe, Experience = new MonsterExperience(data), KindsOf = (area, difficulty) => new MonsterStrength(data).MonstersOf(area, difficulty),
            };

        public Func<AreaId, bool>? Safe { get; set; }

        public bool QuestDone(QuestId quest) => Done.Contains(quest);

        public Task EnterTristramAsync(CancellationToken cancellationToken = default)
        {
            Log.Add("into Tristram");
            Me = Me with { Area = AreaId.Tristram };
            return Task.CompletedTask;
        }

        public Task SpendPointsAsync(CancellationToken cancellationToken = default)
        {
            Log.Add("points");
            return Task.CompletedTask;
        }

        bool ITraveler.HasRouteToTown(AreaId from) => true;

        Task ITraveler.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken)
        {
            Log.Add($"travel {area}{(fight ? "" : " (no fight)")}");
            Me = Me with { Area = area };
            return Task.CompletedTask;
        }

        Task ITraveler.GoToAsync(Point target, int arriveWithin, Func<bool>? until, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The levelling asks no walk as a traveller.");

        Task ILevelExplorer.ExploreAsync(Func<bool>? until, CancellationToken cancellationToken)
        {
            OnExplore?.Invoke();
            ClearingWhileExploring.Add(Field.Clearing);
            Log.Add($"explore {Me.Area}");
            if (TooDangerous.Contains(Me.Area))
                throw new TooDangerousException("Too dangerous here.");
            if (LevelAfterExploring.TryGetValue(Me.Area, out var level))
                Me = Me with { Stats = new StatList([new Stat(StatId.Level, level)]), BaseStats = new StatList([new Stat(StatId.Level, level)]) };
            return Task.CompletedTask;
        }

        IReadOnlySet<AreaId> IWaypointRegistry.Known(MainPlayer player) => Waypoints;

        bool IWaypointRegistry.Has(MainPlayer player, AreaId area) => Waypoints.Contains(area);

        bool IWaypointRegistry.HasBeenInAct(ActId act, ActId current) => ActsBeenIn.Contains(act);

        IReadOnlyList<AreaId> IWaypointRegistry.WaypointsOf(ActId act) => throw new NotSupportedException("The levelling asks no list of waypoints.");

        void IWaypointRegistry.Remember(AreaId area) => throw new NotSupportedException("The levelling records no waypoint.");

        bool IWaypointRegistry.Forget(AreaId area) => throw new NotSupportedException("The levelling forgets no waypoint.");

        Task INewGames.NewGameAsync(Difficulty? difficulty, CancellationToken cancellationToken)
        {
            Assert.Null(difficulty);
            Log.Add("new game");
            Me = Me with { Area = Town };
            OnNewGame?.Invoke();
            return Task.CompletedTask;
        }

        Task<bool> INewGames.NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The levelling starts a new game on the same difficulty.");

        Task<bool> INewGames.StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The levelling starts no game from the character selection.");

        int ITownPortalTrips.ScrollsCarried() => 1;

        public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken)
        {
            Log.Add($"retreat {why}");
            Portals.Remember(Me.Area);
            Me = Me with { Area = Town };
            return Task.FromResult(true);
        }

        void ITownPortalTrips.ForgetPortal() => Portals.Forget();

        public Task HealInTownAsync(int below, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeProgress : ILevellingProgress
    {
        public bool Levelling { get; set; }

        public AreaId? LevellingIn { get; set; }
    }

    internal sealed class FakeAreas(params AreaId[] areas) : ILevellingAreaSelector
    {
        public IReadOnlyList<AreaId> Easier { get; set; } = [];

        public IReadOnlyList<AreaId> Choose(ActivityContext context, int characterLevel) => areas;

        public IReadOnlyList<AreaId> EasierThan(IReadOnlyList<AreaId> tooHard, int characterLevel) => Easier;
    }

    private sealed class QuestStep(QuestId quest, int minimum = 1, bool waitsForGuide = true) : IQuestActivity
    {
        public QuestId Quest { get; } = quest;

        public bool WaitsForGuideLevel => waitsForGuide;

        public string Title => Quest.ToString();

        public string LogName => Quest.ToString();

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public bool Done { get; set; }

        public Action? OnIsDone { get; set; }

        public bool IsDone(ActivityContext context)
        {
            OnIsDone?.Invoke();
            return Done;
        }

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

        public int MinimumLevel(ActivityContext context) => minimum;

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
        {
            Run(context);
            return Task.CompletedTask;
        }

        public void Run(ActivityContext context)
        {
        }
    }

    private sealed class FakeGoldFarm : IFundsActivity
    {
        public string Title => "Gold farming";

        public string LogName => "GoldFarming";

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public Func<bool> Done { get; set; } = () => true;

        public bool IsDone(ActivityContext context) => Done();

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
        {
            Run(context);
            return Task.CompletedTask;
        }

        public void Run(ActivityContext context)
        {
        }
    }

    private static ActivityContext Context() => new(new ActivityReporter());

    private sealed class PolicyRig
    {
        public FakeLevelling Bot { get; } = new();

        public FakeProgress Progress { get; } = new();

        public FakeTimeProvider Time { get; } = new(Noon);

        public ListLogger<EscalatingLevelPolicy> Logger { get; } = new();

        public AreaDifficultyMemory Memory { get; }

        public EscalatingLevelPolicy Policy { get; }

        public Registry Registry { get; } = new();

        public PolicyRig(IGameFileProvider? files = null, D2Dotnet.Automation.Town.MercenaryState? mercenary = null)
        {
            Memory = new AreaDifficultyMemory();
            Policy = new EscalatingLevelPolicy(Bot, Bot.Reader, new GameDatabase(files ?? new NoFiles()), GuideLevellingPlan.Instance, Progress, Memory, Time, Logger) { Waypoints = Registry, Mercenary = mercenary };
        }

        // A flight, a minute and a second after the last (past the debounce).
        public void DrivenOut(IActivity activity)
        {
            Policy.Record(activity, TryOutcome.DrivenOut);
            Time.Advance(TimeSpan.FromSeconds(61));
        }
    }

    // ---- The guide (LevellingGuide moved) ----

    [Fact]
    public void The_guide_names_each_act_boss_level_and_its_levelling_places()
    {
        var plan = GuideLevellingPlan.Instance;
        Assert.Equal(13, plan.BossLevel(Difficulty.Normal, QuestId.Act1SistersToTheSlaughter));
        Assert.Equal(26, plan.BossLevel(Difficulty.Normal, QuestId.Act5EveOfDestruction));
        Assert.Equal(48, plan.BossLevel(Difficulty.Nightmare, QuestId.Act3TheGuardian));
        Assert.Equal(85, plan.BossLevel(Difficulty.Hell, QuestId.Act5EveOfDestruction));
        Assert.Equal(0, plan.BossLevel(Difficulty.Normal, QuestId.Act1DenOfEvil));
        Assert.Equal(7, plan.Areas(Difficulty.Normal, ActId.Act2, 13).Count);
        Assert.Empty(plan.Areas(Difficulty.Normal, ActId.Act2, 25));
        Assert.Equal([AreaId.Travincal], plan.Areas(Difficulty.Normal, ActId.Act3, 20));
        Assert.Equal([AreaId.PitLevel1, AreaId.PitLevel2], plan.Areas(Difficulty.Hell, ActId.Act1, 74));
        Assert.Empty(plan.Areas(Difficulty.Normal, ActId.Act1, 10));
    }

    // ---- The area memory ----

    [Fact]
    public void An_area_is_too_hard_on_the_second_flight_at_a_level()
    {
        var memory = new AreaDifficultyMemory();
        Assert.Equal(DrivenOutCount.FirstTime, memory.DrivenOut(AreaId.ChaosSanctuary, 34));
        Assert.False(memory.IsTooHard(AreaId.ChaosSanctuary, 34));
        Assert.Equal(DrivenOutCount.TooHard, memory.DrivenOut(AreaId.ChaosSanctuary, 34));
        Assert.True(memory.IsTooHard(AreaId.ChaosSanctuary, 34));
        Assert.False(memory.IsTooHard(AreaId.ChaosSanctuary, 35));
        Assert.Equal(DrivenOutCount.AlreadyTooHard, memory.DrivenOut(AreaId.ChaosSanctuary, 34));
    }

    // ---- The level wanted (EscalatingLevelPolicy) ----

    [Fact]
    public void An_act_boss_beaten_more_than_five_times_asks_a_level_above_where_the_character_was_beaten_never_the_guides()
    {
        var rig = new PolicyRig();
        var context = Context();
        rig.Bot.Me = Character(8);
        var andariel = new QuestStep(QuestId.Act1SistersToTheSlaughter);
        // (Tried first as the character is: the user, 17 December 2026, "try doing a quest or action more than 5 times".)
        Assert.Equal(1, rig.Policy.RequiredLevel(andariel, context));
        for (var i = 0; i < EscalatingLevelPolicy.TriesFirst + 1; i++)
            rig.DrivenOut(andariel);
        // (A level above the 8 the character was beaten at, not the guides' 13: no quest has a level of its own, the user, 20 December
        // 2026.)
        Assert.Equal(9, rig.Policy.RequiredLevel(andariel, context));
        // The boat east after Andariel shares their quest's id, without their level.
        Assert.Equal(9, rig.Policy.RequiredLevel(new QuestStep(QuestId.Act1SistersToTheSlaughter, waitsForGuide: false), context));
        Assert.Equal(7, rig.Policy.RequiredLevel(new QuestStep(QuestId.Act1SistersBurialGrounds, minimum: 7), context));
        rig.Bot.Act = new GeneratedAct { Act = ActId.Act3, Difficulty = Difficulty.Nightmare };
        var guardian = new QuestStep(QuestId.Act3TheGuardian);
        Assert.Equal(1, rig.Policy.RequiredLevel(guardian, context));
        for (var i = 0; i < EscalatingLevelPolicy.TriesFirst + 1; i++)
            rig.DrivenOut(guardian);
        Assert.Equal(9, rig.Policy.RequiredLevel(guardian, context));
    }

    [Fact]
    public void The_hard_tries_are_counted_per_character()
    {
        var den = new QuestStep(QuestId.Act1DenOfEvil);
        var rig = new PolicyRig();
        rig.Bot.Me = Character(8) with { Name = "Testing" };
        for (var run = 0; run < EscalatingLevelPolicy.TriesFirst + 1; run++)
        {
            Assert.Equal(1, rig.Policy.RequiredLevel(den, Context()));
            rig.DrivenOut(den);
        }

        Assert.Equal(9, rig.Policy.RequiredLevel(den, Context()));
        rig.Bot.Me = Character(8) with { Name = "Another" };
        Assert.Equal(1, rig.Policy.RequiredLevel(den, Context()));
        rig.Bot.Me = Character(8) with { Name = "Testing" };
        Assert.Equal(9, rig.Policy.RequiredLevel(den, Context()));
    }

    [Fact]
    public void Driven_out_counts_as_a_hard_try_only_while_the_tries_give_next_to_nothing()
    {
        // (Level 8 from 1,000 to 2,000, by the table: the character's own stats hold neither; run3903, 23 December 2026.)
        var rig = new PolicyRig(new ExperienceFile());
        var den = new QuestStep(QuestId.Act1DenOfEvil);
        void Ends(TryOutcome outcome, int experience)
        {
            rig.Bot.Me = Character(8) with
            {
                Stats = new StatList([new Stat(StatId.Level, 8), new Stat(StatId.Experience, experience)]),
            };
            rig.Policy.Record(den, outcome);
            rig.Time.Advance(TimeSpan.FromSeconds(61));
        }

        Ends(TryOutcome.DrivenOut, 1000);
        Ends(TryOutcome.HealedInTown, 1100); // a tenth of a level: takes the first back
        Ends(TryOutcome.DrivenOut, 1200);
        Ends(TryOutcome.DrivenOut, 1210); // next to nothing: the first again
        Ends(TryOutcome.DrivenOut, 1230); // the second
        Ends(TryOutcome.DrivenOut, 1260); // (a twentieth since 1200, the two together)
        Ends(TryOutcome.Died, 1400); // a death, whatever it gave: the third
        Ends(TryOutcome.Died, 1400);
        Ends(TryOutcome.Died, 1400); // the fifth: still tried as the character is
        Assert.Equal(1, rig.Policy.RequiredLevel(den, Context()));
        Ends(TryOutcome.Died, 1400); // the sixth
        Assert.Equal(9, rig.Policy.RequiredLevel(den, Context()));
    }

    // (The Frozen River won without them, and a trip home from farming their gold: counted as ways lost to Nihlathak; run4666 10:58:50, 2 January 2027.)
    [Fact]
    public void A_dead_mercenary_is_missed_on_the_tries_of_one_quest_not_on_another_s_or_on_farming()
    {
        var mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = true };
        var rig = new PolicyRig(new ExperienceFile(), mercenary);
        void Ends(IActivity activity, int experience)
        {
            rig.Bot.Me = Character(8) with
            {
                Stats = new StatList([new Stat(StatId.Level, 8), new Stat(StatId.Experience, experience)]),
            };
            rig.Policy.Record(activity, TryOutcome.HealedInTown);
            rig.Time.Advance(TimeSpan.FromSeconds(61));
        }

        var (anya, nihlathak) = (new QuestStep(QuestId.Act5PrisonOfIce), new QuestStep(QuestId.Act5BetrayalOfHarrogath));
        Ends(anya, 1001);
        Ends(anya, 1002);
        Assert.Equal(2, mercenary.TriesMissed);
        Ends(nihlathak, 1003);
        Assert.Equal(1, mercenary.TriesMissed);
        Ends(new FakeGoldFarm(), 1004);
        Assert.Equal(1, mercenary.TriesMissed);
    }

    // (Brakka's trips for mana out of the River of Flame, monsters dead behind them, counted towards levelling; run4150 07:08:28, 26 December 2026.)
    [Theory]
    [InlineData(TryOutcome.OutOfMana)]
    [InlineData(TryOutcome.HealedInTown)]
    public void A_trip_to_town_and_back_counts_as_a_hard_try_only_when_nothing_was_gained_since_the_last(TryOutcome outcome)
    {
        var rig = new PolicyRig(new ExperienceFile());
        var den = new QuestStep(QuestId.Act1DenOfEvil);
        void Trip(int experience)
        {
            rig.Bot.Me = Character(8) with
            {
                Stats = new StatList([new Stat(StatId.Level, 8), new Stat(StatId.Experience, experience)]),
            };
            rig.Policy.Record(den, outcome);
            rig.Time.Advance(TimeSpan.FromSeconds(61));
        }

        // A little gained each time, far under a twentieth of a level: never too hard.
        for (var trip = 0; trip < 10; trip++)
            Trip(1000 + trip);
        Assert.Equal(1, rig.Policy.RequiredLevel(den, Context()));
        Assert.All(rig.Logger.Lines, l => Assert.EndsWith("not counted as too hard.", l));

        // The mana spent on nothing, trip after trip: counted.
        for (var trip = 0; trip <= EscalatingLevelPolicy.TriesFirst; trip++)
            Trip(1009);
        Assert.Equal(9, rig.Policy.RequiredLevel(den, Context()));
    }

    // (Osmund before the frozen Anya: five runs lost, seven trips home with 27 killed, and one with none sent them levelling; run4607 17:58:26, 31 December 2026.)
    [Fact]
    public void A_trip_home_with_some_killed_takes_one_hard_try_back()
    {
        var rig = new PolicyRig(new ExperienceFile());
        var den = new QuestStep(QuestId.Act1DenOfEvil);
        void Ends(TryOutcome outcome, int experience)
        {
            rig.Bot.Me = Character(8) with
            {
                Stats = new StatList([new Stat(StatId.Level, 8), new Stat(StatId.Experience, experience)]),
            };
            rig.Policy.Record(den, outcome);
            rig.Time.Advance(TimeSpan.FromSeconds(61));
        }

        for (var flight = 0; flight < EscalatingLevelPolicy.TriesFirst; flight++)
            Ends(TryOutcome.DrivenOut, 1000);
        Ends(TryOutcome.HealedInTown, 1001);
        Ends(TryOutcome.HealedInTown, 1002);
        Ends(TryOutcome.HealedInTown, 1002); // none killed: five lost less two won, and one more
        Ends(TryOutcome.HealedInTown, 1002);
        Assert.Equal(1, rig.Policy.RequiredLevel(den, Context()));
        Ends(TryOutcome.HealedInTown, 1002);
        Assert.Equal(9, rig.Policy.RequiredLevel(den, Context()));
    }

    [Fact]
    public void Every_second_beating_by_the_boss_asks_a_level_more()
    {
        var rig = new PolicyRig();
        var andariel = new QuestStep(QuestId.Act1SistersToTheSlaughter);
        rig.Bot.Me = Character(14);
        rig.Bot.Monsters.Add(Boss(MonsterId.Andariel, new Point(120, 100)));
        for (var i = 0; i < EscalatingLevelPolicy.TriesFirst; i++)
            rig.DrivenOut(andariel);
        Assert.Equal(1, rig.Policy.RequiredLevel(andariel, Context()));
        rig.DrivenOut(andariel);
        // First tried at 14 (above the guide's 13), the sixth beating: 15; the eighth: 16.
        Assert.Equal(15, rig.Policy.RequiredLevel(andariel, Context()));
        rig.DrivenOut(andariel);
        Assert.Equal(15, rig.Policy.RequiredLevel(andariel, Context()));
        rig.DrivenOut(andariel);
        Assert.Equal(16, rig.Policy.RequiredLevel(andariel, Context()));
        Assert.Equal("Act1SistersToTheSlaughter: beaten by the boss 1 times; tried again as the character is, up to 5 times.", rig.Logger.Lines[0]);
        Assert.Equal("Act1SistersToTheSlaughter: beaten by the boss 6 times; levelling to 15 first.", rig.Logger.Lines[5]);
    }

    [Fact]
    public void One_fight_is_one_beating_within_a_minute()
    {
        var rig = new PolicyRig();
        var andariel = new QuestStep(QuestId.Act1SistersToTheSlaughter);
        rig.Bot.Monsters.Add(Boss(MonsterId.Andariel, new Point(120, 100)));
        rig.Policy.Record(andariel, TryOutcome.DrivenOut);
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        rig.Policy.Record(andariel, TryOutcome.DrivenOut);
        Assert.Single(rig.Logger.Lines);
    }

    [Fact]
    public void A_boss_worn_down_since_the_last_flight_is_progress_not_a_beating()
    {
        var rig = new PolicyRig();
        var andariel = new QuestStep(QuestId.Act1SistersToTheSlaughter);
        rig.Bot.Monsters.Add(Boss(MonsterId.Andariel, new Point(120, 100), lifePercent: 60));
        rig.DrivenOut(andariel);
        Assert.Equal(["Act1SistersToTheSlaughter: Andariel is down to 60% (from 100%): not counted as a beating."], rig.Logger.Lines);
        // As hurt as the character left them (within 2%): a beating.
        rig.Bot.Monsters[0] = Boss(MonsterId.Andariel, new Point(120, 100), lifePercent: 59);
        rig.DrivenOut(andariel);
        Assert.Equal("Act1SistersToTheSlaughter: beaten by the boss 1 times; tried again as the character is, up to 5 times.", rig.Logger.Lines[^1]);
        // Whole again, another game's: what is taken of it there is progress too.
        rig.Bot.Monsters[0] = Boss(MonsterId.Andariel, new Point(120, 100), lifePercent: 87);
        rig.DrivenOut(andariel);
        Assert.Equal("Act1SistersToTheSlaughter: Andariel is down to 87% (from 100%): not counted as a beating.", rig.Logger.Lines[^1]);
    }

    [Fact]
    public void Every_third_hard_try_asks_a_level_more_and_on_the_way_to_the_boss_too()
    {
        var rig = new PolicyRig();
        rig.Bot.Me = Character(8);
        var den = new QuestStep(QuestId.Act1DenOfEvil, minimum: 3);
        for (var i = 0; i < EscalatingLevelPolicy.TriesFirst + 1; i++)
            rig.DrivenOut(den);
        Assert.Equal(9, rig.Policy.RequiredLevel(den, Context()));
        Assert.Equal("Act1DenOfEvil: driven out 6 times; levelling to 9 first.", rig.Logger.Lines[^1]);

        // No boss in sight on Andariel's quest: a hard try, like any other quest's.
        var andariel = new QuestStep(QuestId.Act1SistersToTheSlaughter);
        for (var i = 0; i < 6; i++)
            rig.DrivenOut(andariel);
        Assert.Equal(9, rig.Policy.RequiredLevel(andariel, Context()));
        rig.Bot.Me = Character(14);
        Assert.Equal(9, rig.Policy.RequiredLevel(andariel, Context()));
        Assert.Contains("Act1SistersToTheSlaughter: driven out 6 times; levelling to 9 first.", rig.Logger.Lines);
    }

    // (The River of Flame's waypoint won at the sixth try for the Hellforge, 30 December 2026.)
    [Fact]
    public void A_waypoint_more_begins_the_count_of_the_tries_anew()
    {
        var rig = new PolicyRig();
        rig.Bot.Me = Character(8);
        var den = new QuestStep(QuestId.Act1DenOfEvil, minimum: 3);
        for (var i = 0; i < EscalatingLevelPolicy.TriesFirst; i++)
            rig.DrivenOut(den);
        rig.Registry.Areas.Add(AreaId.ColdPlains);
        rig.DrivenOut(den);
        Assert.Equal("Act1DenOfEvil: driven out 1 times; tried again as the character is, up to 5 times.", rig.Logger.Lines[^1]);
        Assert.Equal(3, rig.Policy.RequiredLevel(den, Context()));
    }

    private sealed class Registry : IWaypointRegistry
    {
        public HashSet<AreaId> Areas { get; } = [AreaId.RogueEncampment];

        public IReadOnlySet<AreaId> Known(MainPlayer player) => Areas;

        public bool Has(MainPlayer player, AreaId area) => Areas.Contains(area);

        public bool HasBeenInAct(ActId act, ActId current) => act <= current;

        public IReadOnlyList<AreaId> WaypointsOf(ActId act) => [];

        public void Remember(AreaId area) => Areas.Add(area);

        public bool Forget(AreaId area) => Areas.Remove(area);
    }

    private sealed class ExperienceFile : IGameFileProvider
    {
        public bool Exists(string path) => path.EndsWith("experience.txt", StringComparison.OrdinalIgnoreCase);

        public byte[]? ReadFile(string path) => Exists(path) ? "Level\tAmazon\r\nMaxLvl\t99\r\n7\t1000\r\n8\t2000\r\n"u8.ToArray() : null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    [Fact]
    public void Gold_farmings_flights_and_the_levellings_are_not_the_quests()
    {
        var rig = new PolicyRig();
        var farm = new FakeGoldFarm();
        for (var i = 0; i < 6; i++)
            rig.DrivenOut(farm);
        Assert.Empty(rig.Logger.Lines);

        // Levelling: the area the character was in drove them out; the second time at the level it is too hard until the next.
        var den = new QuestStep(QuestId.Act1DenOfEvil, minimum: 3);
        rig.Progress.Levelling = true;
        rig.Bot.Me = Character(20, AreaId.OuterCloister);
        rig.DrivenOut(den);
        rig.DrivenOut(den);
        Assert.Equal(
        [
            "Driven out (in OuterCloister) while levelling in OuterCloister, the first time at level 20.",
            "Driven out (in OuterCloister) while levelling in OuterCloister: an easier area until level 21.",
        ], rig.Logger.Lines);
        Assert.True(rig.Memory.IsTooHard(AreaId.OuterCloister, 20));
        rig.DrivenOut(den);
        Assert.Equal(3, rig.Policy.RequiredLevel(den, Context()));

        // Out of mana while levelling: a trip for potions, nothing against the area.
        rig.Bot.Me = Character(20, AreaId.CatacombsLevel1);
        rig.Policy.Record(den, TryOutcome.OutOfMana);
        rig.Policy.Record(den, TryOutcome.OutOfMana);
        Assert.Equal(2, rig.Logger.Lines.Count);

        // In town while levelling: nothing counted at all.
        rig.Bot.Me = Character(20, AreaId.RogueEncampment);
        rig.DrivenOut(den);
        Assert.Equal(2, rig.Logger.Lines.Count);
    }

    // ---- The levelling (LevellingActivity) ----

    private static (FakeLevelling Bot, LevellingActivity Levelling, FakeAreas Areas, AreaDifficultyMemory Memory, ListLogger<LevellingActivity> Logger) Levelling(params AreaId[] areas)
    {
        var bot = new FakeLevelling { Me = Character(10, AreaId.RogueEncampment) };
        var choose = new FakeAreas(areas);
        var memory = new AreaDifficultyMemory();
        var logger = new ListLogger<LevellingActivity>();
        return (bot, new LevellingActivity(bot.Roles, choose, memory, logger), choose, memory, logger);
    }

    [Fact]
    public async Task The_character_levels_in_the_best_area_not_explored_and_spends_their_points()
    {
        var (bot, levelling, _, _, logger) = Levelling(AreaId.BlackMarsh, AreaId.TamoeHighland);
        bot.LevelAfterExploring[AreaId.TamoeHighland] = 11;
        bot.LevelAfterExploring[AreaId.BlackMarsh] = 12;
        await levelling.LevelUpAsync(12);
        Assert.True(levelling.Levelling);
        Assert.Null(levelling.LevellingIn);
        Assert.Equal(["travel TamoeHighland", "explore TamoeHighland", "points", "travel BlackMarsh", "explore BlackMarsh", "points"], bot.Log);
        Assert.Equal(["Level 10: levelling to 12 in BlackMarsh, TamoeHighland."], logger.Lines);
        // (The areas are cleared: what is in reach is fought before the next hop; and only while they are.)
        Assert.Equal([true, true], bot.ClearingWhileExploring);
        Assert.False(bot.Field.Clearing);
        Assert.True(levelling.IsDone(Context()));
        levelling.ActivityStarting();
        Assert.False(levelling.Levelling);
    }

    // "The boots are kept for Charsi to imbue, but why isn't it imbued then?" (2026-12-14)
    [Fact]
    public async Task A_reward_that_can_be_used_is_taken_before_the_next_area()
    {
        var (bot, _, areas, memory, logger) = Levelling(AreaId.BlackMarsh, AreaId.TamoeHighland);
        var imbue = new Errand(bot);
        var levelling = new LevellingActivity(bot.Roles, areas, memory, logger) { Errands = () => [imbue], ErrandDone = () => bot.Log.Add("told") };
        bot.LevelAfterExploring[AreaId.TamoeHighland] = 11;
        bot.LevelAfterExploring[AreaId.BlackMarsh] = 12;
        await levelling.LevelUpAsync(12);
        // (At first the character has no boots for it.)
        Assert.Equal(["travel TamoeHighland", "explore TamoeHighland", "points", "imbue", "told", "travel BlackMarsh", "explore BlackMarsh", "points"], bot.Log);
    }

    private sealed class Errand(FakeLevelling bot) : IActivity
    {
        private bool _done;

        public string Title => "Act 1: every reward";

        public string LogName => "Act1Rewards";

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public bool IsDone(ActivityContext context) => _done || !bot.Log.Contains("points");

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
        {
            _done = true;
            bot.Log.Add("imbue");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Where_the_ordinary_monsters_are_too_low_only_the_elites_are_come_for_and_the_panel_says_so()
    {
        // (An area whose monsters are too low and one whose are not, for whoever levels: the area's level against theirs decides.)
        var bot = new FakeLevelling { Me = Character(10, AreaId.RogueEncampment) };
        bot.LevelAfterExploring[AreaId.TamoeHighland] = 11;
        bot.LevelAfterExploring[AreaId.BlackMarsh] = 12;
        var reporter = new ActivityReporter();
        var roles = new LevellingRoles(bot.Reader, bot.Heart, bot, bot, bot, bot.Retreat, bot.Portals, bot, bot)
        {
            Bus = RecordingBus.Over(bot), Field = bot.Field, Reporter = reporter,
            TooLow = (area, _) => area == AreaId.TamoeHighland ? [MonsterId.Zombie, MonsterId.Skeleton] : [],
            Engagement = new Engagement(new Combat.EngagementTests.Says(() => ThreatGrade.Harmless), new MoveWorld().Queries(hurts: true), bot.Field, new WalkErrands()),
        };
        var seen = new List<(bool Only, string Why)>();
        bot.OnExplore = () => seen.Add((bot.Field.OnlyWorth is not null, reporter.Why));
        await new LevellingActivity(roles, new FakeAreas([AreaId.BlackMarsh, AreaId.TamoeHighland]), new AreaDifficultyMemory()).LevelUpAsync(12);
        Assert.Equal([true, false], seen.Select(s => s.Only));
        // (Each trip a task of the panel's tree: the outermost reason while the character is in it.)
        Assert.Equal("skipping the Zombie and the Skeleton of TamoeHighland: too low to give experience; after the champions, uniques and bosses  ·  levelling to 12 in TamoeHighland", seen[0].Why);
        Assert.Equal("levelling to 12 in BlackMarsh", seen[1].Why);
        Assert.Empty(reporter.Reasons);
        Assert.Null(bot.Field.OnlyWorth);
    }

    [Fact]
    public void What_an_area_gave_is_told_in_experience_and_in_levels()
    {
        static MainPlayer At(int experience) => new() { Stats = new StatList([new Stat(StatId.Level, 58), new Stat(StatId.Experience, experience)]) };
        static (long, long)? Span(int level) => level == 58 ? (1000, 3000) : null;
        Assert.Equal($"+{500:#,0} experience (25.0% of a level), 50% of the way to 59".Replace("25.0", $"{25.0:F1}"), LevellingActivity.Gained(At(1500), At(2000), Span));
        Assert.Equal("+500 experience", LevellingActivity.Gained(At(1500), At(2000), null));
        Assert.Null(LevellingActivity.Gained(new MainPlayer(), At(2000), Span));
        Assert.Null(LevellingActivity.Gained(At(1500), null, Span));
    }

    [Fact]
    public async Task Every_area_explored_a_new_game_brings_the_monsters_back()
    {
        var (bot, levelling, _, _, _) = Levelling(AreaId.TamoeHighland);
        bot.Me = Character(10, AreaId.TamoeHighland);
        // The first exploration gives no level; after the new game, the second does.
        bot.LevelAfterExploring[AreaId.TamoeHighland] = 10;
        bot.OnNewGame = () => bot.LevelAfterExploring[AreaId.TamoeHighland] = 11;
        levelling.TargetLevel = 11;
        Assert.False(levelling.IsDone(Context()));
        await levelling.RunAsync(Context());
        Assert.Equal(
        [
            "travel TamoeHighland", "explore TamoeHighland", "points", "new game",
            "travel TamoeHighland", "explore TamoeHighland", "points",
        ], bot.Log);
        Assert.True(levelling.IsDone(Context()));
    }

    [Fact]
    public async Task Too_dangerous_out_by_portal_and_the_next_area()
    {
        var (bot, levelling, _, _, _) = Levelling(AreaId.BlackMarsh, AreaId.TamoeHighland);
        bot.TooDangerous.Add(AreaId.TamoeHighland);
        bot.LevelAfterExploring[AreaId.BlackMarsh] = 11;
        await levelling.LevelUpAsync(11);
        Assert.Equal(["travel TamoeHighland", "explore TamoeHighland", "retreat Too dangerous here", "travel BlackMarsh", "explore BlackMarsh", "points"], bot.Log);
        // The portal the character came home by leads back to the danger: forgotten.
        Assert.Null(bot.Portals.Area);
    }

    [Fact]
    public async Task Areas_too_hard_at_their_level_give_way_to_easier_ones_elsewhere()
    {
        var (bot, levelling, areas, memory, logger) = Levelling(AreaId.RiverOfFlame);
        memory.DrivenOut(AreaId.RiverOfFlame, 10);
        memory.DrivenOut(AreaId.RiverOfFlame, 10);
        areas.Easier = [AreaId.Travincal];
        bot.LevelAfterExploring[AreaId.Travincal] = 11;
        await levelling.LevelUpAsync(11);
        Assert.Contains("Driven out of RiverOfFlame while levelling: levelling in Travincal instead.", logger.Lines);
        Assert.Equal(["travel Travincal", "explore Travincal", "points"], bot.Log);
    }

    [Fact]
    public async Task Tristram_is_entered_through_the_stones_and_avoided_areas_come_last()
    {
        var (bot, levelling, _, _, _) = Levelling(AreaId.TowerCellarLevel1, AreaId.Tristram);
        await bot.AvoidAsync(AreaId.Tristram);
        bot.LevelAfterExploring[AreaId.TowerCellarLevel1] = 11;
        await levelling.LevelUpAsync(11);
        Assert.Equal(["travel TowerCellarLevel1", "explore TowerCellarLevel1", "points"], bot.Log);

        var (bot2, levelling2, _, _, _) = Levelling(AreaId.Tristram);
        await bot2.AvoidAsync(AreaId.Tristram);
        bot2.LevelAfterExploring[AreaId.Tristram] = 11;
        await levelling2.LevelUpAsync(11);
        Assert.Equal(["into Tristram", "explore Tristram", "points"], bot2.Log);
    }

    // ---- Where to level (LevellingAreaSelector) ----

    [Fact]
    public void Act_1_normal_levels_in_the_den_then_tristram_once_cain_is_free_else_the_tower()
    {
        var bot = new FakeLevelling();
        var selector = bot.Selector(new GameDatabase(new NoFiles()), new AreaDifficultyMemory());
        Assert.Equal([AreaId.DenOfEvil], selector.Choose(Context(), 5));
        Assert.Equal(5, selector.Choose(Context(), 6).Count);
        Assert.Equal(AreaId.TowerCellarLevel5, selector.Choose(Context(), 14)[^1]);
        bot.Done.Add(QuestId.Act1TheSearchForCain);
        Assert.Equal([AreaId.Tristram], selector.Choose(Context(), 14));
    }

    [GoldenFact]
    public void Easier_elsewhere_is_the_two_waypoint_areas_with_the_most_monster_level_below_the_too_hard_ones()
    {
        var data = GoldenGame.Install!.Data;
        var bot = new FakeLevelling { Me = Character(34, AreaId.PandemoniumFortress) };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3, ActId.Act4]);
        foreach (var level in data.Levels.Where(l => l.Act <= ActId.Act4))
            bot.Waypoints.Add(level.Id);
        var memory = new AreaDifficultyMemory();
        var selector = bot.Selector(data, memory);
        int Monsters(AreaId a) => data.Levels.Find(a)!.MonsterLevelIn(Difficulty.Normal);
        var easier = selector.EasierThan([AreaId.ChaosSanctuary, AreaId.RiverOfFlame], 34);
        Assert.Equal(2, easier.Count);
        var below = Math.Min(Monsters(AreaId.ChaosSanctuary), Monsters(AreaId.RiverOfFlame));
        Assert.All(easier, a => Assert.True(Monsters(a) < below && !a.IsTown()));
        Assert.True(Monsters(easier[0]) <= Monsters(easier[1]));
        // One of them too hard at their level: the next one down instead.
        memory.DrivenOut(easier[1], 34);
        memory.DrivenOut(easier[1], 34);
        Assert.DoesNotContain(easier[1], selector.EasierThan([AreaId.ChaosSanctuary, AreaId.RiverOfFlame], 34));
    }

    [GoldenFact]
    public void Another_act_s_higher_monsters_are_levelled_on_where_they_are_safe_for_them()
    {
        var data = GoldenGame.Install!.Data;
        var bot = new FakeLevelling { Me = Character(65, AreaId.KurastDocks), Town = AreaId.KurastDocks, Act = new() { Act = ActId.Act3, Difficulty = Difficulty.Nightmare } };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3, ActId.Act4]);
        foreach (var level in data.Levels.Where(l => l.Act <= ActId.Act4))
            bot.Waypoints.Add(level.Id);
        var memory = new AreaDifficultyMemory();
        bot.Safe = a => a is AreaId.CityOfTheDamned or AreaId.OuterSteppes;
        Assert.Equal(AreaId.CityOfTheDamned, bot.Selector(data, memory).Choose(Context(), 65)[^1]);
        Assert.DoesNotContain(AreaId.ChaosSanctuary, bot.Selector(data, memory).Choose(Context(), 65));
        // (By what a kill gives them there: more than three times a kill in the act the character is in.)
        var gives = bot.Selector(data, memory);
        Assert.NotEmpty(gives.TooLowIn(AreaId.DisusedReliquary, 65));
        Assert.Empty(gives.TooLowIn(AreaId.DisusedReliquary, 60));
        Assert.Empty(gives.TooLowIn(AreaId.CityOfTheDamned, 65));
        Assert.True(gives.ExperienceOf(AreaId.CityOfTheDamned, 65) > 3 * gives.ExperienceOf(AreaId.DisusedReliquary, 65));
        // Nothing of it safe: the act the character is in.
        bot.Safe = _ => false;
        Assert.DoesNotContain(bot.Selector(data, memory).Choose(Context(), 65), a => data.Levels.Find(a)!.Act == ActId.Act4);
    }

    // ---- The funds requests and the selector ----

    [Fact]
    public void What_is_bought_is_not_farmed_for_any_more()
    {
        var funds = new FundsRequests();
        funds.Request(26_230, "the mercenary's resurrection");
        funds.Bought("a mercenary");
        Assert.NotNull(funds.Open);
        funds.Bought("the mercenary's resurrection");
        Assert.Null(funds.Open);

        // Bought while it is farmed for: the farming is over.
        funds.Request(26_230, "the mercenary's resurrection");
        funds.BeginFarming();
        funds.Bought("the mercenary's resurrection");
        Assert.False(funds.Farming);
        Assert.Equal((null, 0), (funds.Goal, funds.Target));
    }

    // (The mercenary bought with the last of the gold, dead again half a minute later, and the boss whole again when the next was paid for: run4060 04:53-05:02,
    // 25 December 2026.)
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)] // a hurt boss waits: back to it at once
    [InlineData(false, false, false)]
    public void What_is_needed_again_soon_is_farmed_for_once_more(bool onceMore, bool hurries, bool farmsOn)
    {
        var (gold, needed) = (5_000, onceMore);
        var funds = new FundsRequests { Held = () => (gold, 10_000_000), OnceMore = () => needed, Hurries = () => hurries };
        funds.Request(28_000, "the mercenary's resurrection");
        funds.BeginFarming();
        // (Alive again, they are not needed any more as it is asked.)
        (gold, needed) = (8_000, false);
        funds.Bought("the mercenary's resurrection");
        Assert.Equal(farmsOn, funds.Farming);
        Assert.Equal(farmsOn ? 28_000 : 0, funds.Target);

        // Once more only, and not when the gold is there.
        if (farmsOn)
            funds.Bought(funds.Goal!.ForWhat);
        Assert.False(funds.Farming);
    }

    [Fact]
    public void A_hurt_boss_waits_only_as_long_as_its_life_is_kept()
    {
        var at = new DateTime(2026, 12, 25, 4, 53, 4, DateTimeKind.Utc);
        var sanctuary = new D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress { HurtSeenAt = at };
        Assert.False(sanctuary.HurtBossWaits(at));
        sanctuary.Open.Add(ObjectId.DiabloSeal4);
        sanctuary.Alive.Add(38);
        Assert.True(sanctuary.HurtBossWaits(at.AddMinutes(3)));
        Assert.False(sanctuary.HurtBossWaits(at.AddMinutes(5)));
        sanctuary.Dead.Add(38);
        Assert.False(sanctuary.HurtBossWaits(at));
    }

    [Theory]
    [InlineData(50_000, 20_000, 3, 10_650_000, 110_000)] // the user's example
    [InlineData(50_000, 20_000, 1, 10_650_000, 50_000)]
    [InlineData(50_000, 20_000, 3, 80_000, 80_000)] // no more than purse and stash hold
    [InlineData(50_000, 20_000, 3, 30_000, 50_000)] // and never less than the thing costs
    [InlineData(50_000, 50_000, 3, 10_650_000, 50_000)]
    [InlineData(50_000, 343_098, 3, 10_650_000, 343_098)] // nothing missing, nothing farmed
    public void The_goal_is_what_the_character_has_and_what_is_missing_three_times(int needed, int had, double times, long holds, int target) =>
        Assert.Equal(target, FundsGoal.For("a base", needed, had, times, holds).Target);

    [Fact]
    public void A_goal_is_fixed_as_its_farming_starts_and_stands_for_one_named_purchase()
    {
        var logger = new ListLogger<FundsRequests>();
        var gold = 20_000;
        var funds = new FundsRequests(0, logger) { Held = () => (gold, 10_000_000) };
        Assert.Equal((null, 0), (funds.Open, funds.Target));
        funds.Request(12_000, "a mercenary");
        funds.Request(50_000, "a Monarch for Spirit");
        funds.Request(15_000, "a mercenary");
        Assert.Equal(new FundsRequest(50_000, "a Monarch for Spirit"), funds.Open);
        funds.BeginFarming();
        Assert.True(funds.Farming);
        Assert.Null(funds.Open);
        Assert.Equal(new FundsGoal("a Monarch for Spirit", 50_000, 20_000, 110_000), funds.Goal);
        Assert.Equal($"Gold for a Monarch for Spirit: {20_000:N0} of {110_000:N0} ({50_000:N0} needed).", logger.Lines[^1]);
        // It does not grow as the character earns, nor by what is asked for meanwhile.
        gold = 60_000;
        funds.Request(55_000, "a Monarch for Spirit");
        funds.Request(200_000, "something dearer");
        Assert.Equal(110_000, funds.Target);
        Assert.Null(funds.Open);
        funds.Satisfied();
        Assert.False(funds.Farming);
        Assert.Equal((null, null, 0), (funds.Open, funds.Goal, funds.Target));
    }

    [Fact]
    public void A_request_made_by_a_later_check_puts_gold_farming_first_as_the_second_ask_did()
    {
        PriorityActivitySelector[] selectors = [new(), new(new FundsRequests())];
        foreach (var selector in selectors)
        {
            var funds = new FundsRequests();
            var farm = new FakeGoldFarm { Done = () => funds.Open is null };
            var den = new QuestStep(QuestId.Act1DenOfEvil) { Done = true };
            var izual = new QuestStep(QuestId.Act4TheFallenAngel) { OnIsDone = () => funds.Request(50_000, "the Leaf staff") };
            var selectorWithFunds = selector == selectors[1] ? new PriorityActivitySelector(funds) : selector;
            var choice = selectorWithFunds.Next([farm, den, izual], Context());
            Assert.Same(farm, choice!.Activity);
            Assert.Equal("the next quest not done: Gold farming", choice.Reason);
        }

        // No request: the first not done.
        var none = new FundsRequests();
        var quest = new QuestStep(QuestId.Act1DenOfEvil);
        Assert.Same(quest, new PriorityActivitySelector(none).Next([new FakeGoldFarm(), quest], Context())!.Activity);
        // A request that is not farmed (the gold is there): the first not done.
        none.Request(100, "nothing");
        Assert.Same(quest, new PriorityActivitySelector(none).Next([new FakeGoldFarm(), quest], Context())!.Activity);
    }

    // ---- Gold farming (GoldFarmRun) ----

    // (Stage 69, step 17: the ILegacyFarming seam is retired; the fake of it became fakes of the roles the farm runs take,
    // each step noted as before; the field's mode is the real one, noted as the reaches are set with it.)
    private sealed class FakeFarming : ITraveler, ILevelExplorer, IActMap, IWaypointRegistry, INewGames, IQuestLoot, ICarriedItems, ICountessTargets,
        IBossFight, IObjectReach, IPickupReach
    {
        private readonly FakeGame _game = new() { Player = Character(20, AreaId.RogueEncampment) };
        private readonly FieldMode _field = new();
        private int _pickupReach = 15;

        public List<string> Log { get; } = [];

        public GeneratedAct Act { get; set; } = new() { Act = ActId.Act1, Difficulty = Difficulty.Normal };

        public GeneratedAct? KnownAct => Act;

        public AreaId Town { get; set; } = AreaId.RogueEncampment;

        public MainPlayer Me
        {
            get => _game.Player!;
            set => _game.Player = value;
        }

        public int PotionsInBelt
        {
            set => _game.Inventory = _game.Inventory with
            {
                Belt = new Belt { Items = [.. Enumerable.Range(0, value).Select(i => new Item { Id = new UnitId((uint)(900 + i)), Position = new Point(i % 4, i / 4) })] },
            };
        }

        // (A hundred of it carried, the rest stashed: both count.)
        public int GoldHeld
        {
            get => _game.Inventory.Gold + _game.Inventory.StashGold.Sum();
            set => _game.Inventory = new Inventory { Gold = Math.Min(value, 100), StashGold = [value - Math.Min(value, 100)] };
        }

        public List<Monster> Monsters => _game.Monsters;

        public List<Monster> Corpses => _game.Corpses;

        public HashSet<ActId> ActsBeenIn { get; } = [ActId.Act1];

        public HashSet<ItemId> Items { get; } = [];

        public CountessRunewordPlan? Target { get; set; }

        public int TargetsWorkedOut { get; private set; }

        public int ObjectReach { get; set; } = 12;

        public int PickupReach
        {
            get => _pickupReach;
            set
            {
                _pickupReach = value;
                Log.Add($"{(_field.NoPotions ? "no potions" : "potions")}, chests within {ObjectReach}, drops within {value}");
            }
        }

        private FarmRoles Roles => new(_game.Reader, this, this, this, this, this) { Bus = RecordingBus.Over(this) };

        public GoldFarmRun GoldFarm(GameDatabase data, IFundsRequests funds, ILogger<GoldFarmRun>? logger = null, GoldHunt? hunt = null, Func<bool>? bossWaits = null, Func<bool>? keepsGame = null, Func<bool>? hurries = null) =>
            new(Roles, FakeGame.Heart(() => Me), this, RecordingBus.Over(this), new FarmingMode(_field, this, this), data, funds, logger: logger) { Hunt = hunt, BossWaits = bossWaits, KeepsGame = keepsGame, Hurries = hurries };

        public BossRun Countess(IGameClock clock, BossRunState state, ILogger<BossRun>? logger = null, FarmRounds? rounds = null, Func<bool>? keepsGame = null) =>
            new(Roles, this, this, clock, BossRuns.CountessForRunewordRunes, state, Options, logger) { Rounds = rounds, KeepsGame = keepsGame };

        public BossRunOptions? Options { get; init; }

        public bool HasItem(ItemId item) => Items.Contains(item);

        public int KeysCarried() => throw new NotSupportedException("The farm runs ask no keys.");

        public int TownPortals() => throw new NotSupportedException("The farm runs ask no town portals.");

        public double LowestDurability() => throw new NotSupportedException("The farm runs ask no durability.");

        public CountessRunewordPlan? CountessTarget(Difficulty difficulty, double minGain, double maxRuns = 30)
        {
            TargetsWorkedOut++;
            return Target;
        }

        bool ITraveler.HasRouteToTown(AreaId from) => throw new NotSupportedException("The farm runs ask no way home on foot.");

        Task ITraveler.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken)
        {
            Log.Add($"travel {area}");
            return Task.CompletedTask;
        }

        Task ITraveler.GoToAsync(Point target, int arriveWithin, Func<bool>? until, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The farm runs ask no walk as a traveller.");

        Task ILevelExplorer.ExploreAsync(Func<bool>? until, CancellationToken cancellationToken)
        {
            Log.Add($"explore{(until?.Invoke() == true ? " (found)" : "")}");
            OnExplore?.Invoke();
            return CutShort ? throw new InvalidOperationException("low life") : Task.CompletedTask;
        }

        void IQuestLoot.KeepQuestItem(ItemId item) => throw new NotSupportedException("The farm runs keep no quest item.");

        public FieldMode Field => _field;

        public Action? OnExplore { get; set; }

        /// <summary>The level left in the middle, as a low life does.</summary>
        public bool CutShort { get; set; }

        Task IQuestLoot.PickUpNearbyAsync(int range, CancellationToken cancellationToken)
        {
            Log.Add($"pick up {range}");
            return Task.CompletedTask;
        }

        Task<bool> IBossFight.FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken)
        {
            Log.Add($"fight {name}");
            return Task.FromResult(true);
        }

        public Task<bool> KillBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken)
        {
            Log.Add($"kill {name} and take their drop");
            return Task.FromResult(true);
        }

        public Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken)
        {
            Assert.Same(TownVisitProfile.Full, profile);
            Log.Add("town visit");
            return Task.CompletedTask;
        }

        Task INewGames.NewGameAsync(Difficulty? difficulty, CancellationToken cancellationToken)
        {
            Log.Add($"new game{(difficulty is { } on ? $" on {on}" : "")}");
            Act = new GeneratedAct { Act = Act.Act, Difficulty = difficulty ?? Act.Difficulty };
            _game.Difficulty = Act.Difficulty;
            return Task.CompletedTask;
        }

        async Task<bool> INewGames.NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken)
        {
            await ((INewGames)this).NewGameAsync(difficulty, cancellationToken);
            return true;
        }

        Task<bool> INewGames.StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The farm runs start no game from the character selection.");

        IReadOnlySet<AreaId> IWaypointRegistry.Known(MainPlayer player) => throw new NotSupportedException("The farm runs ask no waypoint.");

        bool IWaypointRegistry.Has(MainPlayer player, AreaId area) => throw new NotSupportedException("The farm runs ask no waypoint.");

        bool IWaypointRegistry.HasBeenInAct(ActId act, ActId current) => ActsBeenIn.Contains(act);

        IReadOnlyList<AreaId> IWaypointRegistry.WaypointsOf(ActId act) => throw new NotSupportedException("The farm runs ask no waypoint.");

        void IWaypointRegistry.Remember(AreaId area) => throw new NotSupportedException("The farm runs record no waypoint.");

        bool IWaypointRegistry.Forget(AreaId area) => throw new NotSupportedException("The farm runs forget no waypoint.");
    }

    // (Diablo left at 55 % for the tombs' gold, run3881 22:47:33, 22 December 2026.)
    [Fact]
    public void A_boss_the_portal_leads_back_to_comes_before_gold()
    {
        var bot = new FakeFarming { GoldHeld = 3_300, Me = Character(27) };
        var funds = new FundsRequests(0) { Held = () => (bot.GoldHeld, 10_000_000) };
        var waits = true;
        var run = bot.GoldFarm(new GameDatabase(new NoFiles()), funds, bossWaits: () => waits);
        funds.Request(9_554, "a mercenary");
        Assert.True(run.IsDone(Context()));
        Assert.False(funds.Farming);
        Assert.NotNull(funds.Open);
        // The boss done with: the gold it still waits for.
        waits = false;
        Assert.False(run.IsDone(Context()));

        // Nothing left for potions: the boss first all the same, and farmed for once none waits.
        var poor = new FakeFarming { GoldHeld = 900, Me = Character(27) };
        Assert.True(poor.GoldFarm(new GameDatabase(new NoFiles()), new FundsRequests(0) { Held = () => (poor.GoldHeld, 10_000_000) }, bossWaits: () => true).IsDone(Context()));
        Assert.False(poor.GoldFarm(new GameDatabase(new NoFiles()), new FundsRequests(0) { Held = () => (poor.GoldHeld, 10_000_000) }, bossWaits: () => false).IsDone(Context()));
    }

    // (Farming on for three times what the mercenary lacked, a new game at its end, with De Seis's seal open; run4028 21:52:38, 24 December 2026.)
    [Fact]
    public void With_the_seals_open_gold_is_farmed_only_until_the_purchase_is_paid_for()
    {
        var bot = new FakeFarming { GoldHeld = 3_300, Me = Character(27) };
        var funds = new FundsRequests(0) { Held = () => (bot.GoldHeld, 10_000_000) };
        var open = true;
        var run = bot.GoldFarm(new GameDatabase(new NoFiles()), funds, keepsGame: () => open);
        funds.Request(9_554, "a mercenary");
        Assert.False(run.IsDone(Context()));
        Assert.True(funds.Target > 9_554);
        bot.GoldHeld = 9_554;
        open = false;
        Assert.False(run.IsDone(Context()));
        open = true;
        Assert.True(run.IsDone(Context()));
        Assert.False(funds.Farming);
    }

    // (Back to the Infector of Souls with 1,998 gold and an empty belt, and out of the game: run4063 05:43:41-05:44:09, 25 December 2026.)
    [GoldenFact]
    public void Too_little_gold_for_potions_is_farmed_before_a_boss_whose_game_the_hunt_keeps()
    {
        var bot = new FakeFarming { GoldHeld = 900, Me = Character(50) };
        var funds = new FundsRequests(0) { Held = () => (bot.GoldHeld, 10_000_000) };
        var hunt = new GoldHunt(new Session.FakeClock());
        var keeps = false;
        var run = bot.GoldFarm(GoldenGame.Install!.Data, funds, hunt: hunt, bossWaits: () => true, keepsGame: () => keeps);
        Assert.True(run.IsDone(Context())); // (a new game would lose the boss)
        keeps = true;
        bot.GoldHeld = 4_000;
        Assert.True(run.IsDone(Context())); // (enough for potions)
        bot.GoldHeld = 900;
        // (With the belt filled it is back to the boss, and with an empty one for potions alone, not the mercenary's price: run4238 09:06:22, 27 December 2026.)
        funds.Request(63_240, "the mercenary's resurrection");
        bot.PotionsInBelt = 2;
        Assert.True(run.IsDone(Context()));
        bot.PotionsInBelt = 1;
        Assert.False(run.IsDone(Context()));
        Assert.Equal("repairs and potions", funds.Goal?.ForWhat);
    }

    // (Baal's second wave down to its cold mages, and three times what was asked for farmed for; run4301 03:11:56-03:20:51, 28 December 2026.)
    [Fact]
    public void With_a_boss_to_go_back_to_a_hunt_under_way_ends_once_the_purchase_is_paid_for()
    {
        var bot = new FakeFarming { GoldHeld = 3_300, Me = Character(27) };
        var funds = new FundsRequests(0) { Held = () => (bot.GoldHeld, 10_000_000) };
        var waits = false;
        var run = bot.GoldFarm(new GameDatabase(new NoFiles()), funds, bossWaits: () => waits);
        funds.Request(9_554, "a mercenary");
        Assert.False(run.IsDone(Context()));
        waits = true;
        Assert.False(run.IsDone(Context()));
        bot.GoldHeld = 9_554;
        Assert.True(run.IsDone(Context()));
    }

    [Fact]
    public void While_a_hurt_boss_waits_gold_is_farmed_only_until_the_purchase_is_paid_for()
    {
        var bot = new FakeFarming { GoldHeld = 3_300, Me = Character(27) };
        var funds = new FundsRequests(0) { Held = () => (bot.GoldHeld, 10_000_000) };
        var hurt = false;
        var run = bot.GoldFarm(new GameDatabase(new NoFiles()), funds, hurries: () => hurt);
        funds.Request(9_554, "a mercenary");
        Assert.False(run.IsDone(Context()));
        bot.GoldHeld = 9_554;
        Assert.False(run.IsDone(Context()));
        hurt = true;
        Assert.True(run.IsDone(Context()));
    }

    [Fact]
    public void Gold_is_farmed_for_repairs_when_broke_and_for_a_named_purchase_only()
    {
        var bot = new FakeFarming { GoldHeld = 900, Me = Character(10) };
        var funds = new FundsRequests(0) { Held = () => (bot.GoldHeld, 10_000_000) };
        var logger = new ListLogger<GoldFarmRun>();
        var run = bot.GoldFarm(new GameDatabase(new NoFiles()), funds, logger);
        Assert.True(run.IsDone(Context()));
        bot.Me = Character(11);
        Assert.False(run.IsDone(Context()));
        Assert.Equal($"Gold for repairs and potions: {900:N0} of {13_200:N0} ({5_000:N0} needed)", run.Title);
        bot.GoldHeld = 13_199;
        Assert.False(run.IsDone(Context()));
        bot.GoldHeld = 13_200;
        Assert.True(run.IsDone(Context()));
        Assert.Equal(["Gold: 13200: done farming."], logger.Lines);

        // With nothing to buy, none is farmed, however little more the character has than nothing.
        bot.GoldHeld = 1_000;
        Assert.True(run.IsDone(Context()));

        // A purchase waiting: farmed for; one already affordable is dropped.
        funds.Request(12_000, "a mercenary");
        bot.GoldHeld = 8_000;
        Assert.False(run.IsDone(Context()));
        Assert.Equal($"Gold for a mercenary: {8_000:N0} of {20_000:N0} ({12_000:N0} needed)", run.Title);
        bot.GoldHeld = 20_000;
        Assert.True(run.IsDone(Context()));
        funds.Request(6_000, "a cheap thing");
        Assert.True(run.IsDone(Context()));
        Assert.Null(funds.Open);
        Assert.False(funds.Farming);
    }

    [GoldenFact]
    public async Task A_gold_farm_round_clears_a_spot_sells_in_town_and_starts_a_new_game()
    {
        var bot = new FakeFarming { GoldHeld = 100, Me = Character(14) };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3]);
        var run = bot.GoldFarm(GoldenGame.Install!.Data, new FundsRequests());
        Assert.False(run.IsDone(Context()));
        await run.RunAsync(Context());
        // Two acts below the latest (Act 3): Act 1's Pit, both its levels.
        Assert.Equal(
        [
            "no potions, chests within 30, drops within 25", "travel PitLevel1", "explore", "pick up 30", "travel PitLevel2", "explore", "pick up 30",
            "travel RogueEncampment", "town visit", "new game", "potions, chests within 12, drops within 15",
        ], bot.Log);
    }

    [GoldenFact]
    public async Task A_gold_farm_round_ends_where_the_gold_is_there()
    {
        var bot = new FakeFarming { GoldHeld = 6_000, Me = Character(14) };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3]);
        await bot.GoldFarm(GoldenGame.Install!.Data, new FundsRequests()).RunAsync(Context());
        Assert.Equal(["travel PitLevel1", "explore (found)", "pick up 30", "travel RogueEncampment", "town visit"], bot.Log[1..^1]);
    }

    [GoldenFact]
    public async Task A_farming_spot_that_does_not_pay_gives_way_to_an_easier_one_until_the_character_levels()
    {
        // Level 61 on Nightmare with Act 4 reached: the tombs (monster level 49), every round there cut short for nothing.
        var bot = new FakeFarming { GoldHeld = 0, Me = Character(61), Act = new GeneratedAct { Act = ActId.Act2, Difficulty = Difficulty.Nightmare } };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3, ActId.Act4]);
        var run = bot.GoldFarm(GoldenGame.Install!.Data, new FundsRequests());
        async Task<string> CutShort()
        {
            bot.Log.Clear();
            bot.CutShort = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => run.RunAsync(Context()));
            return bot.Log[1];
        }

        Assert.Equal("travel TalRashasTomb1", await CutShort());
        Assert.Equal("travel TalRashasTomb1", await CutShort());
        Assert.NotEqual("travel TalRashasTomb1", await CutShort());
        // A round cut short that paid all the same is a good one.
        bot.GoldHeld += 20_000;
        var paying = await CutShort();
        bot.GoldHeld += 20_000;
        Assert.Equal(paying, await CutShort());
        // A new level: the tombs tried again.
        bot.Me = Character(62);
        Assert.Equal("travel TalRashasTomb1", await CutShort());
        // At 58 the tombs are no spot for them at all: the Jail (41), three levels of it with more leaders than the Sewers (43).
        bot.Me = Character(58);
        Assert.Equal("travel JailLevel1", await CutShort());
    }

    // ("The round in JailLevel1 was cut short and earned -23634 gold": the mercenary paid out of it; run4435 14:17:00, 29 December 2026.)
    [GoldenFact]
    public async Task A_round_whose_gold_bought_what_it_was_farmed_for_is_not_held_against_its_spot()
    {
        var bot = new FakeFarming { GoldHeld = 0, Me = Character(61), Act = new GeneratedAct { Act = ActId.Act2, Difficulty = Difficulty.Nightmare } };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3, ActId.Act4]);
        var funds = new FundsRequests { Held = () => (bot.GoldHeld, 100_000), OnceMore = () => true };
        funds.Request(30_000, "the mercenary's resurrection");
        var run = bot.GoldFarm(GoldenGame.Install!.Data, funds);
        Assert.False(run.IsDone(Context()));
        async Task<string> CutShort()
        {
            bot.Log.Clear();
            bot.CutShort = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => run.RunAsync(Context()));
            return bot.Log[1];
        }

        Assert.Equal("travel TalRashasTomb1", await CutShort());
        funds.Bought("the mercenary's resurrection");
        // That one not counted, the next two are.
        Assert.Equal("travel TalRashasTomb1", await CutShort());
        Assert.Equal("travel TalRashasTomb1", await CutShort());
        Assert.NotEqual("travel TalRashasTomb1", await CutShort());
    }

    [GoldenFact]
    public async Task In_hell_gold_is_farmed_in_hell_and_in_nightmare_only_once_hell_threw_the_character_out_twice_for_nothing()
    {
        var bot = new FakeFarming { GoldHeld = 0, Me = Character(62), Act = new GeneratedAct { Act = ActId.Act2, Difficulty = Difficulty.Hell } };
        bot.ActsBeenIn.UnionWith([ActId.Act2]);
        var funds = new FundsRequests();
        var run = bot.GoldFarm(GoldenGame.Install!.Data, funds);
        Assert.False(run.IsDone(Context()));
        // Level 62, every spot of Hell above it: its lowest all the same, twice.
        bot.CutShort = true;
        for (var round = 0; round < 2; round++)
        {
            bot.Log.Clear();
            await Assert.ThrowsAsync<InvalidOperationException>(() => run.RunAsync(Context()));
            Assert.DoesNotContain("new game on Nightmare", bot.Log);
            Assert.Contains("travel JailLevel1", bot.Log);
        }

        (bot.CutShort, bot.OnExplore) = (false, () => bot.GoldHeld += funds.Target / 2);
        bot.Log.Clear();
        await run.RunAsync(Context());
        Assert.Equal("new game on Nightmare", bot.Log[0]);
        Assert.Equal("new game on Hell", bot.Log[^1]);
        Assert.True(run.IsDone(Context()));
        // Driven out of Nightmare too: home all the same.
        bot.GoldHeld = 0;
        Assert.False(run.IsDone(Context()));
        bot.Log.Clear();
        bot.CutShort = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.RunAsync(Context()));
        Assert.Equal("new game on Nightmare", bot.Log[0]);
        Assert.Equal("new game on Hell", bot.Log[^1]);
        // (A new level: Hell again.)
        (bot.Me, bot.CutShort, bot.GoldHeld) = (Character(76), false, 0);
        Assert.False(run.IsDone(Context()));
        bot.Log.Clear();
        await run.RunAsync(Context());
        Assert.DoesNotContain("new game on Nightmare", bot.Log);
    }

    // (Level 80 just reached, and the tombs, monster level 80, in place of the Jail: two seals and Lord De Seis lost with the game; run4513 12:38:49, 30 December 2026.)
    [GoldenTheory]
    [InlineData(80, false, "travel JailLevel1")]
    [InlineData(90, false, "travel TalRashasTomb1")]
    [InlineData(90, true, "travel JailLevel1")]
    public async Task In_hell_the_tombs_wait_for_a_level_well_above_theirs_and_while_the_game_is_kept_the_easiest_comes_first(int level, bool keeps, string first)
    {
        var bot = new FakeFarming { GoldHeld = 0, Me = Character(level), Act = new GeneratedAct { Act = ActId.Act4, Difficulty = Difficulty.Hell }, CutShort = true };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3, ActId.Act4]);
        var run = bot.GoldFarm(GoldenGame.Install!.Data, new FundsRequests(), hunt: new GoldHunt(new Session.FakeClock()), keepsGame: () => keeps);
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.RunAsync(Context()));
        Assert.Equal(first, bot.Log.First(l => l.StartsWith("travel", StringComparison.Ordinal)));
    }

    // (The first tomb walked through five times in one game: run3997 12:05-12:15, 24 December 2026.)
    [GoldenFact]
    public async Task A_level_emptied_in_this_game_is_not_hunted_through_again()
    {
        var bot = new FakeFarming { GoldHeld = 100, Me = Character(14) };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3]);
        var hunt = new GoldHunt(new Session.FakeClock());
        var explored = 0;
        bot.OnExplore = () => bot.CutShort = ++explored == 2;
        var run = bot.GoldFarm(GoldenGame.Install!.Data, new FundsRequests(), hunt: hunt);
        Assert.False(run.IsDone(Context()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.RunAsync(Context())); // (home from the second level)
        await run.RunAsync(Context());
        Assert.Equal(["travel PitLevel1", "travel PitLevel2", "travel PitLevel2", "travel RogueEncampment"], bot.Log.Where(l => l.StartsWith("travel", StringComparison.Ordinal)));
        hunt.ForgetGame();
        await run.RunAsync(Context());
        Assert.Equal(2, bot.Log.Count(l => l == "travel PitLevel1"));
    }

    [GoldenFact]
    public async Task A_hunt_for_gold_passes_the_rest_by_and_tells_what_it_brought()
    {
        var clock = new Session.FakeClock();
        var bot = new FakeFarming { GoldHeld = 100, Me = Character(14) };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3]);
        var hunt = new GoldHunt(clock);
        var funds = new FundsRequests();
        funds.Request(20_000, "a Monarch for Spirit");
        bot.OnExplore = () =>
        {
            Assert.NotNull(bot.Field.OnlyWorth);
            hunt.Opened();
            clock.Fake.Advance(TimeSpan.FromSeconds(60));
            bot.GoldHeld += 1_000;
        };
        var log = new ListLogger<GoldFarmRun>();
        await bot.GoldFarm(GoldenGame.Install!.Data, funds, log, hunt).RunAsync(Context());
        Assert.Null(bot.Field.OnlyWorth);
        Assert.False(hunt.On);
        Assert.StartsWith($"Gold hunt in PitLevel1: {2_000:N0} gold in {2.0:F1} minutes, {1_000:N0} a minute: 0 champions, 0 uniques and 2 chests taken,", log.Lines[^1]);
    }

    // ---- The Countess runs (BossRun) ----

    private static CountessRunewordPlan Leaf() => new(
        new RunewordPlan(new RunewordInfo("Leaf", "Leaf", true, [], [], [ItemId.TirRune, ItemId.RalRune], []), new Item { Class = ItemId.ShortStaff }, 40, false),
        [ItemId.RalRune], 4);

    // (De Seis's seal open, and a new game for an errand; run4028 21:40:29, 24 December 2026.)
    [Fact]
    public void No_countess_run_while_diablos_seals_stand_open()
    {
        var bot = new FakeFarming { Me = Character(12), Target = Leaf() };
        var open = true;
        var runs = bot.Countess(new FakeClock(), new BossRunState(), keepsGame: () => open);
        Assert.True(runs.IsDone(Context()));
        open = false;
        Assert.False(runs.IsDone(Context()));
    }

    [Fact]
    public async Task The_countess_runs_three_in_a_row_then_twenty_minutes_of_the_game()
    {
        var bot = new FakeFarming { Me = Character(12), Target = Leaf() };
        bot.Monsters.Add(new Monster { Id = new UnitId(3), Class = MonsterId.DarkStalker, Type = MonsterType.SuperUnique, Stats = new StatList([new Stat(StatId.Life, 100)]) });
        var clock = new FakeClock();
        var time = clock.Fake;
        var state = new BossRunState();
        var logger = new ListLogger<BossRun>();
        BossRun Run() => bot.Countess(clock, state, logger);
        var context = Context();

        Assert.False(Run().IsDone(context));
        Assert.Equal("Countess runes for Leaf", Run().Title);
        for (var i = 0; i < 3; i++)
        {
            Assert.False(Run().IsDone(context));
            await Run().RunAsync(context);
        }

        Assert.Equal(3, bot.Log.Count(l => l == "new game"));
        Assert.Equal(["travel TowerCellarLevel5", "explore (found)", "kill The Countess and take their drop", "new game"], bot.Log.Take(4));
        Assert.Equal("Countess runes: 3 runs done; on with the game, three more in 20 minutes if still wanted.", logger.Lines[^1]);
        Assert.Contains("run 1 of 3", logger.Lines[0], StringComparison.Ordinal);
        // Twenty minutes of the game before the next three.
        Assert.True(Run().IsDone(context));
        time.Advance(TimeSpan.FromMinutes(21));
        Assert.False(Run().IsDone(context));
    }

    // (Sixteen minutes of being driven out of the Countess's cellar for a mercenary's rune some 21 runs away: run4655 06:42:40-06:59:16, 2 January 2027.)
    [Theory]
    [InlineData(CharacterClass.Paladin, 2, false)]
    [InlineData(CharacterClass.Sorceress, 30, true)]
    public async Task Countess_runs_that_take_the_character_too_long_for_what_they_bring_are_given_up(CharacterClass who, int minutes, bool over)
    {
        var bot = new FakeFarming { Me = Character(12) with { Class = who }, Target = Leaf() };
        bot.Target = bot.Target with { Runs = bot.Target.Plan.Gain / 10 }; // (200 an hour at three minutes each)
        var (clock, state, logger) = (new FakeClock(), new BossRunState(), new ListLogger<BossRun>());
        bot.CutShort = true;
        bot.OnExplore = () => clock.Fake.Advance(TimeSpan.FromMinutes(minutes));
        Assert.False(bot.Countess(clock, state, logger).IsDone(Context()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => bot.Countess(clock, state, logger).RunAsync(Context()));
        // (One cut short counts with its time: 5 minutes and 33 for the first.)
        bot.CutShort = false;
        bot.OnExplore = null;
        await bot.Countess(clock, state, logger).RunAsync(Context());
        Assert.Equal(over, bot.Countess(clock, state, logger).IsDone(Context()));
        Assert.Equal(over, bot.Countess(clock, state, logger).IsDone(Context()));
        Assert.Equal(over ? 1 : 0, logger.Lines.Count(l => l.StartsWith("No more Countess runs for Leaf", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_first_countess_runs_wait_for_the_quests_when_asked_to()
    {
        var bot = new FakeFarming { Me = Character(12), Target = Leaf(), Options = new BossRunOptions { FirstAfter = TimeSpan.FromMinutes(20) } };
        var clock = new FakeClock();
        var state = new BossRunState();
        Assert.True(bot.Countess(clock, state).IsDone(Context()));
        clock.Fake.Advance(TimeSpan.FromMinutes(21));
        Assert.False(bot.Countess(clock, state).IsDone(Context()));
    }

    [Fact]
    public async Task The_countess_round_goes_on_where_it_was_for_each_character()
    {
        var bot = new FakeFarming { Me = Character(12), Target = Leaf() };
        bot.Monsters.Add(new Monster { Id = new UnitId(3), Class = MonsterId.DarkStalker, Type = MonsterType.SuperUnique, Stats = new StatList([new Stat(StatId.Life, 100)]) });
        var clock = new FakeClock();
        var logger = new ListLogger<BossRun>();
        var who = "Testing";
        var rounds = new FarmRounds(() => (who, Difficulty.Nightmare));
        BossRun Next() => bot.Countess(clock, new BossRunState(), logger, rounds);
        for (var run = 1; run <= 3; run++)
        {
            var countess = Next();
            Assert.False(countess.IsDone(Context()));
            await countess.RunAsync(Context());
            Assert.Contains(logger.Lines, l => l.Contains($"run {run} of 3", StringComparison.Ordinal));
        }

        // Between rounds; another character has a round of their own.
        Assert.True(Next().IsDone(Context()));
        who = "Another";
        Assert.False(Next().IsDone(Context()));
        who = "Testing";
        clock.Fake.Advance(TimeSpan.FromMinutes(21));
        Assert.False(Next().IsDone(Context()));
    }

    [Fact]
    public async Task The_countess_target_is_worked_out_every_five_minutes_and_none_means_done()
    {
        var bot = new FakeFarming { Me = Character(11) };
        var clock = new FakeClock();
        var time = clock.Fake;
        var state = new BossRunState();
        BossRun Run() => bot.Countess(clock, state);
        Assert.True(Run().IsDone(Context()));
        Assert.Equal(0, bot.TargetsWorkedOut); // below level 12
        bot.Me = Character(12);
        Assert.True(Run().IsDone(Context()));
        Assert.True(Run().IsDone(Context()));
        Assert.Equal(1, bot.TargetsWorkedOut);
        time.Advance(TimeSpan.FromMinutes(5.1));
        bot.Target = Leaf();
        Assert.False(Run().IsDone(Context()));
        Assert.Equal(2, bot.TargetsWorkedOut);

        // Every rune owned by now: nothing run, the target worked out again next time.
        bot.Items.Add(ItemId.RalRune);
        var logger = new ListLogger<BossRun>();
        await bot.Countess(clock, state, logger).RunAsync(Context());
        Assert.Empty(bot.Log);
        Assert.Equal(["Countess runes: the runes for Leaf are all owned now."], logger.Lines);
        Assert.Equal(DateTimeOffset.MinValue, state.TargetAt);
    }

    // ---- Registered (stage 69, step 17) ----

    [Fact]
    public async Task The_funds_requests_and_the_area_memory_are_the_provider_s_one_a_process()
    {
        await using var services = new ServiceCollection().AddD2Automation().BuildServiceProvider();
        var funds = services.GetRequiredService<FundsRequests>();
        Assert.Same(funds, services.GetRequiredService<IFundsRequests>());
        Assert.Same(funds, services.GetRequiredService<IGoldRequests>());
        Assert.Equal(0, funds.Target);
        Assert.NotNull(funds.Held);
        // Its farming is on the field's mode, which the repairs read.
        // (Asked for straight: the gold the character has is read from a game, and there is none here.)
        Assert.Same(funds, services.GetRequiredService<IFundsGoal>());
        Assert.Same(services.GetRequiredService<FieldMode>(), funds.FieldMode);
        Assert.Same(services.GetRequiredService<AreaDifficultyMemory>(), services.GetRequiredService<AreaDifficultyMemory>());
    }

    private static readonly ActivityContext GoalContext = new(new ActivityReporter());

    // (Stage 69: moved from GoalsTests.)
    [Fact]
    public void ReachLevel_levels_until_their_level_is_reached()
    {
        var bot = new FakeLevelling { Me = Character(12) };
        var levelling = new LevellingActivity(bot.Roles, new FakeAreas(),
            new AreaDifficultyMemory());

        var goal = D2Dotnet.Automation.Goals.Goals.ReachLevel(15, levelling);

        var reach = Assert.Single(goal.Candidates(GoalContext));
        Assert.Equal("Levelling to 15", reach.Title);
        Assert.False(reach.IsDone(GoalContext));
        Assert.False(goal.IsAchieved(GoalContext));
        Assert.True(D2Dotnet.Automation.Goals.Goals.ReachLevel(12, levelling).IsAchieved(GoalContext));
        Assert.Throws<ArgumentOutOfRangeException>(() => D2Dotnet.Automation.Goals.Goals.ReachLevel(0, levelling));
    }
}
