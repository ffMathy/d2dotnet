using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// The input stack moved into the library at stage 17 of the architecture's migration: <see cref="IGameInput"/> and its
/// OS-neutral wrappers in <c>D2Dotnet.Automation.Steps</c>, the Win32 side (the hook, the window-message input, the
/// hovered-unit override, the game window, Interop) in <c>D2Dotnet.Automation.Windows</c>, none of it left in the
/// SampleBot; the hook's file keeps its name, so NoRealInputTests' exemption for its lookups still applies to it alone.
/// </summary>
public sealed class InputStackTests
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

    [Theory]
    [InlineData(typeof(IGameInput), "D2Dotnet.Automation", "D2Dotnet.Automation.Steps")]
    [InlineData(typeof(IInputHook), "D2Dotnet.Automation", "D2Dotnet.Automation.Steps")]
    [InlineData(typeof(NoInput), "D2Dotnet.Automation", "D2Dotnet.Automation.Steps")]
    [InlineData(typeof(InstrumentedGameInput), "D2Dotnet.Automation", "D2Dotnet.Automation.Steps")]
    [InlineData(typeof(InputHook), "D2Dotnet.Automation.Windows", "D2Dotnet.Automation.Windows")]
    [InlineData(typeof(WindowMessageInput), "D2Dotnet.Automation.Windows", "D2Dotnet.Automation.Windows")]
    [InlineData(typeof(HoveredUnitOverride), "D2Dotnet.Automation.Windows", "D2Dotnet.Automation.Windows")]
    [InlineData(typeof(GameWindow), "D2Dotnet.Automation.Windows", "D2Dotnet.Automation.Windows")]
    [InlineData(typeof(Interop), "D2Dotnet.Automation.Windows", "D2Dotnet.Automation.Windows")]
    public void Each_moved_type_is_public_in_its_library(Type type, string assembly, string ns)
    {
        Assert.Equal(assembly, type.Assembly.GetName().Name);
        Assert.Equal(ns, type.Namespace);
        Assert.True(type.IsPublic);
    }

    [Fact]
    public void The_hook_implements_IInputHook_and_the_window_input_is_an_IGameInput()
    {
        Assert.True(typeof(IInputHook).IsAssignableFrom(typeof(InputHook)));
        Assert.True(typeof(IGameInput).IsAssignableFrom(typeof(WindowMessageInput)));
    }

    [Fact]
    public void The_hook_keeps_its_file_name_so_the_no_real_input_exemption_holds()
    {
        var src = Path.Combine(RepositoryRoot(), "src");
        var hooks = Directory.EnumerateFiles(src, "InputHook.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(src, f).Replace('\\', '/'))
            .ToList();
        Assert.Equal(["D2Dotnet.Automation.Windows/InputHook.cs"], hooks);
    }

    // A death or a stop thrown at the safe point of Hold's own wait: the unit was written on for good.
    [Fact]
    public void A_hold_interrupted_in_its_wait_holds_nothing()
    {
        var clock = new GameClock(TimeProvider.System, options: new ClockOptions { BeatOnWait = true, BeatEvery = TimeSpan.Zero });
        var memory = new CountedWrites();
        using var hovered = new HoveredUnitOverride(memory, 0x1000, clock);
        using (clock.BeatOn(new DyingHeart()))
            Assert.Throws<CharacterDiedException>(() => hovered.Holding(UnitType.Monster, new UnitId(77)));

        Thread.Sleep(50); // (the write it was in the middle of)
        var written = memory.Count;
        Thread.Sleep(150);
        Assert.Equal(written, memory.Count);
    }

    // (A hop in the middle of an attack: nothing hovered while it is cast, the attack's target again after it.)
    [Fact]
    public void Nothing_held_as_hovered_goes_over_the_unit_an_attack_holds_and_gives_it_back()
    {
        var memory = new LastWrite();
        using var hovered = new HoveredUnitOverride(memory, 0x1000, new GameClock(TimeProvider.System));
        using (hovered.Holding(UnitType.Monster, new UnitId(77)))
        {
            Assert.True(hovered.Holds);
            using (hovered.HoldingNone())
                Assert.True(SpinWait.SpinUntil(() => memory.Unit == 0, 1000));
            Assert.True(SpinWait.SpinUntil(() => memory.Unit == 77, 1000));
        }

        Assert.False(hovered.Holds);
    }

    private sealed class LastWrite : IProcessMemoryWriter
    {
        private uint _unit = uint.MaxValue;

        public uint Unit => Volatile.Read(ref _unit);

        public void Write(nuint address, byte[] data) => Volatile.Write(ref _unit, BitConverter.ToUInt32(data, 8));
    }

    private sealed class CountedWrites : IProcessMemoryWriter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Write(nuint address, byte[] data) => Interlocked.Increment(ref _count);
    }

    private sealed class DyingHeart : IHeartbeat
    {
        public DateTimeOffset LastBeat => DateTimeOffset.MinValue;

        public void Beat() => throw new CharacterDiedException(AreaId.BloodMoor, default);
    }

    [Fact]
    public void NoInput_refuses_every_send()
    {
        var input = new NoInput();
        Assert.Throws<InvalidOperationException>(() => input.AimAt((1, 1)));
        Assert.Throws<InvalidOperationException>(input.LeftClick);
        Assert.Throws<InvalidOperationException>(input.RightClick);
        Assert.Throws<InvalidOperationException>(input.ShiftLeftClick);
        Assert.Throws<InvalidOperationException>(input.RightClickStandingStill);
        Assert.Throws<InvalidOperationException>(() => input.PressKey(0x41));
        Assert.Throws<InvalidOperationException>(() => input.ShiftPressKey(0x31));
        Assert.Throws<InvalidOperationException>(() => input.TypeText("5"));
        Assert.Throws<InvalidOperationException>(() => input.Peek((1, 1), () => 1));
    }
}
