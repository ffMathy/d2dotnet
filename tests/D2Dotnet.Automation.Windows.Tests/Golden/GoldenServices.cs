using System.Windows.Forms;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// The game's provider for a golden test (stage 69, step 21, of docs/architecture.md: was TestBot round a Bot): the
/// library's roles (<c>AddRoles</c>, a part of each test project's own: the library as it registers itself in
/// D2Dotnet.Automation.Windows.Tests, the SampleBot's choices with it in SampleBot.Tests) and <c>AddWindowsGameInput</c>
/// without a hook (the screen search, the clicks on units and the aim), over a reader that answers from a <see cref="ReplaySource"/> (no game process
/// is read), a <see cref="RecordingGameInput"/>, a hidden 1280 by 720 window and the installed game's data and maps
/// (<see cref="GoldenGame"/>). Each has a clock, a log and an event bus of its own, so parallel tests do not see each other's.
/// </summary>
internal sealed partial class GoldenServices
{
    private static readonly Lazy<GameWindow> _window = new(HiddenWindow);
    private static readonly Dictionary<(uint Seed, Difficulty Difficulty, ActId Act), GeneratedAct> Acts = [];

    private GoldenServices(IServiceProvider services, ReplaySource source, RecordingGameInput input) =>
        (Services, Source, Input) = (services, source, input);

    /// <summary>The game's provider, every role resolved from it.</summary>
    public IServiceProvider Services { get; }

    public ReplaySource Source { get; }

    public RecordingGameInput Input { get; }

    /// <summary>The role <typeparamref name="T"/>.</summary>
    public T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    /// <summary>Her, read anew at a heartbeat.</summary>
    public MainPlayer Player() => Get<HeartbeatPlayer>().Player();

    /// <summary>The collision of the level she is in.</summary>
    public MapGrid GridHere() => Get<IPlayerGrid>().GridHere();

    /// <summary>The roles at <paramref name="moment"/>; its act's map generated once for every test (as once a game in play).</summary>
    public static GoldenServices At(Moment moment)
    {
        var game = GoldenGame.Install ?? throw new InvalidOperationException("The game is not installed.");
        var source = new ReplaySource(moment);
        var reader = new GameReader(new GameProcess(new NoMemory()), game.Data, default(GameOffsets)) { Source = source };
        var input = new RecordingGameInput();
        var made = new GoldenServices(For(reader, input, _window.Value, game), source, input);
        if (moment.Snapshot.Map is { } map && game.Data.Levels.Find(map.Area)?.Act is { } act)
        {
            lock (Acts)
            {
                if (!Acts.TryGetValue((map.Seed, map.Difficulty, act), out var generated))
                    Acts[(map.Seed, map.Difficulty, act)] = generated = game.Maps.Generate(map.Seed, map.Difficulty, act);
                made.Get<ActMapCache>().Use(generated);
            }

            // (What AddD2Automation's act cache sets when it generates the act.)
            var items = made.Get<GearEvaluator>();
            items.Difficulty = map.Difficulty;
            items.IsRunewordBase ??= item => made.Get<RunewordPlanner>().IsWorthyBase(item);
        }

        return made;
    }

    /// <summary>
    /// The provider over <paramref name="reader"/>, <paramref name="input"/>, <paramref name="window"/> and
    /// <paramref name="game"/>, validated as the GoalHost validates its own.
    /// </summary>
    public static ServiceProvider For(GameReader reader, IGameInput input, GameWindow window, GameInstall game) =>
        Registrations(reader, input, window, game).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    /// <summary>What <see cref="For"/> builds the provider of.</summary>
    public static IServiceCollection Registrations(GameReader reader, IGameInput input, GameWindow window, GameInstall game) =>
        AddRoles(new ServiceCollection()
            .AddSingleton(game.Data)
            .AddSingleton(game.Maps)
            .AddSingleton(reader)
            .AddSingleton(input)
            .AddSingleton<TaskScheduler>(new InFront())
            .AddSingleton(window))
            .AddWindowsGameInput(hook: null, memory: null);

    /// <summary>What spends the points of her character (stage 69, step 17: the library's PointSpender).</summary>
    public PointSpender Points => Get<PointSpender>();

    /// <summary>The registrations as <see cref="At"/> makes them, with the replayed reads.</summary>
    public static IServiceCollection RegistrationsAt(Moment moment)
    {
        var game = GoldenGame.Install ?? throw new InvalidOperationException("The game is not installed.");
        return Registrations(new GameReader(new GameProcess(new NoMemory()), game.Data, default(GameOffsets)) { Source = new ReplaySource(moment) },
            new RecordingGameInput(), _window.Value, game);
    }

    /// <summary>The hidden window's client area, as the aim reads it.</summary>
    public static (int Left, int Top, int Width, int Height) WindowArea() => _window.Value.ClientArea();

    // What the bot works out beside her play is worked out where it is asked: a golden answer does not hang on a thread.
    private sealed class InFront : TaskScheduler
    {
        protected override void QueueTask(Task task) => TryExecuteTask(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => !taskWasPreviouslyQueued && TryExecuteTask(task);

        protected override IEnumerable<Task>? GetScheduledTasks() => null;
    }

    private static GameWindow HiddenWindow()
    {
        // A borderless window that is never shown: its client area is 1280 by 720 (where the bot aims, how wide the
        // bottom panel is), whatever the screen. On a thread of its own that lasts as long as the tests: Windows destroys a
        // window with the thread that made it, and a pool thread ends.
        var made = new TaskCompletionSource<nint>();
        var thread = new Thread(() =>
        {
            var window = new NativeWindow();
            window.CreateHandle(new CreateParams { Style = unchecked((int)0x80000000), Width = 1280, Height = 720, Caption = "golden" });
            made.SetResult(window.Handle);
            Application.Run();
            GC.KeepAlive(window);
        }) { IsBackground = true, Name = "The golden tests' window" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return GameWindow.FromHandle(made.Task.GetAwaiter().GetResult(), new GameClock(TimeProvider.System));
    }

    // A process with nothing in it: the reader answers from its source and reads none of it.
    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X} in a replay.");

        public void Dispose()
        {
        }
    }
}
