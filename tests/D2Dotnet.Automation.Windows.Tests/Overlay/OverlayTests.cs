using System.Drawing;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;
using D2Dotnet.Overlay.Minimap;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Point = D2Dotnet.Point;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>
/// The overlay of stage 68 (.claude/rules/design.md): the contributors fill the scene as the SampleBot's Overlay and the
/// Funcs GoalHost.Run.cs gave it did (the act's quests, their halo and the monsters near them, the
/// panel), each frame reads the game afresh, a contributor that throws leaves only its part out, and a frame
/// is drawn again only when the scene changed.
/// </summary>
public sealed class OverlayTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    // ---- ActQuests ----

    [Fact]
    public void The_strip_has_the_acts_quests_in_order_done_once_rewarded_or_completed_in_the_log()
    {
        var states = new Dictionary<QuestId, QuestStatus>
        {
            [QuestId.Act1DenOfEvil] = QuestStatus.RewardGranted,
            [QuestId.Act1SistersBurialGrounds] = QuestStatus.UpdateQuestLogCompleted,
        };
        var strip = ActQuests.Strip(ActId.Act1, states);
        var act1 = Enum.GetValues<QuestId>().Where(q => q.ToString().StartsWith("Act1", StringComparison.Ordinal)).ToList();
        Assert.Equal("Act 1", strip.Act);
        Assert.Equal(act1.Count, strip.Done.Count);
        Assert.True(strip.Done[act1.IndexOf(QuestId.Act1DenOfEvil)]);
        Assert.True(strip.Done[act1.IndexOf(QuestId.Act1SistersBurialGrounds)]);
        Assert.Equal(2, strip.Done.Count(d => d));
        Assert.Equal(strip, ActQuests.Strip(ActId.Act1, states));
    }

    // ---- WorldMarkers ----

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, -1)]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 0)]
    public void An_open_side_panel_moves_their_view(bool inventory, bool stash, int shift) =>
        Assert.Equal(shift, WorldMarkers.PanelShift(new OpenMenus { Inventory = inventory, Stash = stash }));

    [Fact]
    public void Their_halo_and_the_monsters_within_30_are_marked_the_freed_barbarians_and_the_dead_left_out()
    {
        var me = new MainPlayer { Area = AreaId.BloodMoor, Position = new Point(100, 100) };
        var state = new OverlayFakeState
        {
            Snapshot = new GameSnapshot
            {
                Player = me,
                Monsters =
                [
                    Alive(MonsterId.Zombie, 110, 100),
                    Alive(MonsterId.POW, 101, 100),
                    Alive(MonsterId.Zombie, 140, 100),
                    new Monster { Class = MonsterId.Zombie, Position = new Point(102, 100) },
                ],
                Menus = new OpenMenus { Inventory = true },
            },
        };
        var markers = new WorldMarkers(new FlatProjection());
        var scene = Compose(markers, state);
        // (The inventory open: their view a third of the height (600) to the left, as the old InClient shifted it.)
        Assert.Equal((500 - 192, 300), scene.Me);
        Assert.Equal([(600 - 192, 300)], scene.Enemies);
    }

    [Fact]
    public void No_monster_is_marked_in_town_and_the_monsters_are_read_ten_times_a_second()
    {
        var state = new OverlayFakeState
        {
            Snapshot = new GameSnapshot
            {
                Player = new MainPlayer { Area = AreaId.RogueEncampment, Position = new Point(100, 100) },
                Monsters = [Alive(MonsterId.Zombie, 105, 100)],
            },
        };
        var markers = new WorldMarkers(new FlatProjection());
        Assert.Empty(Compose(markers, state, T0).Enemies);

        state.Snapshot = state.Snapshot with { Player = new MainPlayer { Area = AreaId.BloodMoor, Position = new Point(100, 100) } };
        Assert.Empty(Compose(markers, state, T0.AddMilliseconds(50)).Enemies);
        Assert.Single(Compose(markers, state, T0.AddMilliseconds(100)).Enemies);
    }

    // ---- The minimap's paths ----

    [Fact]
    public void The_walk_is_shown_from_the_step_nearest_them_for_3_seconds_or_while_the_character_walks()
    {
        IReadOnlyList<Point> path = [new(0, 0), new(5, 0), new(10, 0), new(15, 0)];
        var routes = new RouteSnapshot(path, T0, null, [], default);
        Assert.Equal([new Point(10, 0), new Point(15, 0)], ShownRoutes.Walk(routes, new Point(9, 1), T0.AddSeconds(2)));
        Assert.Empty(ShownRoutes.Walk(routes, new Point(9, 1), T0.AddSeconds(4)));
        Assert.NotEmpty(ShownRoutes.Walk(routes with { WalkingTo = new Point(15, 0) }, new Point(9, 1), T0.AddSeconds(60)));
        Assert.Empty(ShownRoutes.Walk(routes with { Walk = [new Point(1, 1)] }, new Point(9, 1), T0));
    }

    [Fact]
    public void The_teleports_are_shown_from_them_for_3_seconds_or_while_the_walk_goes_where_they_end()
    {
        IReadOnlyList<Point> hops = [new(0, 0), new(20, 0), new(40, 0)];
        var routes = new RouteSnapshot([], default, null, hops, T0);
        Assert.Equal([new Point(3, 3), new Point(20, 0), new Point(40, 0)], ShownRoutes.Teleports(routes, new Point(3, 3), T0.AddSeconds(1)));
        Assert.Empty(ShownRoutes.Teleports(routes, new Point(3, 3), T0.AddSeconds(5)));
        Assert.NotEmpty(ShownRoutes.Teleports(routes with { WalkingTo = new Point(50, 0) }, new Point(3, 3), T0.AddSeconds(5)));
        Assert.Empty(ShownRoutes.Teleports(routes with { WalkingTo = new Point(60, 0) }, new Point(3, 3), T0.AddSeconds(5)));
    }

    // (In the Chaos Sanctuary with the town's path still the last one walked: run4512 11:10:39, 30 December 2026.)
    [Fact]
    public void A_path_left_behind_in_another_level_is_not_shown()
    {
        IReadOnlyList<Point> town = [new(5089, 5064), new(5080, 5050)];
        var (here, going) = (new Point(7775, 5318), new Point(7815, 5155));
        Assert.Empty(ShownRoutes.Walk(new RouteSnapshot(town, T0, going, [], default), here, T0.AddSeconds(1)));
        Assert.Empty(ShownRoutes.Teleports(new RouteSnapshot([], default, going, town, T0), here, T0.AddSeconds(1)));
    }

    // ---- CharacterPanel ----

    [Fact]
    public void The_panel_names_the_activity_the_step_and_why_and_their_life_and_mana()
    {
        var bus = new AutomationEventBus();
        var reporter = new ActivityReporter();
        using var panel = new CharacterPanel(reporter, bus);
        bus.Publish(new ActivityStarted("Den of Evil"));
        reporter.Step = "walking to Akara";
        using var reason = reporter.Because("selling");
        var me = new MainPlayer
        {
            Class = CharacterClass.Sorceress, Area = AreaId.RogueEncampment,
            Stats = new StatList([new Stat(StatId.Level, 12), new Stat(StatId.Life, 50 << 8), new Stat(StatId.MaxLife, 100 << 8), new Stat(StatId.Mana, 25 << 8), new Stat(StatId.MaxMana, 100 << 8)]),
        };
        var scene = Compose(panel, new OverlayFakeState { Snapshot = new GameSnapshot { Player = me, Inventory = new Inventory { Gold = 1200, StashGold = [300, 0, 0, 0] } } });
        Assert.Equal("Den of Evil", scene.Quest);
        Assert.Equal("walking to Akara", scene.Step);
        Assert.Equal(reporter.Why, scene.Why);
        Assert.Equal([$"Level 12 Sorceress · {1500:N0} gold", "RogueEncampment"], scene.Character!.Facts);
    }

    // (The user, 28 December 2026: "When the game is loading, the UI should hide itself.")
    [Fact]
    public void The_overlay_hides_while_the_game_loads_and_stays_through_a_teleport()
    {
        var state = new OverlayFakeState();
        var time = new FakeTimeProvider(T0);
        var host = new OverlayHost([new Stepping()], state, new OverlayImageStore(), time);
        // (Shown: the contributors asked, and the scene not the empty one of a load.)
        bool Shown(bool flag, int? x, int ms, AreaId area = AreaId.DuranceOfHateLevel2)
        {
            state.Snapshot = new GameSnapshot
            {
                Player = x is { } at ? new MainPlayer { Area = area, Position = new Point(at, 100) } : null,
                Menus = new OpenMenus { LoadingScreen = flag },
            };
            time.SetUtcNow(T0.AddMilliseconds(ms));
            var scene = host.Compose();
            Assert.Equal(scene.Loading ? "" : "stepping", scene.Step);
            return !scene.Loading;
        }

        // Teleport after teleport, the flag seen up at each.
        for (var hop = 0; hop < 8; hop++)
            Assert.True(Shown(true, 100 + 20 * hop, 300 * hop));
        Assert.True(Shown(false, 240, 2400));
        // Over the border of two levels: still a teleport. Into a level far off, or none read: a load from its first moment.
        Assert.True(Shown(true, 260, 2410, AreaId.DuranceOfHateLevel1));
        Assert.True(Shown(false, 240, 2420));
        Assert.False(Shown(true, 5000, 2430, AreaId.KurastDocks));
        Assert.False(Shown(true, 0, 2440, AreaId.None));
        Assert.True(Shown(false, 240, 2450));
        // A warp: the flag up and the character where they were.
        Assert.True(Shown(true, 240, 2500));
        Assert.False(Shown(true, 240, 3000));
        Assert.False(Shown(true, 240, 4500));
        Assert.True(Shown(false, 900, 4600));
        // Between two games: no character in one.
        Assert.True(Shown(false, null, 5000));
        Assert.False(Shown(false, null, 5500));
        Assert.True(Shown(false, 300, 6000));
    }

    [Fact]
    public void The_panel_names_the_rewards_still_waiting()
    {
        var bus = new AutomationEventBus();
        using var panel = new CharacterPanel(new ActivityReporter(), bus);
        var before = Compose(panel, new OverlayFakeState());
        Assert.Equal("", before.Rewards);

        bus.Publish(new RewardsWaiting(["Charsi's imbue", "Larzuk's sockets"]));
        var scene = Compose(panel, new OverlayFakeState());
        Assert.Equal("Rewards waiting: Charsi's imbue, Larzuk's sockets", scene.Rewards);
        Assert.False(scene.SameAs(before));

        bus.Publish(new RewardsWaiting([]));
        Assert.Equal("", Compose(panel, new OverlayFakeState()).Rewards);
    }

    [Fact]
    public void The_character_is_read_once_a_second_and_kept_while_the_character_is_not_read()
    {
        using var panel = new CharacterPanel(new ActivityReporter(), new AutomationEventBus());
        var state = new OverlayFakeState { Snapshot = new GameSnapshot { Player = new MainPlayer { Stats = new StatList([new Stat(StatId.Level, 3)]) } } };
        Assert.Equal(3, Compose(panel, state, T0).Character!.Level);
        state.Snapshot = new GameSnapshot { Player = new MainPlayer { Stats = new StatList([new Stat(StatId.Level, 4)]) } };
        Assert.Equal(3, Compose(panel, state, T0.AddMilliseconds(900)).Character!.Level);
        Assert.Equal(4, Compose(panel, state, T0.AddSeconds(1)).Character!.Level);
        state.Snapshot = new GameSnapshot();
        Assert.Null(Compose(panel, state, T0.AddSeconds(2)).Character);
    }

    [Fact]
    public void The_panels_facts_attributes_and_resistances_are_typed()
    {
        var me = new MainPlayer
        {
            Class = CharacterClass.Sorceress, Area = AreaId.KurastDocks,
            BaseStats = new StatList([new Stat(StatId.Level, 54), new Stat(StatId.Strength, 60), new Stat(StatId.StatPoints, 5)]),
            Stats = new StatList([new Stat(StatId.Strength, 75), new Stat(StatId.FireResist, -20)]),
        };
        var model = CharacterPanelModel.Of(me, new Inventory { Gold = 10 }, ActId.Act3, [new SkillLine(1, SkillId.FireBall, 20, "Fire Spells")]);
        Assert.Equal(["Level 54 Sorceress · 10 gold", "Act3 · KurastDocks"], model.Facts);
        Assert.Equal("Nightmare · Act3 · KurastDocks", (model with { Difficulty = Difficulty.Nightmare }).Facts[1]);
        Assert.NotEqual(model, model with { Difficulty = Difficulty.Hell });
        // (What their character screen shows: the penalty off, then the cap of 75 and what items raise it by.)
        Assert.Equal((75, 41, -20, 80), (GearValue.ShownResist(145, 0, Difficulty.Nightmare), GearValue.ShownResist(81, 0, Difficulty.Nightmare),
            GearValue.ShownResist(80, 0, Difficulty.Hell), GearValue.ShownResist(200, 5, Difficulty.Hell)));
        Assert.Equal(new StatLine(75, 60), model.Strength);
        Assert.Equal(15, model.Strength.Added);
        Assert.Equal(5, model.UnspentStats);
        Assert.Equal(-20, model.Resists.Fire);
        Assert.Equal(model, CharacterPanelModel.Of(me, new Inventory { Gold = 10 }, ActId.Act3, [new SkillLine(1, SkillId.FireBall, 20, "Fire Spells")]));
        Assert.NotEqual(model, model with { Skills = [] });
        Assert.Equal(("Fire Spells", Color.FromArgb(240, 120, 60)), OverlayRenderer.Tree("Sorceress", 1, "Fire Spells"));
        Assert.Equal("Tree 2", OverlayRenderer.Tree("Paladin", 2, "").Name);
    }

    // ---- The scene, the host, the registration ----

    [Fact]
    public void A_frame_is_drawn_again_only_when_its_scene_changed()
    {
        OverlayScene Scene(DateTime now) => new()
        {
            Now = now, Quest = "Den of Evil", Step = "walking", Enemies = [(1, 2), (3, 4)],
            ActQuests = new ActQuestStrip("Act 1", [true, false]),
        };
        Assert.True(Scene(T0).SameAs(Scene(T0.AddMilliseconds(300))));
        Assert.True(Scene(T0).SameAs(Scene(T0.AddSeconds(1))));
        var walked = Scene(T0);
        walked.Map = new MinimapScene { Me = new Point(1, 2) };
        Assert.False(walked.SameAs(Scene(T0)));
        Assert.False(Scene(T0).SameAs(walked));
        var other = Scene(T0);
        other.Enemies = [(1, 2)];
        Assert.False(Scene(T0).SameAs(other));
        var done = Scene(T0);
        done.ActQuests = new ActQuestStrip("Act 1", [true, true]);
        Assert.False(Scene(T0).SameAs(done));
        Assert.False(Scene(T0).SameAs(null));
    }

    [Fact]
    public void Each_frame_reads_the_game_afresh_and_a_contributor_that_throws_leaves_out_only_its_part()
    {
        var state = new OverlayFakeState();
        var host = new OverlayHost([new Throwing(), new Stepping()], state, new OverlayImageStore(), new FakeTimeProvider(T0));
        var scene = host.Compose();
        Assert.Equal("stepping", scene.Step);
        Assert.Equal(T0, scene.Now);
        host.Compose();
        Assert.Equal(2, state.Invalidated);
    }

    [Fact]
    public void A_value_is_read_again_once_its_interval_passed_and_a_failed_read_waits_too()
    {
        var throttled = new Throttled<int>(TimeSpan.FromSeconds(1), 0);
        Assert.Equal(1, throttled.Get(T0, last => last + 1));
        Assert.Equal(1, throttled.Get(T0.AddMilliseconds(999), last => last + 1));
        Assert.Throws<InvalidOperationException>(() => throttled.Get(T0.AddSeconds(1), _ => throw new InvalidOperationException()));
        Assert.Equal(1, throttled.Get(T0.AddSeconds(1.5), last => last + 1));
        Assert.Equal(2, throttled.Get(T0.AddSeconds(2), last => last + 1));
    }

    [Fact]
    public void AddOverlay_registers_the_eight_contributors_and_the_host()
    {
        var services = new ServiceCollection().AddOverlay();
        Assert.Equal(8, services.Count(d => d.ServiceType == typeof(IOverlayContributor)));
        Assert.Contains(services, d => d.ServiceType == typeof(OverlayHost));
        Assert.Contains(services, d => d.ServiceType == typeof(OverlayImageStore));
    }

    [Fact]
    public void The_hotkeys_are_listed_with_what_they_switch_and_a_switch_draws_the_overlay_again()
    {
        var key = new Switch();
        var hotkeys = new Hotkeys([new EndKey(), key]);
        var on = Compose(hotkeys, new OverlayFakeState());
        Assert.Equal([new HotkeyLine("End", "Stop the bot", null), new HotkeyLine("Insert", "Keep PC and screen awake", true)], on.Hotkeys);
        Assert.True(on.SameAs(Compose(hotkeys, new OverlayFakeState())));
        key.IsOn = false;
        Assert.False(on.SameAs(Compose(hotkeys, new OverlayFakeState())));
    }

    private sealed class Switch : IHotkey
    {
        public string Key => "Insert";

        public string Does => "Keep PC and screen awake";

        public bool? IsOn { get; set; } = true;
    }

    private static Monster Alive(MonsterId id, int x, int y) =>
        new() { Class = id, Position = new Point(x, y), Stats = new StatList([new Stat(StatId.Life, 100)]) };

    private static OverlayScene Compose(IOverlayContributor contributor, IGameState state, DateTime? now = null)
    {
        var scene = new OverlayScene { Now = now ?? T0 };
        contributor.Contribute(new OverlayContext(state, scene));
        return scene;
    }

    // A projection of 10 pixels a subtile east, the player at (500, 300) of a client area 600 high.
    private sealed class FlatProjection : IOverlayProjection
    {
        public (int X, int Y) ToClient(Point player, Point target) => (500 + 10 * (target.X - player.X), 300 + 10 * (target.Y - player.Y));

        public int ClientHeight => 600;
    }

    private sealed class Throwing : IOverlayContributor
    {
        public void Contribute(OverlayContext context) => throw new InvalidOperationException("A read while the game loads.");
    }

    private sealed class Stepping : IOverlayContributor
    {
        public void Contribute(OverlayContext context) => context.Scene.Step = "stepping";
    }

    // The game as a test sets it: every part from Snapshot.
    internal sealed class OverlayFakeState : IGameState
    {
        public GameSnapshot Snapshot { get; set; } = new();

        public int Invalidated { get; private set; }

        public long Generation => Invalidated;

        public MainPlayer Player => Snapshot.Player ?? throw new AutomationStoppedException("Not in a game any more.");

        public IReadOnlyList<Monster> Monsters => Snapshot.Monsters;

        public Inventory Inventory => Snapshot.Inventory;

        public IReadOnlyList<GameObject> Objects => Snapshot.Objects;

        public IReadOnlyDictionary<QuestId, QuestStatus> Quests => Snapshot.Quests;

        public OpenMenus Menus => Snapshot.Menus;

        public void Invalidate() => Invalidated++;
    }
}
