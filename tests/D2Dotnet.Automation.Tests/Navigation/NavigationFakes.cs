using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>
/// The game as the doors, warps, seams and waits of stage 31 read it: her (the movement fake's, or set here), the
/// objects, monsters and warps in sight, and the menus (the loading screen). <see cref="OnRead"/> runs before each read.
/// </summary>
internal sealed class NavWorld : IGameReadSource
{
    private readonly Func<MainPlayer?> _player;

    public NavWorld(MovementTests.Legacy movement) => _player = movement.Player;

    public NavWorld(Func<MainPlayer?> player) => _player = player;

    public List<GameObject> Objects { get; } = [];

    public List<Monster> Monsters { get; } = [];

    public List<LevelWarp> Warps { get; } = [];

    public OpenMenus Menus { get; set; }

    /// <summary>The game's map context (seed, difficulty, area); null by default (stage 32's waypoint record).</summary>
    public MapContext? Map { get; set; }

    public Action<string>? OnRead { get; set; }

    public GameReader Reader => new(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

    public T Read<T>(string read)
    {
        OnRead?.Invoke(read);
        return (T)(read switch
        {
            "MainPlayer" => _player(),
            "Hover" => null,
            "Menus" => Menus,
            "Objects" => (object)Objects.ToList(),
            "Monsters" => Monsters.ToList(),
            "Warps" => Warps.ToList(),
            "Map" => Map,
            "IsInGame" or "PlayerInWorld" => true,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;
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

/// <summary>What the doors, warps, seams and exploring borrow from the bot, recorded.</summary>
internal sealed class FakeNavigation : ILegacyNavigation
{
    public List<string> Calls { get; } = [];

    /// <summary>What a click on an object does; true (clicked, and what was waited for came) by default.</summary>
    public Func<ObjectId, UnitId?, bool> OnUseObject { get; set; } = (_, _) => true;

    public GeneratedAct Act { get; set; } = new();

    public bool Retreating { get; set; }

    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(UseObject(objectClass, until, only));
    }

    public bool UseObject(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null)
    {
        Calls.Add($"use {objectClass}{(only is { } id ? $" {id.Value}" : "")}");
        return OnUseObject(objectClass, only);
    }

    /// <summary>What a click on a unit does; true (it was under the cursor) by default (stage 33's interaction tests).</summary>
    public Func<UnitId, bool> OnClick { get; set; } = _ => true;

    public Task<bool> ClickUnitAsync(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback, CancellationToken cancellationToken = default) => Task.FromResult(ClickUnit(key, type, id, position, dataPoint, fallback));

    public bool ClickUnit(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback)
    {
        Calls.Add($"click {key} {id.Value} at {position.X},{position.Y}");
        return OnClick(id);
    }

    public Task InteractAsync(UnitType type, UnitId id, Point position, (int X, int Y) aim, CancellationToken cancellationToken = default)
    {
        Interact(type, id, position, aim);
        return Task.CompletedTask;
    }

    public void Interact(UnitType type, UnitId id, Point position, (int X, int Y) aim) => Calls.Add($"interact {id.Value} aim {aim.X},{aim.Y}");

    public Task ClearAroundAsync(CancellationToken cancellationToken = default)
    {
        ClearAround();
        return Task.CompletedTask;
    }

    public void ClearAround() => Calls.Add("clear around");

    public Task CloseDialogAsync(CancellationToken cancellationToken = default)
    {
        CloseDialog();
        return Task.CompletedTask;
    }

    public void CloseDialog() => Calls.Add("close dialog");

    public void Failure(string message) => Calls.Add($"failure: {message}");

    public void CheckMercenaryKind() => Calls.Add("mercenary kind");

    public void RepairTripIfDue() => Calls.Add("repairs?");
}
