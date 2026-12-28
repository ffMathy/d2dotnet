using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>
/// The game as the doors, warps, seams and waits of stage 31 read it: them (the movement fake's, or set here), the
/// objects, monsters and warps in sight, and the menus (the loading screen). <see cref="OnRead"/> runs before each read.
/// </summary>
internal sealed class NavWorld : IGameReadSource
{
    private readonly Func<MainPlayer?> _player;

    public NavWorld(MoveWorld movement) => _player = movement.Player;

    public NavWorld(Func<MainPlayer?> player) => _player = player;

    public List<GameObject> Objects { get; } = [];

    public List<Monster> Monsters { get; } = [];

    public List<LevelWarp> Warps { get; } = [];

    public OpenMenus Menus { get; set; }

    public Inventory Inventory { get; set; } = new();

    /// <summary>The game's map context (seed, difficulty, area); null by default (stage 32's waypoint record).</summary>
    public MapContext? Map { get; set; }

    /// <summary>The save the game holds ready; null by default.</summary>
    public CharacterSave? Save { get; set; }

    public Action<string>? OnRead { get; set; }

    public GameReader Reader => new(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

    public T Read<T>(string read)
    {
        OnRead?.Invoke(read);
        return (T)(read switch
        {
            "Save" => Save,
            "MainPlayer" => _player(),
            "Hover" => null,
            "Menus" => Menus,
            "Inventory" => Inventory,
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

/// <summary>
/// What the doors, warps, seams and exploring ask of the other roles, recorded. Stage 69 of the architecture's migration (step 12):
/// the ILegacyNavigation seam is retired, and this fake of it became fakes of the roles they take instead: the act's map
/// (<see cref="IActMap"/>), the retreat (<see cref="IWalkState"/>), the object click (<see cref="IObjectUse"/>), the click
/// on a unit (<see cref="IUnitClicks"/>), the dialog closed (<see cref="INpcDialogOpener"/>), the mercenary's kind
/// (<see cref="IMercenaryKindCheck"/>) and the failure (a real <see cref="ProofTrail"/> over this as its pictures, so a
/// failure is noted as "failure: ..." as the seam's fake had it). Each call is noted in <see cref="Calls"/> as before.
/// </summary>
internal sealed class FakeNavigation : IActMap, IWalkState, IObjectUse, IUnitClicks, INpcDialogOpener, IMercenaryKindCheck, IScreenshots
{
    public FakeNavigation()
    {
        var events = new AutomationEventBus();
        Proof = new ProofTrail(this, events, new AreaArrivalGuard(events));
        // (Stage 69, step 13: the moments the trail is asked to picture, as the interaction's seam's fake noted its Proof.)
        events.Subscribe<KeyMoment>(e => Moments.Add(e.Moment));
    }

    /// <summary>The moments pictured for the trail (the ProofTrail's Proof), in order.</summary>
    public List<string> Moments { get; } = [];

    public List<string> Calls { get; } = [];

    /// <summary>The failures, pictured: each noted as "failure: ...".</summary>
    public ProofTrail Proof { get; }

    /// <summary>This, taken late as the roles take the object click.</summary>
    public Lazy<IObjectUse> Objects => new(this);

    /// <summary>This, taken late as the waypoints take the dialog's close.</summary>
    public Lazy<INpcDialogOpener> Dialogs => new(this);

    /// <summary>What a click on an object does; true (clicked, and what was waited for came) by default.</summary>
    public Func<ObjectId, UnitId?, bool> OnUseObject { get; set; } = (_, _) => true;

    // ---- IActMap ----

    public GeneratedAct Act { get; set; } = new();

    public GeneratedAct? KnownAct => Act;

    // ---- IWalkState ----

    public bool Retreating { get; set; }

    public bool Travelling => false;

    public (Point Target, IReadOnlyList<Point>? Path)? CurrentWalk => null;

    // ---- IObjectUse ----

    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(UseObject(objectClass, until, only));
    }

    public bool UseObject(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null)
    {
        Calls.Add($"use {objectClass}{(only is { } id ? $" {id.Value}" : "")}");
        return OnUseObject(objectClass, only);
    }

    // ---- IUnitClicks ----

    /// <summary>What a click on a unit does; true (it was under the cursor) by default (stage 33's interaction tests).</summary>
    public Func<UnitId, bool> OnClick { get; set; } = _ => true;

    public Task<bool> ClickAsync(UnitRef unit, bool onScreen = false, CancellationToken cancellationToken = default) =>
        Task.FromResult(ClickUnit(unit.Kind, unit.Type, unit.Id, unit.Position, unit.ClickPoint, unit.SearchFrom));

    public bool ClickUnit(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback)
    {
        Calls.Add($"click {key} {id.Value} at {position.X},{position.Y}");
        return OnClick(id);
    }

    public Task InteractAsync(UnitRef unit, bool right = false, (int X, int Y)? aim = null, CancellationToken cancellationToken = default)
    {
        Interact(unit.Type, unit.Id, unit.Position, aim ?? default);
        return Task.CompletedTask;
    }

    public void Interact(UnitType type, UnitId id, Point position, (int X, int Y) aim) => Calls.Add($"interact {id.Value} aim {aim.X},{aim.Y}");

    // ---- INpcDialogOpener ----

    public Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default)
    {
        Calls.Add($"open dialog {npc}");
        return Task.FromResult(true);
    }

    public Task CloseDialogAsync(CancellationToken cancellationToken = default)
    {
        CloseDialog();
        return Task.CompletedTask;
    }

    public void CloseDialog() => Calls.Add("close dialog");

    // ---- IMercenaryKindCheck ----

    public void CheckMercenaryKind() => Calls.Add("mercenary kind");

    // ---- IScreenshots (the ProofTrail's failures) ----

    public string Folder => "";

    public string? Screenshot(string reason)
    {
        Calls.Add($"failure: {reason}");
        return null;
    }

    // (A picture in the screenshots' own folder is one asked for on the flow: ScreenshotLater.)
    public string? Save(string folder, string prefix, string reason, bool log) => folder == Folder ? Screenshot(reason) : null;

    public void KeepWithinBudget()
    {
    }

    public void Flush()
    {
    }
}
