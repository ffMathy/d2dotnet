using System.Drawing;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Point = D2Dotnet.Point;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>
/// The overlay of stage 68 (.claude/rules/design.md): the contributors fill the scene as the SampleBot's Overlay and the
/// Funcs GoalHost.Run.cs gave it did (the events from the log, the act's quests, their halo and the monsters near them, the
/// paths, the panel), each frame reads the game afresh, a contributor that throws leaves only its part out, and a frame
/// is drawn again only when the scene changed.
/// </summary>
public sealed class OverlayTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    // ---- EventFeed ----

    [Theory]
    [InlineData("DarkStalker 12: killed after 3 casts.", "Killed DarkStalker")]
    [InlineData("Picked up GreaterHealingPotion.", "Picked up GreaterHealingPotion")]
    [InlineData("Sold Short Sword for 35 gold.", "Sold Short Sword: 35 gold")]
    [InlineData("Opening a chest at the corner.", "Chest opened")]
    [InlineData("Life at 40%: drinking from belt column 3.", "Potion: drinking from belt column 3")]
    [InlineData("Teleported 3 times on the way to Akara.", "Teleported 3 times")]
    [InlineData("Teleported once on the way to Akara.", "Teleported once")]
    [InlineData("Stashed 3 items.", "Stashed 3 items")]
    public void A_logged_line_is_an_event_of_its_kind(string line, string expected) =>
        Assert.Equal(expected, EventFeed.AsEvent(line)?.Text);

    [Theory]
    [InlineData("Picked up Gold.")]
    [InlineData("Walking to Akara.")]
    public void The_rest_of_the_log_is_no_event(string line) => Assert.Null(EventFeed.AsEvent(line));

    [Fact]
    public void The_feed_keeps_the_five_newest_events_from_the_log_and_leaves_the_screenshots_out()
    {
        var bus = new AutomationEventBus();
        var time = new FakeTimeProvider(T0);
        using var feed = new EventFeed(bus, time);
        for (var i = 1; i <= 7; i++)
        {
            bus.Publish(new LogWritten($"Stashed {i} items."));
            time.Advance(TimeSpan.FromSeconds(1));
        }

        bus.Publish(new LogWritten("Screenshot: Stashed 99 items."));
        var events = feed.Recent();
        Assert.Equal(["Stashed 3 items", "Stashed 4 items", "Stashed 5 items", "Stashed 6 items", "Stashed 7 items"], events.Select(e => e.Text));
        Assert.Equal(T0.AddSeconds(6), events[^1].At);
        Assert.Equal(Color.FromArgb(160, 180, 230), events[^1].Color);

        var scene = Compose(feed, new OverlayFakeState());
        Assert.Equal(events, scene.Events);

        feed.Dispose();
        bus.Publish(new LogWritten("Stashed 8 items."));
        Assert.Equal("Stashed 7 items", feed.Recent()[^1].Text);
    }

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

    // ---- MovementTrace ----

    [Fact]
    public void The_walk_is_shown_from_the_step_nearest_them_for_3_seconds_or_while_the_character_walks()
    {
        IReadOnlyList<Point> path = [new(0, 0), new(5, 0), new(10, 0), new(15, 0)];
        var routes = new RouteSnapshot(path, T0, null, [], default);
        Assert.Equal([new Point(10, 0), new Point(15, 0)], MovementTrace.WalkShown(routes, new Point(9, 1), T0.AddSeconds(2)));
        Assert.Null(MovementTrace.WalkShown(routes, new Point(9, 1), T0.AddSeconds(4)));
        Assert.NotNull(MovementTrace.WalkShown(routes with { WalkingTo = new Point(15, 0) }, new Point(9, 1), T0.AddSeconds(60)));
        Assert.Null(MovementTrace.WalkShown(routes with { Walk = [new Point(1, 1)] }, new Point(9, 1), T0));
    }

    [Fact]
    public void The_teleports_are_shown_from_them_for_3_seconds_or_while_the_walk_goes_where_they_end()
    {
        IReadOnlyList<Point> hops = [new(0, 0), new(20, 0), new(40, 0)];
        var routes = new RouteSnapshot([], default, null, hops, T0);
        Assert.Equal([new Point(3, 3), new Point(20, 0), new Point(40, 0)], MovementTrace.TeleportsShown(routes, new Point(3, 3), T0.AddSeconds(1)));
        Assert.Null(MovementTrace.TeleportsShown(routes, new Point(3, 3), T0.AddSeconds(5)));
        Assert.NotNull(MovementTrace.TeleportsShown(routes with { WalkingTo = new Point(50, 0) }, new Point(3, 3), T0.AddSeconds(5)));
        Assert.Null(MovementTrace.TeleportsShown(routes with { WalkingTo = new Point(60, 0) }, new Point(3, 3), T0.AddSeconds(5)));
    }

    [Fact]
    public void The_paths_are_placed_in_the_overlays_pixels_and_none_without_them()
    {
        var routes = new FixedRoutes(new RouteSnapshot([new(100, 100), new(101, 100), new(102, 100)], T0, null, [], default));
        var trace = new MovementTrace(routes, new FlatProjection());
        var state = new OverlayFakeState { Snapshot = new GameSnapshot { Player = new MainPlayer { Position = new Point(100, 100) } } };
        Assert.Equal([(500, 300), (510, 300), (520, 300)], Compose(trace, state).Route);
        Assert.Empty(Compose(trace, new OverlayFakeState()).Route);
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
        Assert.Equal(new OverlayVitals(me.LifePercent ?? 0, me.ManaPercent ?? 0), scene.Vitals);
        Assert.Equal([$"Level 12 Sorceress · {1500:N0} gold", "RogueEncampment"], scene.Character!.Facts);
    }

    [Fact]
    public void The_area_stays_through_a_teleport_and_is_loading_only_while_one_loads()
    {
        using var panel = new CharacterPanel(new ActivityReporter(), new AutomationEventBus());
        string Where(bool flag, int x, int ms) => Compose(panel, new OverlayFakeState
        {
            Snapshot = new GameSnapshot { Player = new MainPlayer { Area = AreaId.DuranceOfHateLevel2, Position = new Point(x, 100), Stats = new StatList([new Stat(StatId.Level, 66)]) }, Menus = new OpenMenus { LoadingScreen = flag } },
        }, T0.AddMilliseconds(ms)).Character!.Facts[1];
        // Teleport after teleport, the flag seen up at each.
        for (var hop = 0; hop < 8; hop++)
            Assert.Equal("DuranceOfHateLevel2", Where(true, 100 + 20 * hop, 300 * hop));
        Assert.Equal("DuranceOfHateLevel2", Where(false, 240, 2400));
        // A warp: the flag up and the character where the character was.
        Assert.Equal("DuranceOfHateLevel2", Where(true, 240, 2500));
        Assert.Equal("loading", Where(true, 240, 3000));
        Assert.Equal("loading", Where(true, 240, 4500));
        Assert.Equal("DuranceOfHateLevel2", Where(false, 900, 4600));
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
        Assert.Null(Compose(panel, state, T0.AddSeconds(2)).Vitals);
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
        Assert.Equal("loading", (model with { Area = AreaId.None, Act = null }).Facts[1]);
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
    public void A_frame_is_drawn_again_only_when_its_scene_changed_or_an_events_age_did()
    {
        OverlayScene Scene(DateTime now) => new()
        {
            Now = now, Quest = "Den of Evil", Step = "walking", Route = [(1, 2), (3, 4)],
            ActQuests = new ActQuestStrip("Act 1", [true, false]), Events = [new OverlayEvent(T0, "Chest opened", Color.Gold)],
        };
        Assert.True(Scene(T0).SameAs(Scene(T0.AddMilliseconds(300))));
        Assert.False(Scene(T0).SameAs(Scene(T0.AddSeconds(1))));
        var other = Scene(T0);
        other.Route = [(1, 2)];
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
    public void An_early_feed_is_the_one_the_overlay_shows()
    {
        var bus = new AutomationEventBus();
        using var early = new EventFeed(bus);
        var services = new ServiceCollection().AddSingleton(early).AddOverlay();
        Assert.Single(services, d => d.ServiceType == typeof(EventFeed));
        Assert.Same(early, services.Single(d => d.ServiceType == typeof(EventFeed)).ImplementationInstance);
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

    private sealed class FixedRoutes(RouteSnapshot routes) : IRouteSource
    {
        public RouteSnapshot Read() => routes;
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
