using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>
/// Stage 51 of the architecture's migration: the goal runner (QuestRunner.Run moved) and its selector (QuestRunner.Next): the first
/// activity not done and ready, asked twice over, with its reason; the catch ladder's handlers in order (low life or too
/// dangerous out of the game, an errand to town and the same activity again, a death brought back, stuck three times in a
/// row a new game, a stop goes on, an unexpected error out of the game and the fifth in ten minutes goes on); the
/// chores' re-pick, the levelling first, the 300 tries and the 30 deaths.
/// </summary>
public sealed class GoalRunnerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_is_put_off_comes_after_everything_else_and_not_never(bool funds)
    {
        var log = new List<string>();
        var den = new FakeActivity("Den of Evil", log) { Ready = D2Dotnet.Automation.Activities.Readiness.PutOff("the beasts are immune to cold") };
        var blocked = new FakeActivity("A way that is shut", log) { Ready = D2Dotnet.Automation.Activities.Readiness.Blocked("shut") };
        var graves = new FakeActivity("Sisters' Burial Grounds", log);
        var context = new ActivityContext(new ActivityReporter());
        var selector = new PriorityActivitySelector(funds ? new D2Dotnet.Automation.Farming.FundsRequests() : null);

        Assert.Same(graves, selector.Next([den, blocked, graves], context)?.Activity);
        graves.Done = true;
        var last = selector.Next([den, blocked, graves], context);
        Assert.Same(den, last?.Activity);
        Assert.Contains("immune to cold", last!.Reason, StringComparison.Ordinal);
        den.Done = true;
        Assert.Null(selector.Next([den, blocked, graves], context));
    }

    private class FakeActivity(string title, List<string> log) : IActivity
    {
        public string Title => title;

        public string LogName => title.Replace(" ", "", StringComparison.Ordinal);

        public bool Done { get; set; }

        public D2Dotnet.Automation.Activities.Readiness Ready { get; set; } = D2Dotnet.Automation.Activities.Readiness.Ready;

        public int Level { get; set; } = 1;

        // What each run does: throw, or mark it done (the last one repeats).
        public Queue<Func<Exception?>> Runs { get; } = new();

        public Func<Exception?>? IsDoneThrows { get; set; }

        public int IsDoneAsked { get; private set; }

        public IReadOnlyList<string> ReasonsSeen { get; private set; } = [];

        public bool IsDone(ActivityContext context)
        {
            IsDoneAsked++;
            if (IsDoneThrows?.Invoke() is { } e)
                throw e;
            return Done;
        }

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => Ready;

        public int MinimumLevel(ActivityContext context) => Level;

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
        {
            Run(context);
            return Task.CompletedTask;
        }

        public void Run(ActivityContext context)
        {
            log.Add($"run {title}");
            ReasonsSeen = [.. context.Reporter.Reasons];
            var next = Runs.Count > 1 ? Runs.Dequeue() : Runs.Count == 1 ? Runs.Peek() : () => null;
            if (next() is { } thrown)
                throw thrown;
            Done = true;
        }
    }

    // (Stage 69, step 20: was the ILegacyGoalRunner seam's fake; the role that replaced it.)
    private sealed class FakePreparation(List<string> log) : IActivityPreparation, ILifeExit
    {
        public int LevelNow { get; set; } = 10;

        public Func<string, Exception?>? ExitThrows { get; set; }

        public Func<Exception?>? RetreatThrows { get; set; }

        public Func<Exception?>? RespawnThrows { get; set; }

        public Action<IActivity, bool>? OnPrepare { get; set; }

        public Action? OnLevelUp { get; set; }

        public void BeginRun() => log.Add("begin run");

        public Task CollectRewardsAsync(CancellationToken cancellationToken = default)
        {
            log.Add("collect rewards");
            return Task.CompletedTask;
        }

        public int? ReadLevel() => LevelNow;

        public int Level() => LevelNow;

        public void Trying(IActivity activity) => log.Add($"try {activity.Title}");

        public Task PrepareAsync(IActivity activity, bool choresDone, CancellationToken cancellationToken = default)
        {
            Prepare(activity, choresDone);
            return Task.CompletedTask;
        }

        public void Prepare(IActivity activity, bool choresDone)
        {
            log.Add($"prepare {activity.Title}{(choresDone ? " (chores done)" : "")}");
            OnPrepare?.Invoke(activity, choresDone);
        }

        public Task LevelUpAsync(int level, CancellationToken cancellationToken = default)
        {
            LevelUp(level);
            return Task.CompletedTask;
        }

        public void LevelUp(int level)
        {
            log.Add($"level up to {level}");
            OnLevelUp?.Invoke();
            LevelNow = level;
        }

        public void Starting(IActivity activity) => log.Add($"start {activity.Title}");

        public Task CompletedAsync(IActivity activity, CancellationToken cancellationToken = default)
        {
            log.Add($"done {activity.Title}");
            return Task.CompletedTask;
        }

        /// <summary>False: a leaving for their life is called off at the menu (their life came back).</summary>
        public bool LifeExitLeaves { get; set; } = true;

        public Task<bool> ExitForLifeAsync(string reason, CancellationToken cancellationToken = default)
        {
            if (!LifeExitLeaves)
            {
                log.Add($"called off: {reason}");
                return Task.FromResult(false);
            }

            ExitAndRetry(reason);
            return Task.FromResult(true);
        }

        public Task ExitAndRetryAsync(string reason, CancellationToken cancellationToken = default)
        {
            ExitAndRetry(reason);
            return Task.CompletedTask;
        }

        public void ExitAndRetry(string reason)
        {
            log.Add($"exit: {reason}");
            if (ExitThrows?.Invoke(reason) is { } e)
                throw e;
        }

        public Task RetreatAsync(string reason, CancellationToken cancellationToken = default)
        {
            Retreat(reason);
            return Task.CompletedTask;
        }

        public void Retreat(string reason)
        {
            log.Add($"retreat: {reason}");
            if (RetreatThrows?.Invoke() is { } e)
                throw e;
        }

        public Task RespawnAsync(CharacterDiedException death, CancellationToken cancellationToken = default)
        {
            Respawn(death);
            return Task.CompletedTask;
        }

        public void Respawn(CharacterDiedException death)
        {
            log.Add($"respawn: {death.Message}");
            if (RespawnThrows?.Invoke() is { } e)
                throw e;
        }

        public void ClearWalkBlocks() => log.Add("clear blocks");

        public void Screenshot(string reason) => log.Add($"screenshot {reason}");
    }

    private sealed class FakeLevels(List<string> log) : IRequiredLevelPolicy, ICountsTries
    {
        public Dictionary<IActivity, int> Failed { get; } = [];

        public int DrivenOut(IActivity activity) => Failed.GetValueOrDefault(activity);

        public Dictionary<IActivity, int> Asked { get; } = [];

        public int RequiredLevel(IActivity activity, ActivityContext context) => Asked.TryGetValue(activity, out var asked) ? asked : activity.MinimumLevel(context);

        public void Record(IActivity activity, TryOutcome outcome) => log.Add($"{outcome} {activity.Title}");
    }

    private sealed class FakeGoal(params IActivity[] activities) : IGoal
    {
        public string Name => "test";

        public bool IsAchieved(ActivityContext context) => activities.All(a => a.IsDone(context));

        public IEnumerable<IActivity> Candidates(ActivityContext context) => activities;
    }

    private sealed class Rig
    {
        public List<string> Log { get; } = [];

        public FakePreparation Preparation { get; }

        public ActivityReporter Reporter { get; } = new();

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));

        public ActivityContext Context { get; }

        public GoalRunner Runner { get; }

        public FakeLevels Levels { get; }

        public Rig(Func<IActivity, bool>? last = null)
        {
            Preparation = new FakePreparation(Log);
            var levels = Levels = new FakeLevels(Log);
            Context = new ActivityContext(Reporter);
            Runner = new GoalRunner(new PriorityActivitySelector { Last = last }, GoalRunner.DefaultHandlers(Preparation, levels),
                new UnexpectedErrorHandler(Preparation, Time), levels, Reporter, Preparation);
        }

        public FakeActivity Activity(string title) => new(title, Log);
    }

    private sealed class FakeHunt(string title, List<string> log) : FakeActivity(title, log), D2Dotnet.Automation.Farming.IFundsActivity;

    private static readonly CharacterDiedException Death = new(AreaId.BloodMoor, new Point(10, 20));

    // (Levelling for the Staff of Kings with the Tainted Sun untouched: run4435, 29 December 2026.)
    [Theory]
    [InlineData(12, 1, 0, 0, "Tainted Sun")] // too hard now: the one that needs nothing of it
    [InlineData(10, 1, 1, 0, "The Staff of Kings")] // not too hard: in their order
    [InlineData(12, 12, 0, 0, "The Staff of Kings")] // both too hard: levelling for the first
    [InlineData(1, 1, 2, 1, "Tainted Sun")] // driven out twice: the other meanwhile
    [InlineData(1, 1, 2, 2, "The Staff of Kings")] // of both as often: the first again
    public void Another_quest_of_the_act_that_needs_nothing_of_one_too_hard_comes_before_levelling_for_it(int staffAsks, int sunAsks, int staffFailed, int sunFailed, string next)
    {
        var rig = new Rig();
        var services = new Quests.FakeQuestBot(AreaId.LutGholein).Services(new Quests.ListLogger());
        var (staff, sun) = (new D2Dotnet.Automation.Quests.Act2.FetchStaffOfKings(services), new D2Dotnet.Automation.Quests.Act2.TaintedSun(services));
        // (The tombs want the staff first: never before it.)
        var tombs = new D2Dotnet.Automation.Quests.Act2.HoradricStaff(services);
        (rig.Levels.Asked[staff], rig.Levels.Asked[sun]) = (staffAsks, sunAsks);
        (rig.Levels.Failed[staff], rig.Levels.Failed[sun]) = (staffFailed, sunFailed);
        var choice = rig.Runner.Next(new FakeGoal(staff, tombs, sun), rig.Context);
        Assert.Contains(next, choice!.Activity.Title, StringComparison.Ordinal);
        Assert.Equal(next == "Tainted Sun", choice.Reason.Contains("too hard at level 10", StringComparison.Ordinal));
    }

    // (The jade figurine carried for two hours: run4572-4577, 31 December 2026.)
    [Theory]
    [InlineData(AreaId.KurastDocks, true, "Golden Bird")]
    [InlineData(AreaId.FlayerJungle, true, "Blade")] // out in the field: no way home for it
    [InlineData(AreaId.KurastDocks, false, "Blade")] // none found yet: in its turn
    public async Task What_is_only_handed_over_in_the_town_the_character_stands_in_comes_first(AreaId at, bool carried, string next)
    {
        var rig = new Rig();
        var bot = new Quests.FakeQuestBot(at) { Act = ActId.Act3 };
        var services = bot.Services(new Quests.ListLogger());
        if (carried)
            bot.Carry(ItemId.AJadeFigurine);
        var (blade, bird) = (new D2Dotnet.Automation.Quests.Act3.BladeOfTheOldReligion(services), new D2Dotnet.Automation.Quests.Act3.GoldenBird(services));
        var goal = new FakeGoal(blade, bird);
        Assert.Contains(next, rig.Runner.Next(goal, rig.Context)!.Activity.Title, StringComparison.Ordinal);
        if (next != "Golden Bird")
            return;
        // (Nobody takes it: not tried again and again.)
        await bird.RunAsync(rig.Context);
        Assert.Contains("Blade", rig.Runner.Next(goal, rig.Context)!.Activity.Title, StringComparison.Ordinal);
    }

    // (Level 76 asked for the Hellforge, Diablo and Act 5 untried: run4479 01:33:24, 30 December 2026.)
    [Theory]
    [InlineData(12, 1, true, "Terror")] // the way on does not wait for it
    [InlineData(10, 1, true, "Hell's Forge")] // at the level it asks for: in their order
    [InlineData(12, 12, true, "Hell's Forge")] // the way on asks for levels too: nothing past it
    [InlineData(12, 1, false, "Terror")] // a side quest, but the way on is chosen by itself then
    public void A_side_quest_that_asks_for_a_level_gives_way_to_the_way_on(int forgeAsks, int diabloAsks, bool forgeOpen, string next)
    {
        var rig = new Rig();
        var services = new Quests.FakeQuestBot(AreaId.PandemoniumFortress) { Act = ActId.Act4 }.Services(new Quests.ListLogger());
        var act = D2Dotnet.Automation.Quests.Act4.Act4Quests.All(services, new Quests.Wearable());
        var (forge, diablo) = (act.OfType<D2Dotnet.Automation.Quests.Act4.HellsForge>().Single(), act.OfType<D2Dotnet.Automation.Quests.Act4.TerrorsEnd>().Single());
        var after = rig.Activity("Siege on Harrogath");
        (rig.Levels.Asked[forge], rig.Levels.Asked[diablo]) = (forgeAsks, diabloAsks);
        var goal = forgeOpen ? new FakeGoal(forge, diablo, after) : new FakeGoal(diablo, forge, after);
        var choice = rig.Runner.Next(goal, rig.Context);
        Assert.Contains(next, choice!.Activity.Title, StringComparison.Ordinal);
        Assert.Equal(forgeOpen && next == "Terror", choice.Reason.Contains("does not wait for it", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "Hell's Forge")]
    [InlineData(true, "Terror")] // (run4492 04:20:14, 30 December 2026)
    public void Nothing_gives_way_to_a_quest_asked_for_last(bool last, string next)
    {
        var rig = new Rig(a => last && a.Title == "Hell's Forge");
        var services = new Quests.FakeQuestBot(AreaId.PandemoniumFortress) { Act = ActId.Act4 }.Services(new Quests.ListLogger());
        var act = D2Dotnet.Automation.Quests.Act4.Act4Quests.All(services, new Quests.Wearable());
        var (forge, diablo) = (act.OfType<D2Dotnet.Automation.Quests.Act4.HellsForge>().Single(), act.OfType<D2Dotnet.Automation.Quests.Act4.TerrorsEnd>().Single());
        rig.Levels.Failed[diablo] = 2;
        Assert.Contains(next, rig.Runner.Next(new FakeGoal(diablo, forge), rig.Context)!.Activity.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void A_quest_the_way_on_needs_is_levelled_for_not_passed()
    {
        var rig = new Rig();
        var services = new Quests.FakeQuestBot(AreaId.PandemoniumFortress) { Act = ActId.Act4 }.Services(new Quests.ListLogger());
        var diablo = D2Dotnet.Automation.Quests.Act4.Act4Quests.All(services, new Quests.Wearable()).OfType<D2Dotnet.Automation.Quests.Act4.TerrorsEnd>().Single();
        rig.Levels.Asked[diablo] = 12;
        Assert.Same(diablo, rig.Runner.Next(new FakeGoal(diablo, rig.Activity("Siege on Harrogath")), rig.Context)!.Activity);
    }

    // ---- The selector (QuestRunner.Next) ----

    [Fact]
    public void The_selector_picks_the_first_not_done_with_its_reason()
    {
        var rig = new Rig();
        var (a, b, c) = (rig.Activity("Den of Evil"), rig.Activity("Sisters' Burial Grounds"), rig.Activity("Search for Cain"));
        a.Done = true;
        var choice = new PriorityActivitySelector().Next([a, b, c], rig.Context);
        Assert.Same(b, choice!.Activity);
        Assert.Equal("the next quest not done: Sisters' Burial Grounds", choice.Reason);
        b.Done = c.Done = true;
        Assert.Null(new PriorityActivitySelector().Next([a, b, c], rig.Context));
    }

    [Fact]
    public void What_is_asked_for_last_comes_after_all_the_others()
    {
        var rig = new Rig();
        var (forge, diablo) = (rig.Activity("Hell's Forge"), rig.Activity("Terror's End"));
        var selector = new PriorityActivitySelector { Last = a => a.Title == "Hell's Forge" };
        Assert.Same(diablo, selector.Next([forge, diablo], rig.Context)!.Activity);
        diablo.Done = true;
        Assert.Same(forge, selector.Next([forge, diablo], rig.Context)!.Activity);
        forge.Done = true;
        Assert.Null(selector.Next([forge, diablo], rig.Context));
    }

    [Fact]
    public void The_selector_asks_twice_over_so_a_later_check_can_put_an_earlier_one_first()
    {
        // The Leaf staff's check asks for gold farming (listed first): the first pass makes the request, the second sees it.
        var rig = new Rig();
        var gold = rig.Activity("Gold farming");
        gold.Done = true;
        var staff = rig.Activity("Leaf staff");
        staff.IsDoneThrows = () =>
        {
            gold.Done = false;
            return null;
        };
        Assert.Same(gold, new PriorityActivitySelector().Next([gold, staff], rig.Context)!.Activity);
        Assert.Equal(2, gold.IsDoneAsked);
    }

    [Fact]
    public void The_selector_passes_over_what_is_not_ready_and_never_takes_it_as_done()
    {
        var rig = new Rig();
        var (a, b, c) = (rig.Activity("A"), rig.Activity("B"), rig.Activity("C"));
        a.Ready = Readiness.NotYet("a level to reach");
        b.Ready = Readiness.Blocked("the way is shut");
        Assert.Same(c, new PriorityActivitySelector().Next([a, b, c], rig.Context)!.Activity);
        c.Done = true;
        Assert.Null(new PriorityActivitySelector().Next([a, b, c], rig.Context));
        Assert.False(new FakeGoal(a, b, c).IsAchieved(rig.Context));
    }

    // ---- The run ----

    [Fact]
    public async Task A_run_takes_each_activity_in_turn_within_its_reason()
    {
        var rig = new Rig();
        var (a, b) = (rig.Activity("Den of Evil"), rig.Activity("Blood Raven"));
        await rig.Runner.RunAsync(new FakeGoal(a, b), rig.Context);
        Assert.Equal(new[]
        {
            "try Den of Evil", "prepare Den of Evil", "start Den of Evil", "run Den of Evil", "done Den of Evil",
            "try Blood Raven", "prepare Blood Raven", "start Blood Raven", "run Blood Raven", "done Blood Raven",
        }, rig.Log);
        Assert.Equal(new[] { "the next quest not done: Blood Raven" }, b.ReasonsSeen);
        Assert.Empty(rig.Reporter.Reasons);
    }

    // (Baal's quest counted during the chores, and started all the same as the last of its goal, run3885.)
    [Fact]
    public async Task The_last_activity_done_meanwhile_is_not_started_after_the_chores()
    {
        var rig = new Rig();
        var last = rig.Activity("Eve of Destruction");
        rig.Preparation.OnPrepare = (_, _) => last.Done = true;
        await rig.Runner.RunAsync(new FakeGoal(last), rig.Context);
        Assert.Equal(["try Eve of Destruction", "prepare Eve of Destruction"], rig.Log);
    }

    [Fact]
    public async Task An_errand_goes_to_town_and_back_to_the_same_activity()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        a.Runs.Enqueue(() => new NeedTownException("No room in the inventory."));
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Contains("retreat: No room in the inventory.", rig.Log);
        Assert.DoesNotContain(rig.Log, l => l.StartsWith("DrivenOut", StringComparison.Ordinal));
        Assert.Equal(2, rig.Log.Count(l => l == "run Den of Evil"));
    }

    [Fact]
    public async Task A_flight_for_their_life_is_told_by_the_exception_not_its_words()
    {
        var rig = new Rig();
        var a = rig.Activity("Andariel");
        a.Runs.Enqueue(() => new NeedTownException("30% life, losing 90 a second: to town to heal.") { ForOwnLife = true });
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Contains("HealedInTown Andariel", rig.Log);
    }

    // (Every trip for mana was counted as one to heal; run4151 07:44:23, 26 December 2026.)
    [Fact]
    public async Task A_trip_for_mana_is_told_by_the_exception_too_and_is_not_one_to_heal()
    {
        var rig = new Rig();
        var a = rig.Activity("Prison of Ice");
        a.Runs.Enqueue(() => new NeedTownException("out of it: to town for more.") { ForMana = true });
        a.Runs.Enqueue(() => new NeedTownException("Mana for 3 casts, too little for the boss: to town for more first."));
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Single(rig.Log, l => l == "OutOfMana Prison of Ice");
        Assert.DoesNotContain("HealedInTown Prison of Ice", rig.Log);
    }

    [Fact]
    public async Task Dying_on_the_way_to_town_the_character_is_brought_back_to_life_and_goes_on()
    {
        // (run3564 21:55:24: the death on the flight to town ended the run from inside the handler.)
        var rig = new Rig();
        var a = rig.Activity("Hephasto");
        a.Runs.Enqueue(() => new NeedTownException("56% life: to town to heal.") { ForOwnLife = true });
        a.Runs.Enqueue(() => null);
        var once = true;
        rig.Preparation.RetreatThrows = () =>
        {
            if (!once)
                return null;
            once = false;
            return Death;
        };
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Single(rig.Log, l => l == $"respawn: {Death.Message}");
        Assert.Equal(2, rig.Log.Count(l => l == "run Hephasto"));
    }

    [Fact]
    public async Task Hurt_on_the_way_to_town_the_character_leaves_the_game()
    {
        var rig = new Rig();
        var a = rig.Activity("Andariel");
        a.Runs.Enqueue(() => new NeedTownException("Life is at 30%.") { ForOwnLife = true });
        a.Runs.Enqueue(() => null);
        rig.Preparation.RetreatThrows = () => new LowLifeException("Life is at 10%.");
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Single(rig.Log, l => l == "HealedInTown Andariel");
        Assert.Single(rig.Log, l => l == "DrivenOut Andariel");
        Assert.Contains("exit: Life is at 10%.", rig.Log);
    }

    [Fact]
    public async Task A_leaving_for_their_life_called_off_at_the_menu_is_not_counted_and_the_activity_goes_on()
    {
        var rig = new Rig();
        rig.Preparation.LifeExitLeaves = false;
        var a = rig.Activity("Andariel");
        a.Runs.Enqueue(() => new LowLifeException("Life is at 12%."));
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Contains("called off: Life is at 12%.", rig.Log);
        Assert.DoesNotContain("DrivenOut Andariel", rig.Log);
        Assert.Equal("done Andariel", rig.Log[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Low_life_or_danger_leaves_the_game_and_counts(bool danger)
    {
        var rig = new Rig();
        var a = rig.Activity("Andariel");
        a.Runs.Enqueue(() => danger ? new TooDangerousException("Too dangerous here.") : new LowLifeException("Life is at 12%."));
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        // (Counted once the character has left: a leaving for their life may be called off at the menu.)
        var index = rig.Log.IndexOf(danger ? "exit: Too dangerous here." : "exit: Life is at 12%.");
        Assert.True(index >= 0);
        Assert.Equal("DrivenOut Andariel", rig.Log[index + 1]);
        Assert.Equal("done Andariel", rig.Log[^1]);
    }

    [Fact]
    public async Task A_death_is_counted_and_the_character_is_brought_back()
    {
        var rig = new Rig();
        var a = rig.Activity("Andariel");
        a.Runs.Enqueue(() => Death);
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        var index = rig.Log.IndexOf("Died Andariel");
        Assert.Equal($"respawn: {Death.Message}", rig.Log[index + 1]);
    }

    [Fact]
    public async Task A_death_on_the_way_out_of_the_game_is_come_back_from()
    {
        var rig = new Rig();
        var a = rig.Activity("Andariel");
        a.Runs.Enqueue(() => new LowLifeException("Life is at 12%."));
        a.Runs.Enqueue(() => null);
        rig.Preparation.ExitThrows = _ => Death;
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Contains($"respawn: {Death.Message}", rig.Log);
    }

    [Fact]
    public async Task Dying_again_on_the_way_back_is_come_back_from_until_thirty_deaths_stop_the_run()
    {
        var rig = new Rig();
        var a = rig.Activity("Andariel");
        a.Runs.Enqueue(() => Death);
        rig.Preparation.RespawnThrows = () => Death;
        var stop = await Assert.ThrowsAsync<AutomationStoppedException>(async () => await rig.Runner.RunAsync(new FakeGoal(a), rig.Context));
        Assert.Equal("The character died 30 times; stopping.", stop.Message);
        Assert.Equal(30, rig.Log.Count(l => l.StartsWith("respawn", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Stuck_clears_the_walk_blocks_and_the_third_in_a_row_makes_a_new_game()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        for (var i = 0; i < 3; i++)
            a.Runs.Enqueue(() => new NavigationStuckException("No path."));
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Equal(3, rig.Log.Count(l => l == "clear blocks"));
        Assert.Single(rig.Log, "exit: No path. Stuck three times in a row.");
        Assert.DoesNotContain(rig.Log, l => l.StartsWith("DrivenOut", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_try_that_runs_through_starts_the_stuck_count_again()
    {
        var rig = new Rig();
        var (a, b) = (rig.Activity("A"), rig.Activity("B"));
        a.Runs.Enqueue(() => new NavigationStuckException("No path."));
        a.Runs.Enqueue(() => new NavigationStuckException("No path."));
        a.Runs.Enqueue(() => null);
        b.Runs.Enqueue(() => new NavigationStuckException("No path."));
        b.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a, b), rig.Context);
        Assert.DoesNotContain(rig.Log, l => l.StartsWith("exit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stop_goes_on()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        a.Runs.Enqueue(() => new AutomationStoppedException("End was pressed."));
        var stop = await Assert.ThrowsAsync<AutomationStoppedException>(async () => await rig.Runner.RunAsync(new FakeGoal(a), rig.Context));
        Assert.Equal("End was pressed.", stop.Message);
        Assert.DoesNotContain(rig.Log, l => l.StartsWith("exit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unexpected_error_leaves_the_game_and_the_fifth_in_ten_minutes_goes_on()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        a.Runs.Enqueue(() => new InvalidOperationException("Sequence contains no elements"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await rig.Runner.RunAsync(new FakeGoal(a), rig.Context));
        Assert.Equal(4, rig.Log.Count(l => l == "exit: Unexpected error: Sequence contains no elements"));
        Assert.Equal(5, rig.Log.Count(l => l == "screenshot error InvalidOperationException"));
    }

    [Fact]
    public async Task A_cancelled_run_ends_there_with_no_picture_and_no_new_game()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        using var stop = new CancellationTokenSource();
        a.Runs.Enqueue(() =>
        {
            stop.Cancel();
            return new TaskCanceledException();
        });
        await Assert.ThrowsAsync<TaskCanceledException>(async () => await rig.Runner.RunAsync(new FakeGoal(a), rig.Context, stop.Token));
        Assert.Equal("run Den of Evil", rig.Log[^1]);
    }

    [Fact]
    public async Task A_cancellation_that_is_not_the_run_s_is_an_unexpected_error()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        a.Runs.Enqueue(() => new TaskCanceledException("a wait of its own"));
        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Contains("exit: Unexpected error: a wait of its own", rig.Log);
    }

    [Fact]
    public async Task Unexpected_errors_ten_minutes_apart_never_stop_the_run()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        for (var i = 0; i < 6; i++)
        {
            a.Runs.Enqueue(() =>
            {
                rig.Time.Advance(TimeSpan.FromMinutes(11));
                return new InvalidOperationException("oops");
            });
        }

        a.Runs.Enqueue(() => null);
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Equal(6, rig.Log.Count(l => l == "exit: Unexpected error: oops"));
    }

    [Fact]
    public async Task Three_hundred_tries_stop_the_run()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        a.Runs.Enqueue(() => new NeedTownException("Repairs."));
        var stop = await Assert.ThrowsAsync<AutomationStoppedException>(async () => await rig.Runner.RunAsync(new FakeGoal(a), rig.Context));
        Assert.Equal("DenofEvil is still not done after 300 tries.", stop.Message);
    }

    [Fact]
    public async Task The_chores_putting_another_first_pick_again_without_their_round_again()
    {
        var rig = new Rig();
        var (gold, quest) = (rig.Activity("Gold farming"), rig.Activity("Khalim's Will"));
        gold.Done = true;
        var asked = false;
        rig.Preparation.OnPrepare = (activity, _) =>
        {
            if (activity != quest || asked)
                return;
            asked = true;
            gold.Done = false; // "Gold farming first: a mercenary"
        };
        await rig.Runner.RunAsync(new FakeGoal(gold, quest), rig.Context);
        Assert.Equal(new[]
        {
            "try Khalim's Will", "prepare Khalim's Will",
            "try Gold farming", "prepare Gold farming (chores done)", "start Gold farming", "run Gold farming", "done Gold farming",
            "try Khalim's Will", "prepare Khalim's Will", "start Khalim's Will", "run Khalim's Will", "done Khalim's Will",
        }, rig.Log);
    }

    // (To the Chaos Sanctuary with 24,126 gold and six Minor Mana Potions: run4002 13:17:18, 24 December 2026.)
    [Fact]
    public async Task The_chores_of_a_gold_hunt_are_not_those_of_the_quest_after_it()
    {
        var rig = new Rig();
        var (gold, quest) = (new FakeHunt("Gold farming", rig.Log), rig.Activity("Terror's End"));
        rig.Preparation.OnPrepare = (activity, _) => gold.Done |= activity == gold;
        await rig.Runner.RunAsync(new FakeGoal(gold, quest), rig.Context);
        Assert.Equal(new[]
        {
            "try Gold farming", "prepare Gold farming",
            "try Terror's End", "prepare Terror's End", "start Terror's End", "run Terror's End", "done Terror's End",
        }, rig.Log);
    }

    [Fact]
    public async Task Below_the_level_wanted_the_character_levels_first_within_its_reason()
    {
        var rig = new Rig();
        var a = rig.Activity("Andariel");
        a.Level = 15;
        IReadOnlyList<string> reasons = [];
        rig.Preparation.LevelNow = 12;
        rig.Preparation.OnLevelUp = () => reasons = [.. rig.Reporter.Reasons];
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Equal(new[] { "try Andariel", "prepare Andariel", "level up to 15", "try Andariel", "prepare Andariel", "start Andariel", "run Andariel", "done Andariel" }, rig.Log);
        Assert.Equal(new[] { "level 12 is below the 15 wanted for Andariel: levelling first" }, reasons);
    }

    [Fact]
    public async Task Dead_when_the_next_is_looked_for_the_character_is_brought_back_first()
    {
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        var deaths = 1;
        a.IsDoneThrows = () => deaths-- > 0 ? Death : null;
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Equal($"respawn: {Death.Message}", rig.Log[0]);
        Assert.Equal("done Den of Evil", rig.Log[^1]);
    }

    [Fact]
    public async Task Sent_to_town_while_the_next_is_looked_for_the_character_goes_and_the_choice_goes_on()
    {
        // (The quest checks read them, a read beats the survival guard: among 19 monsters it said "to town to heal", unhandled.)
        var rig = new Rig();
        var a = rig.Activity("Den of Evil");
        var heals = 1;
        a.IsDoneThrows = () => heals-- > 0 ? new NeedTownException("to town to heal") : null;
        await rig.Runner.RunAsync(new FakeGoal(a), rig.Context);
        Assert.Equal("retreat: to town to heal", rig.Log[0]);
        Assert.Equal("done Den of Evil", rig.Log[^1]);
    }

    [Fact]
    public void Too_dangerous_is_an_interrupt()
    {
        Assert.IsAssignableFrom<AutomationInterruptedException>(new TooDangerousException("Too dangerous."));
        Assert.Equal("Too dangerous.", new TooDangerousException().Message);
    }
}
