using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act3;
using D2Dotnet.Automation.Quests.Act5;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Game;
using AllGoals = D2Dotnet.Automation.Goals.Goals;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>
/// Stage 59 of docs/architecture.md: the goals a bot writer names. CompleteGame over the library's catalogue, with the
/// gold farming first and the Countess runs after Akara's respec, reproduces the SampleBot's quest list (QuestRunner.Quests)
/// quest for quest, then the next difficulty below the last; the required quests keep each act's boss line and errands;
/// CompleteAct is one act's part; the extras' places; ReachLevel, ObtainRuneword and Only.
/// </summary>
public sealed class GoalsTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    // ---- CompleteGame: the catalogue ----

    [Fact]
    public void CompleteGame_reproduces_the_bots_catalogue()
    {
        var (bot, catalog) = Catalog();
        var gold = new FundsStepActivity("Gold farming", QuestId.Act1DenOfEvil);
        var countess = new StepActivity("Countess runes", QuestId.Act1TheForgottenTower);
        var goal = AllGoals.CompleteGame(Difficulty.Hell, QuestScope.AllQuests, catalog,
            [PlacedActivity.First(gold), PlacedActivity.AfterActivity(countess, a => a is RespecActivity)]);

        var candidates = goal.Candidates(Context).ToList();

        Assert.IsType<NextDifficulty>(candidates[^1]);
        var quests = candidates[..^1];
        var old = SampleBotQuests();
        Assert.Equal(old.Count, quests.Count);
        for (var i = 0; i < old.Count; i++)
        {
            var (kind, id, title) = old[i];
            var now = quests[i];
            switch (kind)
            {
                case "GoldFarmQuest":
                    Assert.Same(gold, now);
                    continue;
                case "CountessRunesQuest":
                    Assert.Same(countess, now);
                    continue;
            }

            Assert.Equal((i, id), (i, Assert.IsAssignableFrom<IQuestActivity>(now).Quest));
            // The errands are the same kind, with the same title on the panel.
            var errand = kind switch
            {
                "RespecQuest" => typeof(RespecActivity),
                "RewardsQuest" => typeof(RewardsActivity),
                "WaypointsQuest" => typeof(CollectWaypointsActivity),
                "TravelEastQuest" => typeof(TravelEast),
                "HellGateQuest" => typeof(HellGate),
                _ => null,
            };
            if (errand is null)
                continue;
            Assert.IsType(errand, now);
            if (errand != typeof(HellGate))
                Assert.Equal((i, title), (i, now.Title));
        }

        Assert.Equal(Difficulty.Normal, bot.On);
    }

    [Fact]
    public void CompleteGame_ends_with_the_next_difficulty_only_below_the_last()
    {
        var (bot, catalog) = Catalog();

        Assert.IsType<NextDifficulty>(AllGoals.CompleteGame(Difficulty.Nightmare, QuestScope.AllQuests, catalog).Candidates(Context).Last());
        bot.On = Difficulty.Nightmare;
        Assert.IsNotType<NextDifficulty>(AllGoals.CompleteGame(Difficulty.Nightmare, QuestScope.AllQuests, catalog).Candidates(Context).Last());
        Assert.IsNotType<NextDifficulty>(AllGoals.CompleteDifficulty(QuestScope.AllQuests, catalog).Candidates(Context).Last());
        // The same next difficulty each time it is asked (its readiness reads the quests it was given).
        Assert.Same(catalog.NextDifficulty(QuestScope.AllQuests), catalog.NextDifficulty(QuestScope.AllQuests));
        Assert.NotSame(catalog.NextDifficulty(QuestScope.AllQuests), catalog.NextDifficulty(QuestScope.RequiredQuests));
    }

    // Stage 69 (step 17): what the levelling asks of the quests, over the catalogue (was the QuestRunner's, behind a seam).
    [Fact]
    public void The_levelling_asks_the_catalogue_whether_a_quest_is_done()
    {
        var (bot, catalog) = Catalog();
        var quests = new LevellingQuests(catalog, Context);
        Assert.False(quests.QuestDone(QuestId.Act1TheSearchForCain));
        Assert.False(quests.QuestDone(QuestId.Act2TaintedSun));
        Assert.False(quests.QuestDone(QuestId.Act5EveOfDestruction));

        bot.Put("Quests", new Dictionary<QuestId, QuestStatus>
        {
            [QuestId.Act1TheSearchForCain] = QuestStatus.RewardPending,
            [QuestId.Act5EveOfDestruction] = QuestStatus.RewardGranted,
        });
        // (The Tainted Sun's own check: the amulet carried, not the quest log.)
        bot.Carry(ItemId.AmuletOfTheViper);

        Assert.True(quests.QuestDone(QuestId.Act1TheSearchForCain));
        Assert.True(quests.QuestDone(QuestId.Act2TaintedSun));
        Assert.True(quests.QuestDone(QuestId.Act5EveOfDestruction));
        // One that is not in the quest log as done stays to do.
        Assert.False(quests.QuestDone(QuestId.Act1TheForgottenTower));
    }

    [Fact]
    public void CompleteGame_is_achieved_on_the_last_difficulty_with_every_quest_done()
    {
        var bot = new FakeQuestBot(AreaId.RogueEncampment);
        var services = Services(bot);
        var quest = new StepActivity("Andariel", QuestId.Act1SistersToTheSlaughter);
        var catalog = new QuestCatalog([quest], services);
        var goal = AllGoals.CompleteGame(Difficulty.Nightmare, QuestScope.AllQuests, catalog);

        Assert.Equal("Complete every quest up to Nightmare", goal.Name);
        quest.Done = true;
        Assert.False(goal.IsAchieved(Context));
        bot.On = Difficulty.Nightmare;
        Assert.True(goal.IsAchieved(Context));
        quest.Done = false;
        Assert.False(goal.IsAchieved(Context));
    }

    // ---- The scopes ----

    [Fact]
    public void The_required_quests_keep_each_act_s_boss_line_and_errands()
    {
        var (_, catalog) = Catalog();

        var required = catalog.ForDifficulty(Difficulty.Normal, QuestScope.RequiredQuests);

        // No side quest (the Den of Evil and its respec, Radament, the Golden Bird, Izual, Shenk...).
        Assert.DoesNotContain(required, a => a is IQuestActivity q && !QuestCatalog.IsRequired(q.Quest)
                                             && a is not (RewardsActivity or CollectWaypointsActivity or TravelEast or HellGate));
        Assert.DoesNotContain(required, a => a is RespecActivity);
        var quests = required.OfType<IQuestActivity>().Select(q => q.Quest).Distinct().ToList();
        Assert.Equal(
        [
            QuestId.Act1SistersToTheSlaughter, QuestId.Act2TheHoradricStaff, QuestId.Act2TaintedSun, QuestId.Act2TheSummoner,
            QuestId.Act2TheSevenTombs, QuestId.Act3KhalimsWill, QuestId.Act3TheBlackenedTemple, QuestId.Act3TheGuardian, QuestId.Act4TerrorsEnd,
            QuestId.Act5RiteOfPassage, QuestId.Act5EveOfDestruction,
        ], quests);
        // Every act's errands stay: five of each.
        Assert.Equal(5, required.Count(a => a is RewardsActivity));
        Assert.Equal(5, required.Count(a => a is CollectWaypointsActivity));
        Assert.Equal(3, required.Count(a => a is TravelEast));
        Assert.Single(required.OfType<HellGate>());
    }

    [Fact]
    public void CompleteAct_is_the_act_s_part_of_the_list_in_order()
    {
        var (_, catalog) = Catalog();

        var act2 = AllGoals.CompleteAct(ActId.Act2, QuestScope.AllQuests, catalog).Candidates(Context).ToList();

        Assert.Equal(
        [
            QuestId.Act2RadamentsLair, QuestId.Act2TheHoradricStaff, QuestId.Act2TheHoradricStaff, QuestId.Act2TaintedSun,
            QuestId.Act2TheHoradricStaff, QuestId.Act2TheSummoner, QuestId.Act2TheSevenTombs, QuestId.Act2TheSevenTombs,
            QuestId.Act2TheSevenTombs, QuestId.Act2TheSevenTombs,
        ], act2.Cast<IQuestActivity>().Select(q => q.Quest));
        Assert.IsType<TravelEast>(act2[^1]);
        Assert.Equal("Complete every quest of Act 2", AllGoals.CompleteAct(ActId.Act2, QuestScope.AllQuests, catalog).Name);
        Assert.DoesNotContain(AllGoals.CompleteAct(ActId.Act2, QuestScope.RequiredQuests, catalog).Candidates(Context),
            a => a is IQuestActivity { Quest: QuestId.Act2RadamentsLair });
    }

    [Fact]
    public void Find_gives_a_quest_s_parts_without_the_errands_sharing_its_id()
    {
        var (_, catalog) = Catalog();

        Assert.Equal(3, catalog.Find(QuestId.Act2TheHoradricStaff).Count);
        Assert.Single(catalog.Find(QuestId.Act1DenOfEvil));
        Assert.Single(catalog.Find(QuestId.Act1SistersToTheSlaughter));
        Assert.Single(catalog.Find(QuestId.Act3TheGuardian));
        Assert.Empty(catalog.Find(QuestId.Act2ArcaneSanctuary));
    }

    // ---- The extras' places ----

    [Fact]
    public void Extras_go_first_or_after_the_first_activity_that_takes_them_else_last()
    {
        var (a, b, c) = (new StepActivity("a", QuestId.Act1DenOfEvil), new StepActivity("b", QuestId.Act1DenOfEvil), new StepActivity("c", QuestId.Act1DenOfEvil));
        var (first, afterA, nowhere) = (new StepActivity("first", QuestId.Act1DenOfEvil), new StepActivity("after a", QuestId.Act1DenOfEvil),
            new StepActivity("nowhere", QuestId.Act1DenOfEvil));

        var placed = PlacedActivity.Place([a, b, c],
            [PlacedActivity.AfterActivity(afterA, x => x.Title is "a" or "b"), PlacedActivity.First(first), PlacedActivity.AfterActivity(nowhere, _ => false)]);

        Assert.Equal(["first", "a", "after a", "b", "c", "nowhere"], placed.Select(x => x.Title));
        Assert.Equal(["a", "b", "c"], PlacedActivity.Place([a, b, c], null).Select(x => x.Title));
    }

    // ---- ReachLevel, ObtainRuneword, Only ----

    [Fact]
    public void ObtainRuneword_puts_the_making_first_and_is_achieved_once_it_is_done()
    {
        var make = new StepActivity("Insight for the mercenary", QuestId.Act1DenOfEvil);
        var countess = new StepActivity("Countess runes", QuestId.Act1TheForgottenTower);

        var goal = AllGoals.ObtainRuneword(make, [countess]);

        Assert.Equal([make, countess], goal.Candidates(Context));
        Assert.Equal("Insight for the mercenary", goal.Name);
        countess.Done = true;
        Assert.False(goal.IsAchieved(Context));
        make.Done = true;
        Assert.True(goal.IsAchieved(Context));
    }

    [Fact]
    public void Only_is_the_activity_alone()
    {
        var a = new StepActivity("a", QuestId.Act1DenOfEvil);

        var goal = AllGoals.Only(a);

        Assert.Equal([a], goal.Candidates(Context));
        Assert.False(goal.IsAchieved(Context));
        a.Done = true;
        Assert.True(goal.IsAchieved(Context));
    }

    // ---- The world ----

    // The SampleBot's list as (its type, its id, its title): what the catalogue must reproduce. (Stage 69: the list went,
    // its quests the catalogue's; pinned here as it was, from the QuestRunner golden file of stage 51.)
    private static List<(string Kind, QuestId Id, string Title)> SampleBotQuests() =>
    [
        ("GoldFarmQuest", QuestId.Act1DenOfEvil, "Gold farming (to 5.000)"),
        ("ClearAreaQuest", QuestId.Act1DenOfEvil, "Act1DenOfEvil"),
        ("RespecQuest", QuestId.Act1DenOfEvil, "Respec at Akara"),
        ("CountessRunesQuest", QuestId.Act1TheForgottenTower, "Countess runes"),
        ("ClearAreaQuest", QuestId.Act1SistersBurialGrounds, "Act1SistersBurialGrounds"),
        ("SearchForCainQuest", QuestId.Act1TheSearchForCain, "Act1TheSearchForCain"),
        ("ClearAreaQuest", QuestId.Act1TheForgottenTower, "Act1TheForgottenTower"),
        ("ToolsOfTheTradeQuest", QuestId.Act1ToolsOfTheTrade, "Act1ToolsOfTheTrade"),
        ("ClearAreaQuest", QuestId.Act1SistersToTheSlaughter, "Act1SistersToTheSlaughter"),
        ("RewardsQuest", QuestId.Act1SistersToTheSlaughter, "Act1: every reward"),
        ("WaypointsQuest", QuestId.Act1SistersToTheSlaughter, "Act1: every waypoint"),
        ("TravelEastQuest", QuestId.Act1SistersToTheSlaughter, "To LutGholein with Warriv"),
        ("ClearAreaQuest", QuestId.Act2RadamentsLair, "Act2RadamentsLair"),
        ("FetchQuestItem", QuestId.Act2TheHoradricStaff, "Act2TheHoradricStaff"),
        ("FetchQuestItem", QuestId.Act2TheHoradricStaff, "Act2TheHoradricStaff"),
        ("FetchQuestItem", QuestId.Act2TaintedSun, "Act2TaintedSun"),
        ("TransmuteStaffQuest", QuestId.Act2TheHoradricStaff, "Act2TheHoradricStaff"),
        ("SummonerQuest", QuestId.Act2TheSummoner, "Act2TheSummoner"),
        ("SevenTombsQuest", QuestId.Act2TheSevenTombs, "Act2TheSevenTombs"),
        ("RewardsQuest", QuestId.Act2TheSevenTombs, "Act2: every reward"),
        ("WaypointsQuest", QuestId.Act2TheSevenTombs, "Act2: every waypoint"),
        ("TravelEastQuest", QuestId.Act2TheSevenTombs, "To KurastDocks with Meshif"),
        ("KhalimPartQuest", QuestId.Act3KhalimsWill, "Act3KhalimsWill"),
        ("KhalimPartQuest", QuestId.Act3KhalimsWill, "Act3KhalimsWill"),
        ("KhalimPartQuest", QuestId.Act3KhalimsWill, "Act3KhalimsWill"),
        ("GidbinnQuest", QuestId.Act3BladeOfTheOldReligion, "Act3BladeOfTheOldReligion"),
        ("LamEsensTomeQuest", QuestId.Act3LamEsensTome, "Act3LamEsensTome"),
        ("GoldenBirdQuest", QuestId.Act3TheGoldenBird, "Act3TheGoldenBird"),
        ("KhalimsFlailQuest", QuestId.Act3KhalimsWill, "Act3KhalimsWill"),
        ("BlackenedTempleQuest", QuestId.Act3TheBlackenedTemple, "Act3TheBlackenedTemple"),
        ("TransmuteWillQuest", QuestId.Act3KhalimsWill, "Act3KhalimsWill"),
        ("CompellingOrbQuest", QuestId.Act3KhalimsWill, "Act3KhalimsWill"),
        ("MephistoQuest", QuestId.Act3TheGuardian, "Act3TheGuardian"),
        ("RewardsQuest", QuestId.Act3TheGuardian, "Act3: every reward"),
        ("WaypointsQuest", QuestId.Act3TheGuardian, "Act3: every waypoint"),
        ("HellGateQuest", QuestId.Act3TheGuardian, "To Act 4 through the Hell Gate"),
        ("ClearAreaQuest", QuestId.Act4TheFallenAngel, "Act4TheFallenAngel"),
        ("HellForgeQuest", QuestId.Act4HellForge, "Act4HellForge"),
        ("TerrorsEndQuest", QuestId.Act4TerrorsEnd, "Act4TerrorsEnd"),
        ("RewardsQuest", QuestId.Act4TerrorsEnd, "Act4: every reward"),
        ("WaypointsQuest", QuestId.Act4TerrorsEnd, "Act4: every waypoint"),
        ("TravelEastQuest", QuestId.Act4TerrorsEnd, "To Harrogath with Tyrael2"),
        ("ClearAreaQuest", QuestId.Act5SiegeOnHarrogath, "Act5SiegeOnHarrogath"),
        ("RescueOnMountArreatQuest", QuestId.Act5RescueOnMountArreat, "Act5RescueOnMountArreat"),
        ("PrisonOfIceQuest", QuestId.Act5PrisonOfIce, "Act5PrisonOfIce"),
        ("BetrayalOfHarrogathQuest", QuestId.Act5BetrayalOfHarrogath, "Act5BetrayalOfHarrogath"),
        ("RiteOfPassageQuest", QuestId.Act5RiteOfPassage, "Act5RiteOfPassage"),
        ("RewardsQuest", QuestId.Act5EveOfDestruction, "Act5: every reward"),
        ("WaypointsQuest", QuestId.Act5EveOfDestruction, "Act5: every waypoint"),
        ("EveOfDestructionQuest", QuestId.Act5EveOfDestruction, "Act5EveOfDestruction"),
    ];

    internal static QuestServices Services(FakeQuestBot bot) => bot.Services(new ListLogger());

    internal static (FakeQuestBot Bot, QuestCatalog Catalog) Catalog()
    {
        var bot = new FakeQuestBot(AreaId.RogueEncampment);
        return (bot, QuestCatalog.Build(Services(bot), new NoProgress(), new Wearable(), new StillMovement(), []));
    }

    /// <summary>A quest step that does nothing; done when told.</summary>
    internal class StepActivity(string title, QuestId quest) : IQuestActivity
    {
        public string Title => title;

        public string LogName => title.Replace(" ", "", StringComparison.Ordinal);

        public QuestId Quest => quest;

        public bool WaitsForGuideLevel => false;

        public bool Done { get; set; }

        public D2Dotnet.Automation.Activities.Readiness Ready { get; set; } = D2Dotnet.Automation.Activities.Readiness.Ready;

        public int Runs { get; private set; }

        public Action? OnRun { get; set; }

        public bool IsDone(ActivityContext context) => Done;

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
        {
            Run(context);
            return Task.CompletedTask;
        }

        public void Run(ActivityContext context)
        {
            Runs++;
            if (OnRun is { } run)
                run();
            else
                Done = true;
        }
    }

    /// <summary>A quest step that answers requests for gold (the gold farming).</summary>
    internal sealed class FundsStepActivity(string title, QuestId quest) : StepActivity(title, quest), IFundsActivity;

    internal sealed class NoProgress : IQuestProgressStore
    {
        public bool CairnStonesOpened(string character, Difficulty difficulty) => false;

        public void MarkCairnStonesOpened(string character, Difficulty difficulty, string questState)
        {
        }

        public bool RespecUsed(Difficulty difficulty) => false;

        public void MarkRespecUsed(Difficulty difficulty, string note)
        {
        }
    }

    internal sealed class StillMovement : IMovement
    {
        public bool Can(MobilityKind kind) => false;

        public bool Can(MobilityKind kind, MoveContext context) => false;

        public bool Has(MobilityKind kind) => false;

        public IReadOnlyList<SkillId> RequiredSkills => [];

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(to));
        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(Escape(to));
        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Move(request));

        public bool MoveTo(Point to) => false;

        public bool Escape(Point to) => false;

        public MobilityKind? Move(MoveRequest request) => null;
    }
}
