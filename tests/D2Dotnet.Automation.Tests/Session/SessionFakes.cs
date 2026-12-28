using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Session;

// Stage 26 of the architecture's migration: fakes for the session's and the death's tests: a game read from settable parts, a
// clock whose waits move a fake time on, the input kept, the corpse store in memory, and the seams recorded.

/// <summary>A game whose reads are the parts set here (no process behind it).</summary>
internal sealed class FakeGame : IGameReadSource
{
    /// <summary>This game, read with the tables of <paramref name="data"/>.</summary>
    public GameReader ReaderOver(GameDatabase data) => new(new GameProcess(new NoMemory()), data, default(GameOffsets)) { Source = this };

    public MainPlayer? Player { get; set; }

    public List<PlayerUnit> Players { get; } = [];

    public Inventory Inventory { get; set; } = new();

    /// <summary>The monsters about them (stage 69, step 17: the levelling and the farm runs read them).</summary>
    public List<Monster> Monsters { get; } = [];

    public List<Monster> Corpses { get; } = [];

    /// <summary>The objects about them, their portals among them.</summary>
    public List<GameObject> Objects { get; } = [];

    /// <summary>The quests (none begun unless set).</summary>
    public Dictionary<QuestId, QuestStatus> Quests { get; } = [];

    /// <summary>The difficulty of the game's map, for what reads it (null: a read this fake does not hold).</summary>
    public Difficulty? Difficulty { get; set; }

    public OpenMenus Menus { get; set; }

    /// <summary>The menus as they are at each read, instead of <see cref="Menus"/>.</summary>
    public Func<OpenMenus>? ReadMenus { get; set; }

    /// <summary>Their keys.</summary>
    public KeyBindings Keys { get; set; } = new() { Inventory = new KeyBinding(new Key(0x49, 0), default) };

    /// <summary>The widgets shown.</summary>
    public HashSet<string> Widgets { get; } = [];

    public GameReader Reader { get; }

    public FakeGame() =>
        Reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

    public T Read<T>(string read) => (T)(read switch
    {
        "MainPlayer" => Player,
        "Players" => (object)Players.ToList(),
        "Inventory" => Inventory,
        "Monsters" => Monsters,
        "Corpses" => Corpses,
        "Objects" => Objects,
        "Quests" => Quests,
        "Map" when Difficulty is { } on && Player is { } here => new D2Dotnet.Maps.MapContext(1, on, here.Area),
        "KeyBindings" => Keys,
        "Menus" => ReadMenus?.Invoke() ?? Menus,
        "Widgets" => Widgets.ToDictionary(w => w, w => new Widget(w, true, true)),
        "IsInGame" or "PlayerInWorld" => Player is not null,
        _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
    })!;

