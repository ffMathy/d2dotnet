using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Combat;

// Stage 69 of the architecture's migration (step 6): the ILegacyAttack seam's fakes (AttackSeam, Aims, NoAim) became fakes of what
// it forwarded to: the aim (IScreenAim), the hover held (IUnitTargeter.Hold), and the real SkillKeyBinder and SkillMana
// over nothing (a key that failed is seen as a bind and its line; no skill has a known cost without the game's data).
// Linked into D2Dotnet.Automation.Windows.Tests (Shared/AttackFakes.cs).

/// <summary>An aim that notes where it aimed and answers the point itself; every monster at <see cref="Height"/>.</summary>
internal sealed class FakeAim : IScreenAim
{
    public List<(Point Player, Point Target)> Aimed { get; } = [];

    public int Height { get; init; } = 55;

    public (int X, int Y) Aim(Point player, Point target, int aimHeight)
    {
        Aimed.Add((player, target));
        return (target.X, target.Y);
    }

    public (int X, int Y) ToScreen(Point player, Point target, int aimHeight = 0) => (target.X, target.Y);

    public int AimHeightFor(Monster monster) => Height;
}

/// <summary>A targeter that notes the units held; its clicks always go.</summary>
internal sealed class FakeTargeter : IUnitTargeter
{
    public List<UnitId> Held { get; } = [];

    public Task<bool> InteractAsync(UnitRef unit, MouseButton button = MouseButton.Left, (int X, int Y)? aim = null,
        CancellationToken cancellationToken = default) => Task.FromResult(true);

    public IDisposable Hold(UnitRef unit)
    {
        Held.Add(unit.Id);
        return new Released();
    }

    private sealed class Released : IDisposable
    {
        public void Dispose()
        {
        }
    }
}

/// <summary>The hotkeys a failed key binds anew, counted, and the binder's lines.</summary>
internal sealed class KeyFailures : ISkillHotkeys, ILogger<SkillKeyBinder>
{
    public int Binds { get; private set; }

    public List<string> Lines { get; } = [];

    public Task<int> EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default)
    {
        Binds++;
        return Task.FromResult(0);
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Add(formatter(state, exception));
}

/// <summary>The real key binder and mana rules over no game: what the attack's roles take since step 6.</summary>
internal static class AttackRoles
{
    /// <summary>The key binder over <paramref name="failures"/> (the Sorceress's skills, no movement skill).</summary>
    public static SkillKeyBinder Keys(KeyFailures? failures = null)
    {
        failures ??= new KeyFailures();
        var keys = new KeyBindingsCache(new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)));
        var profile = CharacterProfileProvider.Default.For(CharacterClass.Sorceress);
        return new SkillKeyBinder(failures, keys, () => profile, () => new Standing(), TimeProvider.System, failures);
    }

    /// <summary>
    /// The mana rules over <paramref name="data"/> (none: a game whose skills table is empty, so no skill has a known cost,
    /// each costs 0, and the character can cast every skill the character has, as the ILegacyFight fakes' CanCast had it before stage 69's step 10).
    /// </summary>
    public static SkillMana Mana(GameDatabase? data = null) =>
        new(data ?? new GameDatabase(new NoSkillCosts()), () => [], player => CharacterProfileProvider.Default.For(player.Class));

    private sealed class Standing : IMovement
    {
        public IReadOnlyList<SkillId> RequiredSkills => [];

        public bool Can(MobilityKind kind) => false;

        public bool Can(MobilityKind kind, MoveContext context) => false;

        public bool Has(MobilityKind kind) => false;

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult<MobilityKind?>(null);
    }

    // (A skills table with its columns and no row: every skill unknown, so free.)
    private sealed class NoSkillCosts : IGameFileProvider
    {
        private static bool IsSkills(string path) => path.Replace('\\', '/').EndsWith("excel/skills.txt", StringComparison.OrdinalIgnoreCase);

        public bool Exists(string path) => IsSkills(path);

        public byte[]? ReadFile(string path) => IsSkills(path) ? "*Id\tskill\r\n"u8.ToArray() : null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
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
