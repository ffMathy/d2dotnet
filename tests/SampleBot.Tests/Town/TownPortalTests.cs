using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>
/// Stage 27 of docs/architecture.md: the town portals (Bot.Portals.cs moved verbatim into <see cref="TownPortalService"/>),
/// the area of the portal left standing (<see cref="PortalTracker"/>, was Bot._portalArea, forgotten with every new game)
/// and the arrival's rules (<see cref="ArrivalOptions"/>: the ambush on the way back, the step clear of the portal).
/// </summary>
public sealed class TownPortalTests
{
    // ---- PortalTracker ----

    [Fact]
    public void The_tracker_remembers_the_portal_until_forgotten()
    {
        var tracker = new PortalTracker();
        Assert.Null(tracker.Area);
        tracker.Remember(AreaId.BlackMarsh);
        Assert.Equal(AreaId.BlackMarsh, tracker.Area);
        tracker.Forget();
        Assert.Null(tracker.Area);
    }

    [Fact]
    public async Task Every_new_game_forgets_the_portal_first_of_all()
    {
        var tracker = new PortalTracker();
        Assert.Equal(0, tracker.Order);
        var context = new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal);
        tracker.Remember(AreaId.BlackMarsh);
        await tracker.BeforeLeavingAsync(context);
        Assert.Null(tracker.Area);
        tracker.Remember(AreaId.BlackMarsh);
        await tracker.AfterEnteringAsync(context with { Kind = GameEntryKind.FromCharacterSelection });
        Assert.Null(tracker.Area);
    }

    // ---- ArrivalOptions ----

    [Fact]
    public void The_default_ambush_bosses_are_the_bots_act_bosses()
    {
        var options = new ArrivalOptions();
        // Bot.ActBosses as it was (Bot.Tables.cs, deleted at stage 69's step 5, the bot's tables now these defaults).
        Assert.True(options.AmbushBosses.SetEquals([MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab]));
        Assert.Equal((10, 5, 4, 12), (options.AmbushRange, options.AmbushPackSize, options.PortalLooks, options.PortalReach));
        Assert.Equal(TimeSpan.FromMilliseconds(250), options.PortalLookInterval);
        Assert.Equal((15, 8, 4, 30, 18, 8), (options.BossRange, options.PackRange, options.PackSize, options.ThreatRange, options.BossKeep, options.MonsterKeep));
        Assert.Equal((24, 40, 12), (options.MaxHop, options.MaxPath, options.WalkSteps));
    }

    [Theory]
    [InlineData(5, MonsterType.Normal, true, true)]
    [InlineData(4, MonsterType.Normal, true, false)]
    [InlineData(1, MonsterType.SuperUnique, true, true)]
    [InlineData(1, MonsterType.Unique, true, false)]
    [InlineData(5, MonsterType.Normal, false, false)]
    [InlineData(1, MonsterType.SuperUnique, false, false)]
    [InlineData(0, MonsterType.Normal, true, false)]
    public void An_ambush_is_five_or_a_boss_in_a_hit_and_run_level(int count, MonsterType type, bool hitAndRun, bool ambush)
    {
        var waiting = Enumerable.Range(0, count).Select(i => Monster(i, MonsterId.Zombie, type)).ToList();
        Assert.Equal(ambush, new ArrivalOptions().IsAmbush(waiting, hitAndRun));
    }

    [Fact]
    public void An_act_boss_alone_at_the_portal_is_an_ambush()
    {
        Assert.True(new ArrivalOptions().IsAmbush([Monster(1, MonsterId.Duriel, MonsterType.Normal)], hitAndRun: true));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 3, false)]
    [InlineData(0, 4, true)]
    [InlineData(1, 0, true)]
    public void The_arrival_is_cleared_of_a_boss_or_four(int bosses, int pack, bool clear) =>
        Assert.Equal(clear, new ArrivalOptions().NeedsClearing(bosses, pack));

    // ---- Is the portal back worth it ----

    [Theory]
    [InlineData(AreaId.BlackMarsh, AreaId.BlackMarsh, 0, 3, true)]
    [InlineData(AreaId.BlackMarsh, AreaId.TamoeHighland, 1, 4, true)]
    [InlineData(AreaId.BlackMarsh, AreaId.ColdPlains, 3, 1, false)]
    [InlineData(AreaId.BlackMarsh, AreaId.ColdPlains, 2, 2, false)]
    [InlineData(AreaId.ThroneOfDestruction, AreaId.WorldstoneChamber, 1, 9, false)]
    [InlineData(AreaId.ThroneOfDestruction, AreaId.ThroneOfDestruction, 0, 9, true)]
    public void The_portal_back_is_taken_only_when_nearer_and_not_through_a_lair(AreaId there, AreaId destination, int fromThere,
        int fromTown, bool worth)
    {
        var read = false;
        Assert.Equal(worth, TownPortalService.WorthTakingBack(there, destination, fromThere, fromTown, new RetreatOptions().HitAndRunAreas,
            () => read = true));
        // (The portal in town is read last, and only when the rest holds.)
        Assert.Equal(worth, read);
    }

    [Fact]
    public void No_portal_standing_in_town_is_not_worth_it() =>
        Assert.False(TownPortalService.WorthTakingBack(AreaId.BlackMarsh, AreaId.BlackMarsh, 0, 3, new RetreatOptions().HitAndRunAreas, () => false));

    // ---- The service ----

    [Fact]
    public async Task Without_a_portal_remembered_nothing_is_taken()
    {
        var (service, legacy, _) = Make();
        Assert.False(await service.TakePortalBackAsync(AreaId.BlackMarsh));
        Assert.Empty(legacy.Calls);
    }

    [Fact]
    public async Task Back_through_the_portal_into_a_quiet_level()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Her"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.True(await service.TakePortalBackAsync(AreaId.BlackMarsh));
        Assert.Null(service.Tracker.Area);
        Assert.Equal(["use TownPortal", "loading"], legacy.Calls);
        Assert.Equal(AreaId.BlackMarsh, game.Player!.Area);
    }

    [Fact]
    public async Task The_trip_back_hands_its_token_to_the_portal_s_click()
    {
        // (Stage 63: the portal trips are asynchronous; the click on the portal awaited with the trip's token.)
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Her"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        using var source = new CancellationTokenSource();
        Assert.True(await service.TakePortalBackAsync(AreaId.BlackMarsh, source.Token));
        Assert.Equal([source.Token], legacy.Tokens);
    }

    [Fact]
    public async Task A_portal_not_worth_taking_is_forgotten()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Her"));
        legacy.Routes[(AreaId.BlackMarsh, AreaId.ColdPlains)] = 3;
        legacy.Routes[(AreaId.RogueEncampment, AreaId.ColdPlains)] = 1;
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.False(await service.TakePortalBackAsync(AreaId.ColdPlains));
        Assert.Null(service.Tracker.Area);
        Assert.Empty(legacy.Calls);
    }

    [Fact]
    public async Task A_pack_waiting_at_the_portal_in_a_lair_sends_her_straight_back_to_town()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Her"));
        legacy.Waiting = Enumerable.Range(0, 5).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal)).ToList();
        service.Tracker.Remember(AreaId.DurielsLair);
        Assert.False(await service.TakePortalBackAsync(AreaId.DurielsLair));
        Assert.Contains("proof: a pack at the portal", legacy.Calls);
        Assert.Contains("click Object 1", legacy.Calls);
        Assert.Equal(AreaId.RogueEncampment, game.Player!.Area);
    }

    [Fact]
    public async Task Back_through_her_portal_only_to_its_own_area()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Her"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.False(await service.ReturnThroughPortalAsync(AreaId.ColdPlains));
        Assert.Empty(legacy.Calls);
        Assert.True(await service.ReturnThroughPortalAsync(AreaId.BlackMarsh));
        Assert.Equal(AreaId.BlackMarsh, game.Player!.Area);
    }

    [Fact]
    public void Her_own_portal_is_the_nearest_of_hers_within_reach()
    {
        var (service, _, game) = Make();
        game.Objects.Add(Portal(1, new Point(103, 100), "Another"));
        game.Objects.Add(Portal(2, new Point(110, 100), "Her"));
        game.Objects.Add(Portal(3, new Point(106, 100), "Her"));
        var her = FakeGame.Alive(AreaId.BlackMarsh);
        Assert.Equal(new UnitId(3), service.OwnPortalHere(her, 12)?.Id);
        Assert.Null(service.OwnPortalHere(her, 5));
    }

    [Fact]
    public async Task No_scroll_and_no_portal_standing_is_no_way_home()
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        Assert.False(await service.TownPortalHomeAsync("Life is low."));
        Assert.Empty(legacy.Calls);
        Assert.Null(service.Tracker.Area);
    }

    // ---- Fixture ----

    private static Monster Monster(int id, MonsterId kind, MonsterType type) =>
        new() { Id = new UnitId((uint)(100 + id)), Class = kind, Type = type, Position = new Point(102, 100) };

    private static GameObject Portal(uint id, Point at, string owner) =>
        new() { Id = new UnitId(id), Class = ObjectId.TownPortal, Position = at, Owner = owner, Mode = 2 };

    private static (TownPortalService Service, Legacy Legacy, Game Game) Make()
    {
        var game = new Game { Player = FakeGame.Alive(AreaId.RogueEncampment) };
        var legacy = new Legacy(game);
        var clock = new FakeClock();
        var input = new KeptInput();
        var reader = game.Reader;
        var none = new NoRetreat();
        var retreat = new Retreat(new RetreatOptions(), clock, none.Player, new Lazy<D2Dotnet.Automation.Town.ITownPortalTrips>(none),
            new Lazy<D2Dotnet.Automation.Navigation.ITraveler>(none), new Lazy<D2Dotnet.Automation.Town.ITownHealer>(none));
        var ui = new GameUi(reader, new GameDatabase(new NoFiles()), input, new Area(), () => throw new InvalidOperationException("No player read."),
            () => throw new InvalidOperationException("No keys read."), clock, new NoCalibration(), message => throw new InvalidOperationException(message), HdLayout.Default);
        var inventory = new D2Dotnet.Automation.Steps.Panels.InventoryPanel(reader, input, () => throw new InvalidOperationException("No keys read."), clock, HdLayout.Default);
        var service = new TownPortalService(reader, clock, new FakeTransitions { OnLoading = legacy.WaitWhileLoading, OnArea = legacy.WaitForArea }, new NoCaster(), inventory, ui, new ActivityReporter(clock.Time), new PortalTracker(),
            new ArrivalOptions(), retreat, new NoMovement(), legacy);
        return (service, legacy, game);
    }

    internal sealed class Game : IGameReadSource
    {
        public MainPlayer? Player { get; set; }

        public List<GameObject> Objects { get; } = [];

        public Inventory Inventory { get; set; } = new();

        public GameReader Reader { get; }

        public Game() =>
            Reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

        public T Read<T>(string read) => (T)(read switch
        {
            "MainPlayer" => Player,
            "Objects" => (object)Objects.ToList(),
            "Inventory" => Inventory,
            "Menus" => default(OpenMenus),
            "IsInGame" or "PlayerInWorld" => Player is not null,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;

        public void MoveTo(AreaId area) => Player = Player! with { Area = area };
    }

    private sealed class Legacy(Game game) : ILegacyTownPortal
    {
        public List<string> Calls { get; } = [];

        public Dictionary<(AreaId, AreaId), int> Routes { get; } = [];

        public List<Monster> Waiting { get; set; } = [];

        public AreaId Town => AreaId.RogueEncampment;

        public MainPlayer Player() => game.Player!;

        public int? RouteLength(AreaId from, AreaId to) => Routes.TryGetValue((from, to), out var n) ? n : 3;

        // (The fixture's portal leads to whichever area the caller waits for: the Black Marsh or Duriel's lair.)
        public List<CancellationToken> Tokens { get; } = [];

        public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            return Task.FromResult(UseObject(objectClass, until));
        }

        public bool UseObject(ObjectId objectClass, Func<bool> until)
        {
            Calls.Add($"use {objectClass}");
            foreach (var area in new[] { AreaId.BlackMarsh, AreaId.DurielsLair })
            {
                game.MoveTo(area);
                if (until())
                    return true;
            }

            game.MoveTo(Town);
            return false;
        }

        public Task InteractAsync(UnitType type, UnitId id, Point position, CancellationToken cancellationToken = default)
        {
            Interact(type, id, position);
            return Task.CompletedTask;
        }

        public void Interact(UnitType type, UnitId id, Point position)
        {
            Calls.Add($"click {type} {id.Value}");
            game.MoveTo(Town);
        }

        public void WaitWhileLoading() => Calls.Add("loading");

        public bool WaitForArea(AreaId area, int seconds) => game.Player!.Area == area;

        public Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default)
        {
            DrinkIfNeeded(player);
            return Task.CompletedTask;
        }

        public void DrinkIfNeeded(MainPlayer player)
        {
        }

        public Task ClearCursorAsync(CancellationToken cancellationToken = default)
        {
            ClearCursor();
            return Task.CompletedTask;
        }

        public void ClearCursor() => Calls.Add("clear cursor");

        public void ClosePanels() => Calls.Add("close panels");

        public IEnumerable<Monster> Enemies(Point from, int range) => Waiting;

        public Task FightNearbyAsync(int range, CancellationToken cancellationToken = default)
        {
            FightNearby(range);
            return Task.CompletedTask;
        }

        public void FightNearby(int range) => Calls.Add("fight");

        public MapGrid GridHere() => throw new InvalidOperationException("No grid in this fixture.");

        public IReadOnlyList<Point> GroundFire() => [];

        public bool InFire(Point point, IReadOnlyList<Point> fire) => false;

        public float MissileHalfWidth => 0.75f;

        public Task<bool> TeleportToAsync(Point point, bool quick, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(TeleportTo(point, quick));
        }

        public bool TeleportTo(Point point, bool quick) => false;

        public void Aim(Point player, Point target, int aimHeight)
        {
        }

        public void Failure(string message) => Calls.Add($"failure: {message}");

        public void Proof(string moment) => Calls.Add($"proof: {moment}");
    }

    private sealed class NoMovement : IMovement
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

    // (Stage 69, step 7: was the ILegacyRetreat seam's fake; the retreat's portal home, travel and healer, doing nothing.)
    private sealed class NoRetreat : D2Dotnet.Automation.Town.ITownPortalTrips, D2Dotnet.Automation.Navigation.ITraveler, D2Dotnet.Automation.Town.ITownHealer
    {
        public AreaId Town => AreaId.RogueEncampment;

        public MainPlayer Player() => FakeGame.Alive(AreaId.RogueEncampment);

        public int ScrollsCarried() => 0;

        public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<bool> TakePortalBackAsync(AreaId destination, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public void ForgetPortal()
        {
        }

        public bool HasRouteToTown(AreaId from) => true;

        public Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoCaster : ISkillCaster
    {
        public int? KeyFor(SkillId skill) => null;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(RightSkillSelection.NoKey);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class Area : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 1280, 720);
    }

    private sealed class NoCalibration : IUiCalibrationStore
    {
        public UiCalibration Load(int width, int height) => throw new IOException("Not calibrated.");

        public void Save(int width, int height, UiCalibration calibration) => throw new InvalidOperationException("Nothing is calibrated here.");
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}