    public static MainPlayer Alive(AreaId area, int life = 100) => new()
    {
        Area = area, IsMainPlayer = true, Name = "Ayla", Position = new Point(100, 100),
        Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]),
    };

    public static MainPlayer Dead(AreaId area) => Alive(area, life: 0);

    public static PlayerUnit Corpse() => new() { Name = "Ayla", IsCorpse = true, Position = new Point(102, 100) };

    public static Item Worn(ItemQuality quality, ItemId item) => new() { Class = item, Quality = quality, Location = ItemLocation.Equipped };

    /// <summary>What is round a spot, over this game (no monster table: the monsters' names are their ids).</summary>
    public SceneDescriber Scenes() =>
        new(Reader, NoCombatQueries(Reader));

    /// <summary>
    /// The monster reads over <paramref name="reader"/> with no game tables, no act and no attack: what needs neither
    /// (the enemies, the summoners, the names) is read; the act's difficulty or the hurt check, if asked, fails the test.
    /// </summary>
    public static MonsterQueries NoCombatQueries(GameReader reader, GameDatabase? data = null) =>
        new(reader, data ?? new GameDatabase(new NoFiles()), System.Reflection.DispatchProxy.Create<IActMap, NoCombat>(),
            new Lazy<IHurtCheck>(System.Reflection.DispatchProxy.Create<IHurtCheck, NoCombat>));

    /// <summary>
    /// Their read afresh as the library reads them (the <see cref="HeartbeatPlayer"/>), over <paramref name="player"/>
    /// through a heartbeat with no guard: each read is <paramref name="player"/>'s now.
    /// </summary>
    public static HeartbeatPlayer Heart(Func<MainPlayer> player)
    {
        var state = new PlayerState(player);
        return new HeartbeatPlayer(state, new Heartbeat([], state));
    }

    // The game state as the heartbeat reads it: them, and nothing else.
    private sealed class PlayerState(Func<MainPlayer> player) : IGameState
    {
        public long Generation => 0;

        public GameSnapshot Snapshot => throw new NotSupportedException();

        public MainPlayer Player => player();

        public IReadOnlyList<Monster> Monsters => [];

        public Inventory Inventory => throw new NotSupportedException();

        public IReadOnlyList<GameObject> Objects => [];

        public IReadOnlyDictionary<QuestId, QuestStatus> Quests => throw new NotSupportedException();

        public OpenMenus Menus => default;

        public void Invalidate()
        {
        }
    }

    /// <summary>A role given and never asked (a seam's, the monster reads' act or hurt check): any call fails the test.</summary>
    public class NoCombat : System.Reflection.DispatchProxy
    {
        /// <inheritdoc/>
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException($"{targetMethod?.Name} was asked of a role this test does not hold.");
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

/// <summary>A clock whose waits move <see cref="Time"/> on by their length, at once.</summary>
internal sealed class FakeClock : IGameClock
{
    public FakeTimeProvider Fake { get; } = new(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));

    public TimeProvider Time => Fake;

    public List<string> Waits { get; } = [];

    public Action? OnWait { get; set; }

    public void Sleep(TimeSpan duration, string why, CancellationToken cancellationToken = default)
    {
        Waits.Add(why);
        // (As the game clock: a cancelled token ends the wait with an OperationCanceledException; stage 61's tests.)
        cancellationToken.ThrowIfCancellationRequested();
        Fake.Advance(duration);
        OnWait?.Invoke();
    }

    public ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default)
    {
        Sleep(duration, why, cancellationToken);
        return ValueTask.CompletedTask;
    }

    // (As the game clock: looked at every 25 ms until met or the cap is gone, the time moved on as it goes, and the wait
    // listed once under its name when it was not met at once. Returning at once with the time standing still, a loop on the
    // clock never ended.)
    public ValueTask<bool> UntilAsync(Func<bool> done, TimeSpan timeout, string why, CancellationToken cancellationToken = default)
    {
        if (done())
            return ValueTask.FromResult(true);
        Waits.Add(why);
        for (var waited = TimeSpan.Zero; !done(); waited += Poll)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (waited >= timeout)
                return ValueTask.FromResult(false);
            Fake.Advance(Poll < timeout - waited ? Poll : timeout - waited);
            OnWait?.Invoke();
        }

        return ValueTask.FromResult(true);
    }

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(25);

    public ClockWait? WaitOn(int managedThreadId) => null;

    public IDisposable BeatOn(IHeartbeat heartbeat) => new Nothing();

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}

/// <summary>The keys and clicks sent, kept in order; <see cref="OnKey"/> acts on a key (the game answering it).</summary>
internal sealed class KeptInput : IGameInput
{
    public List<int> Keys { get; } = [];

    public Action<int>? OnKey { get; set; }

    public List<(int X, int Y)> Clicks { get; } = [];

    public Action<(int X, int Y)>? OnClick { get; set; }

    private (int X, int Y) _aim;

    public void AimAt((int X, int Y) screen) => _aim = screen;

    public void LeftClick()
    {
        Clicks.Add(_aim);
        OnClick?.Invoke(_aim);
    }

    public void RightClick()
    {
    }

    public void ShiftLeftClick()
    {
    }

    public void RightClickStandingStill()
    {
    }

