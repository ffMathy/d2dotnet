using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// Stage 19 of docs/architecture.md: the hook no longer leaks through the input. <see cref="IGameInput"/> has no
/// <c>Hook</c>; code that needs the hover takes <see cref="IUnitTargeter"/>, the aim or Shift <see cref="IInputHook"/>
/// (narrowed to section 5.2's aim, Shift and blocked calls), and a write into the game
/// <see cref="IProcessMemoryWriter"/> (the hook's <see cref="InputHook.Memory"/>).
/// </summary>
public sealed class NoHookLeakTests
{
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "D2Dotnet.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"D2Dotnet.slnx not found above {AppContext.BaseDirectory}");
    }

    [Fact]
    public void No_input_has_a_hook()
    {
        var inputs = new[] { typeof(IGameInput).Assembly, typeof(WindowMessageInput).Assembly, typeof(GoalHost).Assembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => typeof(IGameInput).IsAssignableFrom(t))
            .ToList();
        Assert.Contains(typeof(WindowMessageInput), inputs);
        Assert.Contains(typeof(InstrumentedGameInput), inputs);
        Assert.Contains(typeof(NoInput), inputs);
        foreach (var input in inputs)
            Assert.Null(input.GetProperty("Hook"));
    }

    [Fact]
    public void The_hook_interface_is_the_aim_Shift_and_the_blocked_calls()
    {
        var members = typeof(IInputHook).GetMembers().Select(m => m.Name).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["Aim", "Blocked", "Shift", "get_Blocked"], members);
        Assert.Equal(typeof(BlockedCalls), typeof(IInputHook).GetProperty("Blocked")!.PropertyType);
    }

    [Fact]
    public void The_hook_writes_into_the_game_through_its_memory_writer_only()
    {
        Assert.Null(typeof(InputHook).GetMethod("WriteGame"));
        Assert.True(typeof(IProcessMemoryWriter).IsAssignableFrom(typeof(InputHook).GetProperty(nameof(InputHook.Memory))!.PropertyType));
        Assert.True(typeof(IProcessMemoryWriter).IsAssignableFrom(typeof(ProcessMemoryWriter)));
        Assert.Empty(typeof(ProcessMemoryWriter).GetConstructors()); // made by the hook alone, over its handle
    }

    [Fact]
    public void Nothing_reaches_the_hook_through_the_input()
    {
        var root = RepositoryRoot();
        var leaks = new[] { "src", "tests" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.EndsWith(nameof(NoHookLeakTests) + ".cs", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f) is var text
                        && (text.Contains("Input.Hook", StringComparison.Ordinal) || text.Contains("input.Hook", StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(leaks);
    }

    // Stage 69 (step 2): the aim (GameWindowAim) and the clicks on units (UnitClicks) moved out of the bot into the
    // Windows project; they see the hook only through the targeter and the input, never the hook or its writer.
    [Fact]
    public void The_aim_and_the_clicks_on_units_reach_no_hook()
    {
        foreach (var type in new[] { typeof(GameWindowAim), typeof(UnitClicks) })
        {
            foreach (var constructor in type.GetConstructors())
            {
                Assert.DoesNotContain(constructor.GetParameters(), p => typeof(IInputHook).IsAssignableFrom(p.ParameterType)
                                                                        || typeof(IProcessMemoryWriter).IsAssignableFrom(p.ParameterType));
            }

            Assert.Null(type.GetProperty("Hook"));
        }
    }

    [Fact]
    public void A_hook_without_its_writer_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddWindowsGameInput(new FakeHook(), memory: null));
    }

    [Fact]
    public void The_hover_override_writes_the_held_unit_through_the_writer()
    {
        var memory = new FakeMemory();
        using var hover = new HoveredUnitOverride(memory, 0x40, new GameClock());
        hover.Hold(UnitType.Monster, new UnitId(7));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (memory.Count == 0 && DateTime.UtcNow < deadline)
            Thread.Yield();
        var (address, record) = memory.First!.Value;
        Assert.Equal((nuint)0x40, address);
        Assert.Equal(1, BitConverter.ToUInt16(record, 0));
        Assert.Equal((uint)UnitType.Monster, BitConverter.ToUInt32(record, 4));
        Assert.Equal(7u, BitConverter.ToUInt32(record, 8));
    }

    [Fact]
    public void The_blocked_calls_compare_by_value_as_the_log_line_needs()
    {
        // Quests logs the blocked calls only when they changed since the last line.
        Assert.Equal(new BlockedCalls(1, 2, 3), new BlockedCalls(1, 2, 3));
        Assert.NotEqual(new BlockedCalls(1, 2, 3), new BlockedCalls(1, 2, 4));
        Assert.Equal(default, new BlockedCalls(0, 0, 0));
    }

    private sealed class FakeHook : IInputHook
    {
        public void Aim((int X, int Y) screen) { }

        public void Shift(bool down) { }

        public BlockedCalls Blocked => default;
    }

    private sealed class FakeMemory : IProcessMemoryWriter
    {
        private readonly Lock _lock = new();
        private (nuint Address, byte[] Data)? _first;
        private int _count;

        public int Count
        {
            get
            {
                lock (_lock)
                    return _count;
            }
        }

        public (nuint Address, byte[] Data)? First
        {
            get
            {
                lock (_lock)
                    return _first;
            }
        }

        public void Write(nuint address, byte[] data)
        {
            lock (_lock)
            {
                _first ??= (address, data);
                _count++;
            }
        }
    }
}
