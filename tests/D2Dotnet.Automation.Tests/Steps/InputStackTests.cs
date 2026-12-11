using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// The input stack moved into the library at stage 17 of docs/architecture.md: <see cref="IGameInput"/> and its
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
    public void The_SampleBot_keeps_none_of_the_old_input_types()
    {
        var names = typeof(Bot).Assembly.GetTypes().Select(t => t.FullName).ToHashSet();
        foreach (var old in new[] { "IGameInput", "NoInput", "BackgroundInput", "InputHook", "HoverOverride", "Native", "GameWindow", "InstrumentedGameInput" })
            Assert.DoesNotContain(old, names);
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
        Assert.Null(((IGameInput)input).Hook);
    }

    private sealed class FakeHook : IInputHook
    {
        public void Aim((int X, int Y) screen) { }

        public void Shift(bool down) { }

        public void WriteGame(nuint address, byte[] data) { }

        public void Release() { }

        public (int CursorMoves, int CursorClips, int FocusGrabs) Blocked() => default;

        public bool AimOn => false;

        public (int Cursor, int KeyState, int AsyncKeyState, int CursorInfo, int MessagePos, int KeyboardState, int RawInput) Calls() => default;
    }

    private sealed class HookedInput(IInputHook hook) : IGameInput
    {
        public IInputHook? Hook => hook;

        public void AimAt((int X, int Y) screen) { }

        public void LeftClick() { }

        public void RightClick() { }

        public void ShiftLeftClick() { }

        public void RightClickStandingStill() { }

        public void PressKey(int virtualKey) { }

        public void ShiftPressKey(int virtualKey) { }

        public void TypeText(string text) { }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }

    [Fact]
    public void The_instrumented_input_gives_the_hook_of_the_input_it_wraps()
    {
        var hook = new FakeHook();
        var input = new InstrumentedGameInput(new HookedInput(hook), new GameStateGeneration());
        Assert.Same(hook, input.Hook);
    }
}
