using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act1;
using D2Dotnet.Automation.Quests.Act3;
using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Maps;
using D2Dotnet.Game;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>
/// The errands that go with a quest (an act's rewards, its waypoints, the way on) under their own name and their own count
/// of tries: --plan listed "Act4TerrorsEnd" four times, a failed trip for a waypoint counted as a beating by Diablo, and
/// the waypoints of Act 4 waited for the level they are fought at.
/// </summary>
public sealed class ErrandTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    [Fact]
    public void An_acts_plan_names_the_quest_once_and_each_errand_by_its_own_name()
    {
        Assert.Equal(["Act4TheFallenAngel", "Act4HellForge", "Act4TerrorsEnd", "Act4Rewards", "Act4Waypoints", "Act4ToHarrogath"],
            Act4Quests.All(Services(), new Wearable()).Select(QuestRunner.IdOf));
        Assert.Equal("Act3HellGate", QuestRunner.IdOf(Act3().OfType<HellGate>().Single()));
        // (The parts of a quest stay the quest: Khalim's eye, brain, heart, flail, the will and the orb count together.)
        Assert.Equal(6, Act3().Count(a => QuestRunner.IdOf(a) == "Act3KhalimsWill"));
    }

    [Fact]
    public void A_failed_errand_says_nothing_against_the_act_boss()
    {
        var rig = new Rig();
        var (boss, waypoints) = (rig.Act4.OfType<TerrorsEnd>().Single(), rig.Act4.OfType<CollectWaypointsActivity>().Single());
        rig.Level(70);
        var before = rig.Policy.RequiredLevel(boss, Context);
        for (var i = 0; i < 6; i++)
            rig.DrivenOut(waypoints);

        Assert.Equal(before, rig.Policy.RequiredLevel(boss, Context));
        // (Its own tries do count, as any other activity's: a level more for every third.)
        Assert.True(rig.Policy.RequiredLevel(waypoints, Context) > 1);
    }

    [Fact]
    public void An_errand_does_not_wait_for_the_level_its_acts_boss_is_fought_at()
    {
        var rig = new Rig();
        var terror = rig.Act4.OfType<TerrorsEnd>().Single();
        // (Tried as the character is first: the level is asked once more than five tries failed.)
        for (var i = 0; i < EscalatingLevelPolicy.TriesFirst + 1; i++)
            rig.DrivenOut(terror);
        // (A level above where the character was driven out, not the guides' level for Diablo.)
        Assert.Equal(11, rig.Policy.RequiredLevel(terror, Context));
        Assert.All(rig.Act4.Where(a => a.IsErrand), errand => Assert.Equal(1, rig.Policy.RequiredLevel(errand, Context)));
        Assert.Equal(3, rig.Act4.Count(a => a.IsErrand));
    }

    // (Khalim's Will taken up as the Flayer Jungle was entered: the Eye's flights forgotten, and back to it from there; run4573 06:44:15, 31 December 2026.)
    [Fact]
    public void A_quest_only_taken_up_keeps_its_count_and_a_step_of_it_done_begins_anew()
    {
        var rig = new Rig();
        var terror = rig.Act4.OfType<TerrorsEnd>().Single();
        rig.DrivenOut(terror);
        rig.DrivenOut(terror);
        int Counted() => ((ICountsTries)rig.Policy).DrivenOut(terror);
        Assert.Equal(2, Counted());
        rig.Quests[QuestId.Act4TerrorsEnd] = QuestStatus.QuestInitiated | QuestStatus.LeaveTown;
        Assert.Equal(2, Counted());
        rig.Quests[QuestId.Act4TerrorsEnd] = QuestStatus.QuestInitiated | QuestStatus.InProgress1;
        Assert.Equal(0, Counted());
    }

    // (Khalim's Flail said nothing of the High Council, and the mercenary stayed dead in town before it: run4351 13:53:57, 28 December 2026.)
    [Fact]
    public void A_quest_that_ends_in_a_boss_says_so_before_the_town_visit()
    {
        Assert.Equal([typeof(KhalimsFlail), typeof(BlackenedTemple), typeof(TheGuardian)], Act3().Where(q => q.HasBoss).Select(q => q.GetType()));
        Assert.True(new HellsForge(Services()).HasBoss);
        Assert.True(new Automation.Quests.Act1.ToolsOfTheTrade(Services()).HasBoss);
    }

    private static QuestServices Services() => new FakeQuestBot(AreaId.PandemoniumFortress) { Act = ActId.Act4 }.Services(new ListLogger());

    private static IReadOnlyList<QuestActivity> Act3() => Act3Quests.All(Services(), new Wearable(), new Act3QuestsTests.Mover(new FakeQuestBot(AreaId.KurastDocks)), []);

    private sealed class Rig
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));

        private readonly LevellingFundsFarmingTests.FakeLevelling _bot;

        public Rig()
        {
            var bot = _bot = new LevellingFundsFarmingTests.FakeLevelling { Act = new GeneratedAct { Act = ActId.Act4, Difficulty = Difficulty.Nightmare } };
            Policy = new EscalatingLevelPolicy(bot, bot.Reader, new GameDatabase(new LevellingFundsFarmingTests.NoFiles()), GuideLevellingPlan.Instance, new NotLevelling(),
                new AreaDifficultyMemory(), _time);
        }

        public IReadOnlyList<QuestActivity> Act4 { get; } = Act4Quests.All(Services(), new Wearable());

        public EscalatingLevelPolicy Policy { get; }

        public Dictionary<QuestId, QuestStatus> Quests => _bot.Quests;

        public void Level(int level) => _bot.Me = _bot.Me with { Stats = new StatList([new Stat(StatId.Level, level)]) };

        public void DrivenOut(IActivity activity)
        {
            Policy.Record(activity, TryOutcome.DrivenOut);
            _time.Advance(TimeSpan.FromSeconds(61));
        }
    }

    private sealed class NotLevelling : ILevellingProgress
    {
        public bool Levelling => false;

        public AreaId? LevellingIn => null;
    }
}
