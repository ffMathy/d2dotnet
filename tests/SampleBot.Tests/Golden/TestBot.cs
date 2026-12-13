using System.Reflection;
using System.Windows.Forms;
using D2Dotnet;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// The reads of a <see cref="GameReader"/> answered from a recorded <see cref="Moment"/> (stage 3 of
/// docs/architecture.md): what the bot would have read then. <see cref="Menus"/>, <see cref="Quests"/> and
/// <see cref="Player"/> can be put in its place, for a test that asks what the decision would be with them so.
/// </summary>
internal sealed class ReplaySource(Moment moment) : IGameReadSource
{
    /// <summary>The moment answered from.</summary>
    public Moment Moment { get; set; } = moment;

    /// <summary>The open panels in place of the moment's, or null.</summary>
    public OpenMenus? Menus { get; set; }

    /// <summary>The quest statuses in place of the moment's, or null.</summary>
    public IReadOnlyDictionary<QuestId, QuestStatus>? Quests { get; set; }

    /// <summary>The main player in place of the moment's, or null.</summary>
    public MainPlayer? Player { get; set; }

    /// <summary>The inventory in place of the moment's, or null.</summary>
    public Inventory? Inventory { get; set; }

    /// <summary>Where she is (seed, difficulty, area) in place of the moment's, or null.</summary>
    public MapContext? Map { get; set; }

    /// <summary>The players (her corpse among them) in place of the moment's, or null.</summary>
    public IReadOnlyList<PlayerUnit>? Players { get; set; }

    /// <summary>The monsters in place of the moment's, or null.</summary>
    public IReadOnlyList<Monster>? Monsters { get; set; }

    /// <summary>How many times each part was read.</summary>
    public Dictionary<string, int> Reads { get; } = new(StringComparer.Ordinal);

    public T Read<T>(string read)
    {
        Reads[read] = Reads.GetValueOrDefault(read) + 1;
        var s = Moment.Snapshot;
        object? value = read switch
        {
            "Snapshot" => s with
            {
                Player = Player ?? s.Player, Menus = Menus ?? s.Menus, Quests = Quests ?? s.Quests, Inventory = Inventory ?? s.Inventory,
                Monsters = Monsters ?? s.Monsters, Map = Map ?? s.Map,
            },
            "MainPlayer" => Player ?? s.Player,
            "Players" => Players ?? s.Players,
            "Monsters" => Monsters ?? s.Monsters,
            "Corpses" => s.Corpses,
            "Objects" => s.Objects,
            "Inventory" => Inventory ?? s.Inventory,
            "Party" => s.Party,
            "Hover" => s.Hover,
            "Menus" => Menus ?? s.Menus,
            "Widgets" => s.Widgets,
            "Quests" => Quests ?? s.Quests,
            "KeyBindings" => s.KeyBindings,
            "Map" => Map ?? s.Map,
            "Missiles" => Moment.Missiles,
            "Warps" => Moment.Warps,
            "RoomCollisions" => Moment.RoomCollisions,
            "LevelRooms" => Moment.LevelRooms,
            "IsInGame" or "PlayerInWorld" => (Player ?? s.Player) is not null,
            "IsOnline" => s.IsOnline,
            "LegacyGraphics" => s.LegacyGraphics,
            "TerrorZones" => s.TerrorZones,
            "OnlineGame" => s.Game,
            _ => throw new InvalidOperationException($"A read of {read}, which the recorded moments do not hold."),
        };
        return (T)value!;
    }
}

/// <summary>The input a test-only <see cref="Bot"/> sends: kept in order, sent nowhere; a test can act on each.</summary>
internal sealed class RecordingGameInput : IGameInput
{
    private (int X, int Y) _aim;

    /// <summary>The inputs sent, as a recording holds them.</summary>
    public List<RecordedInput> Sent { get; } = [];

    /// <summary>Called after each input is kept (a test's stand-in for the game's answer to it).</summary>
    public Action<RecordedInput>? OnSent { get; set; }

    private void Send(RecordedInput input)
    {
        Sent.Add(input);
        OnSent?.Invoke(input);
    }

    public void AimAt((int X, int Y) screen) => _aim = screen;

    public void LeftClick() => Send(new RecordedInput(nameof(LeftClick), _aim));

    public void RightClick() => Send(new RecordedInput(nameof(RightClick), _aim));

    public void ShiftLeftClick() => Send(new RecordedInput(nameof(ShiftLeftClick), _aim));

    public void RightClickStandingStill() => Send(new RecordedInput(nameof(RightClickStandingStill), _aim));