    public void PressKey(int virtualKey)
    {
        Keys.Add(virtualKey);
        OnKey?.Invoke(virtualKey);
    }

    public void ShiftPressKey(int virtualKey) => PressKey(virtualKey);

    public void TypeText(string text)
    {
    }

    public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
}

/// <summary>The corpse's marker and gear, in memory.</summary>
internal sealed class MemoryCorpseStore : ICorpseStore
{
    public string? Marker { get; set; }

    public string Gear { get; set; } = "";

    public bool Pending => Marker is not null;

    public IReadOnlyList<string> PendingLines() => Marker!.Split('\n');

    public void MarkPending(string text) => Marker = text;

    public void ClearPending() => Marker = null;

    public string RememberedGear() => Gear;

    public void RememberGear(string gear) => Gear = gear;
}

/// <summary>
/// The death's collaborators, recorded: the pickups, the heals, the pictures (a failure is the trail's: logged and
/// pictured), and the town (stage 69, step 7: was the ILegacyDeath seam's fake).
/// </summary>
internal sealed class RecordedDeath(FakeGame game) : ICorpsePickup, ITraveler, IScreenshots
{
    public List<string> Calls { get; } = [];

    public AreaId Town { get; set; } = AreaId.RogueEncampment;

    public Action? OnPickUp { get; set; }

    /// <summary>The trail a failure goes through (no trail running: logged and pictured here).</summary>
    public ProofTrail Proof => field ??= NewProof();

    public MainPlayer Player() => game.Player ?? throw new AutomationStoppedException("Not in a game.");

    public Task PickUpCorpseAsync(CancellationToken cancellationToken = default)
    {
        PickUpCorpse();
        return Task.CompletedTask;
    }

    public void PickUpCorpse()
    {
        Calls.Add("pick up");
        OnPickUp?.Invoke();
    }

    public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default)
    {
        HealInTown(below);
        return Task.CompletedTask;
    }

    public void HealInTown(int below) => Calls.Add($"heal below {below}");

    public bool WaitForArea(AreaId area, int seconds)
    {
        Calls.Add($"wait for {area}");
        return true;
    }

    public bool HasRouteToTown(AreaId from) => throw new InvalidOperationException("No route asked of the death.");

    public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("No walk as a traveller is asked here.");

    public Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No travel asked of the death.");

    public string Folder => "";

    public string? Screenshot(string reason)
    {
        Calls.Add($"screenshot: {reason}");
        return null;
    }

    public string? Save(string folder, string prefix, string reason, bool log) => Screenshot(reason);

    public void KeepWithinBudget()
    {
    }

    public void Flush()
    {
    }

    private ProofTrail NewProof()
    {
        var events = new AutomationEventBus();
        return new ProofTrail(this, events, new AreaArrivalGuard(events));
    }
}

/// <summary>The waits between areas, answered by <see cref="OnLoading"/> and <see cref="OnArea"/> (stage 31: they were the seams').</summary>
internal sealed class FakeTransitions : D2Dotnet.Automation.Navigation.IAreaTransitionWaiter
{
    public Action OnLoading { get; init; } = () => { };

    public Func<AreaId, int, bool> OnArea { get; init; } = (_, _) => true;

    public List<string> Calls { get; } = [];

    public Task WaitWhileInAsync(AreaId start, int seconds, double? stillFor = null, CancellationToken cancellationToken = default)
    {
        WaitWhileIn(start, seconds, stillFor);
        return Task.CompletedTask;
    }

    public Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) => Task.FromResult(WaitForArea(area, seconds));

    public Task WaitWhileLoadingAsync(CancellationToken cancellationToken = default)
    {
        WaitWhileLoading();
        return Task.CompletedTask;
    }

    public void WaitWhileIn(AreaId start, int seconds, double? stillFor = null) => Calls.Add($"while in {start}");

    public bool WaitForArea(AreaId area, int seconds) => OnArea(area, seconds);

    public void WaitWhileLoading() => OnLoading();
}
