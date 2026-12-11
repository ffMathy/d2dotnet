using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// Stage 18 of docs/architecture.md: units are clicked through an <see cref="IUnitTargeter"/>. With the hook in the
/// game that is <see cref="MemoryUnitTargeter"/> (was ClickTargets.Interact), and nothing that searches the screen can
/// be resolved (principle 5); without one, <see cref="ScreenSearchTargeter"/> (was ClickTargets.Click's search).
/// </summary>
public sealed class UnitTargetingTests
{
    private static readonly Lazy<GameWindow> Window = new(HiddenWindow);

    [Fact]
    public void With_a_hook_ScreenSearchTargeter_cannot_be_resolved()
    {
        var hook = new FakeHook();
        var services = new ServiceCollection().AddUnitTargeting(hook, hook);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ScreenSearchTargeter));
        Assert.DoesNotContain(services, d => d.ImplementationType == typeof(ScreenSearchTargeter));
        Assert.Contains(services, d => d.ServiceType == typeof(MemoryUnitTargeter));
        using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetService<ScreenSearchTargeter>());
        Assert.NotNull(provider.GetService<IInputHook>());
        Assert.Same(hook, provider.GetService<IProcessMemoryWriter>());
    }

    [Fact]
    public void Without_a_hook_only_the_screen_search_is_registered()
    {
        var services = new ServiceCollection().AddUnitTargeting(hook: null, memory: null);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(MemoryUnitTargeter));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IInputHook));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IProcessMemoryWriter));
        Assert.Contains(services, d => d.ServiceType == typeof(ScreenSearchTargeter));
        using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetService<MemoryUnitTargeter>());
    }

    [GoldenFact]
    public void The_registered_targeter_is_the_memory_one_with_a_hook_and_the_screen_one_without()
    {
        foreach (var hooked in new[] { true, false })
        {
            var hook = hooked ? new FakeHook() : null;
            var services = new ServiceCollection()
                .AddSingleton<IGameInput>(new FakeInput())
                .AddSingleton(Reader())
                .AddSingleton(Window.Value)
                .AddSingleton<IGameClock>(new GameClock())
                .AddSingleton<ILearnedClickStore>(new MemoryClickStore())
                .AddUnitTargeting(hook, hook, _ => () => new Point(100, 100));
            using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
            var targeter = provider.GetRequiredService<IUnitTargeter>();
            if (hooked)
            {
                Assert.IsType<MemoryUnitTargeter>(targeter);
                Assert.Null(provider.GetService<ScreenSearchTargeter>());
            }
            else
            {
                Assert.IsType<ScreenSearchTargeter>(targeter);
            }
        }
    }

    [Fact]
    public void The_memory_click_writes_the_hovered_unit_while_it_clicks_at_the_unit()
    {
        var hook = new FakeHook();
        var input = new FakeInput();
        using var targeter = new MemoryUnitTargeter(input, hook, 0x1234, Window.Value, () => new Point(100, 100), new GameClock());
        Assert.True(SyncBridge.Run(() => targeter.InteractAsync(new UnitRef(UnitType.Object, new UnitId(77), new Point(104, 100)), MouseButton.Right, (0, -30))));

        Assert.NotEmpty(hook.Writes);
        var (address, record) = hook.Writes[0];
        Assert.Equal((nuint)0x1234, address);
        Assert.Equal(1, BitConverter.ToUInt16(record, 0));
        Assert.Equal((uint)UnitType.Object, BitConverter.ToUInt32(record, 4));
        Assert.Equal(77u, BitConverter.ToUInt32(record, 8));
        Assert.Equal([$"Aim {Window.Value.ToScreen(new Point(100, 100), new Point(104, 100), (0, -30))}", "RightClick"], input.Sent);
    }

    [Fact]
    public void The_memory_click_aims_20_pixels_up_the_unit_by_default_with_the_left_button()
    {
        var hook = new FakeHook();
        var input = new FakeInput();
        using var targeter = new MemoryUnitTargeter(input, hook, 0, Window.Value, () => new Point(50, 50), new GameClock());
        SyncBridge.Run(() => targeter.InteractAsync(new UnitRef(UnitType.Tile, new UnitId(3), new Point(52, 49))));
        Assert.Equal([$"Aim {Window.Value.ToScreen(new Point(50, 50), new Point(52, 49), (0, -20))}", "LeftClick"], input.Sent);
    }

    [Fact]
    public void The_screen_search_learns_the_point_the_game_took_and_clicks_there()
    {
        var me = new Point(200, 200);
        var unit = new UnitRef(UnitType.Item, new UnitId(9), new Point(202, 201), "Item", null, (0, -5));
        var under = Window.Value.ToScreen(me, unit.Position, (10, -30));
        var input = new FakeInput();
        var store = new MemoryClickStore();
        var targeter = new ScreenSearchTargeter(input, () => input.LastPeek == under ? new HoveredUnit(UnitType.Item, new UnitId(9)) : null,
            Window.Value, () => me, store);

        Assert.True(SyncBridge.Run(() => targeter.InteractAsync(unit)));
        Assert.True(store.TryGetClickPoint("Item", out var learned));
        Assert.Equal((10, -30), learned);
        Assert.Equal([$"Aim {under}", "LeftClick"], input.Sent.Where(s => !s.StartsWith("Peek", StringComparison.Ordinal)));

        // The next click goes straight to the point learned: one peek, then the click.
        input.Sent.Clear();
        Assert.True(SyncBridge.Run(() => targeter.InteractAsync(unit)));
        Assert.Equal([$"Peek {under}", $"Aim {under}", "LeftClick"], input.Sent);
    }

    [Fact]
    public void The_screen_search_gives_up_when_the_unit_is_under_no_point_and_holds_nothing()
    {
        var input = new FakeInput();
        var targeter = new ScreenSearchTargeter(input, () => null, Window.Value, () => new Point(10, 10), new MemoryClickStore());
        var unit = new UnitRef(UnitType.Object, new UnitId(1), new Point(12, 10), "Object:1", (0, -30), (0, -30));
        Assert.False(SyncBridge.Run(() => targeter.InteractAsync(unit)));
        Assert.DoesNotContain(input.Sent, s => s is "LeftClick" or "RightClick");
        using (targeter.Hold(unit))
        {
        }
    }

    [Fact]
    public void The_search_points_are_those_of_the_old_ClickTargets()
    {
        Assert.Equal(OldCandidates((0, -5), false), ScreenSearchTargeter.Candidates((0, -5)));
        Assert.Equal(OldCandidates((0, -40), true), ScreenSearchTargeter.Candidates((0, -40), wide: true));
        Assert.Equal(16 * 9, ScreenSearchTargeter.Candidates((0, 0)).Count());
    }

    [Fact]
    public void ClickTargets_keeps_only_forwarders()
    {
        var methods = typeof(ClickTargets).GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(methods, m => m.Name is "Candidates" or "Press");
    }

    // ClickTargets.Candidates as it was before stage 18, verbatim.
    private static IEnumerable<(int X, int Y)> OldCandidates((int X, int Y) start, bool wide)
    {
        var points = new List<(int X, int Y)>();
        var (up, side, step) = wide ? (300, 120, 20) : (150, 40, 10);
        for (var dy = 0; dy >= -up; dy -= step)
        {
            for (var dx = -side; dx <= side; dx += step)
                points.Add((dx, dy));
        }

        return points.OrderBy(p => Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y));
    }

    private static GameReader Reader() =>
        new(new GameProcess(new NoMemory()), GoldenGame.Install!.Data, default(GameOffsets));

    private static GameWindow HiddenWindow()
    {
        // A borderless window that is never shown, 1280 by 720 (as the golden tests' TestBot has).
        var window = new System.Windows.Forms.NativeWindow();
        window.CreateHandle(new System.Windows.Forms.CreateParams { Style = unchecked((int)0x80000000), Width = 1280, Height = 720, Caption = "targeting" });
        return GameWindow.FromHandle(window.Handle, new GameClock());
    }

    private sealed class FakeHook : IInputHook, IProcessMemoryWriter
    {
        private readonly Lock _lock = new();
        private readonly List<(nuint Address, byte[] Data)> _writes = [];

        public List<(nuint Address, byte[] Data)> Writes
        {
            get
            {
                lock (_lock)
                    return [.. _writes];
            }
        }

        public void Aim((int X, int Y) screen) { }

        public void Shift(bool down) { }

        public void Write(nuint address, byte[] data)
        {
            lock (_lock)
            {
                if (_writes.Count < 1000)
                    _writes.Add((address, data));
            }
        }

        public BlockedCalls Blocked => default;
    }

    private sealed class FakeInput : IGameInput
    {
        public List<string> Sent { get; } = [];

        public (int X, int Y)? LastPeek { get; private set; }

        public void AimAt((int X, int Y) screen) => Sent.Add($"Aim {screen}");

        public void LeftClick() => Sent.Add("LeftClick");

        public void RightClick() => Sent.Add("RightClick");

        public void ShiftLeftClick() => Sent.Add("ShiftLeftClick");

        public void RightClickStandingStill() => Sent.Add("RightClickStandingStill");

        public void PressKey(int virtualKey) => Sent.Add($"PressKey {virtualKey}");

        public void ShiftPressKey(int virtualKey) => Sent.Add($"ShiftPressKey {virtualKey}");

        public void TypeText(string text) => Sent.Add($"TypeText {text}");

        public T Peek<T>((int X, int Y) screen, Func<T> read)
        {
            Sent.Add($"Peek {screen}");
            LastPeek = screen;
            return read();
        }
    }

    private sealed class MemoryClickStore : ILearnedClickStore
    {
        private readonly Dictionary<string, (int X, int Y)> _points = [];
        private readonly Dictionary<MonsterId, int> _heights = [];

        public bool TryGetClickPoint(string kind, out (int X, int Y) point) => _points.TryGetValue(kind, out point);

        public void SetClickPoint(string kind, (int X, int Y) point) => _points[kind] = point;

        public bool TryGetTradeHeight(MonsterId npc, out int height) => _heights.TryGetValue(npc, out height);

        public void SetTradeHeight(MonsterId npc, int height) => _heights[npc] = height;
    }

    // A process with nothing in it: nothing is read from it here.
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