    public void PressKey(int virtualKey) => Send(new RecordedInput(nameof(PressKey), _aim, virtualKey));

    public void ShiftPressKey(int virtualKey) => Send(new RecordedInput(nameof(ShiftPressKey), _aim, virtualKey));

    public void TypeText(string text) => Send(new RecordedInput(nameof(TypeText), Text: text));

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        Send(new RecordedInput(nameof(Peek), screen));
        return read();
    }
}

/// <summary>
/// A <see cref="Bot"/> for the golden tests: its reader answers from a <see cref="ReplaySource"/> (no game process is
/// read), its input is a <see cref="RecordingGameInput"/>, its window a hidden 1280 by 720 one, and the game data and
/// maps are the installed game's (<see cref="GoldenGame"/>).
/// </summary>
internal sealed class TestBot
{
    private static readonly Lazy<GameWindow> _window = new(HiddenWindow);
    private static readonly Dictionary<(uint Seed, Difficulty Difficulty, ActId Act), GeneratedAct> Acts = [];

    private TestBot(Bot bot, ReplaySource source, RecordingGameInput input, IServiceProvider services) =>
        (Bot, Source, Input, Services) = (bot, source, input, services);

    public Bot Bot { get; }

    /// <summary>The bot's provider (stage 69: the library's roles registered by AddD2Automation are resolved from it).</summary>
    public IServiceProvider Services { get; }

    public ReplaySource Source { get; }

    public RecordingGameInput Input { get; }

    /// <summary>A bot at <paramref name="moment"/>; its act's map generated once for every test bot (as a bot does once a game).</summary>
    public static TestBot At(Moment moment)
    {
        var game = GoldenGame.Install ?? throw new InvalidOperationException("The game is not installed.");
        var source = new ReplaySource(moment);
        var reader = new GameReader(new GameProcess(new NoMemory()), game.Data, default(GameOffsets)) { Source = source };
        var input = new RecordingGameInput();
        // (Stage 69: the bot over a provider of its own, as the GoalHost's; the act generated anew is handled as there.)
        // (Stage 69, step 2: where she stands, for the screen search and the aim the provider registers, read through the bot.)
        Bot? made = null;
        var services = GoldenServices.For(reader, input, _window.Value, game, () => made!.Player().Position);
        var bot = made = new Bot(reader, game.Data, _window.Value, input, services: services);
        services.GetRequiredService<ActMapCache>().Generated += bot.ActGenerated;
        if (moment.Snapshot.Map is { } map && game.Data.Levels.Find(map.Area)?.Act is { } act)
        {
            lock (Acts)
            {
                if (!Acts.TryGetValue((map.Seed, map.Difficulty, act), out var generated))
                    Acts[(map.Seed, map.Difficulty, act)] = generated = game.Maps.Generate(map.Seed, map.Difficulty, act);
                bot.ActMap.Use(generated);
            }

            // (What the Act getter sets when it generates the act.)
            bot.Items.Difficulty = map.Difficulty;
            bot.Items.IsRunewordBase ??= item => bot.Runewords.IsWorthyBase(item);
        }

        return new TestBot(bot, source, input, services);
    }

    /// <summary>What spends the points of <paramref name="bot"/>'s character (stage 69, step 17: the library's PointSpender).</summary>
    public static D2Dotnet.Automation.Build.PointSpender Points(Bot bot) => bot.PointsOn(bot.Ui);

    /// <summary>A private field of the bot (or any object), by name.</summary>
    public static FieldInfo Field(object of, string name) =>
        of.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new MissingFieldException(of.GetType().Name, name);

    /// <summary>The value of a private or internal static field of <paramref name="type"/>, by name.</summary>
    public static T Field<T>(Type type, string name) =>
        (T)(type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(type.Name, name)).GetValue(null)!;

    /// <summary>Calls a private or internal member of <paramref name="of"/> (a type for a static one) by name.</summary>
    public static T Call<T>(object of, string name, params object?[] args)
    {
        var type = of as Type ?? of.GetType();
        var flags = BindingFlags.NonPublic | BindingFlags.Public | (of is Type ? BindingFlags.Static : BindingFlags.Instance);
        var method = type.GetMethods(flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length);
        try
        {
            return (T)method.Invoke(of is Type ? null : of, args)!;
        }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }

    /// <summary>The hidden window's client area, as the bot reads it.</summary>
    public static (int Left, int Top, int Width, int Height) WindowArea() => _window.Value.ClientArea();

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
        return GameWindow.FromHandle(made.Task.GetAwaiter().GetResult(), BotClock.Clock);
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
