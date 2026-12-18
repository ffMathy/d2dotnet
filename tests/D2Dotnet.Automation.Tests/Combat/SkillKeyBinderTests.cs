using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// Stage 69 of the architecture's migration (step 2): the SampleBot's BindSkillKeysAsync, SkillKeyFailedAsync and its
/// SkillKeysOnEntry handler are the library's <see cref="SkillKeyBinder"/>. A key that did not select its skill binds the
/// keys anew at most every 10 s, with the same line; each game entered binds them (order 100).
/// </summary>
public sealed class SkillKeyBinderTests
{
    [Fact]
    public async Task A_failed_key_binds_anew_at_most_every_10_seconds()
    {
        var (binder, hotkeys, time, logger) = Make();

        await binder.KeyFailedAsync(SkillId.Teleport);
        Assert.Equal(1, hotkeys.Calls);
        Assert.Equal(["Teleport's key did not select it: the game's hotkeys read again, 2 skills bound anew."], logger.Lines);

        // Within 10 s of the last check: nothing read or bound again, nothing logged.
        time.Advance(TimeSpan.FromSeconds(9.9));
        await binder.KeyFailedAsync(SkillId.FireBall);
        Assert.Equal(1, hotkeys.Calls);
        Assert.Single(logger.Lines);

        // 10 s on: bound anew.
        time.Advance(TimeSpan.FromSeconds(0.1));
        await binder.KeyFailedAsync(SkillId.FireBall);
        Assert.Equal(2, hotkeys.Calls);
        Assert.Equal("FireBall's key did not select it: the game's hotkeys read again, 2 skills bound anew.", logger.Lines[^1]);
    }

    [Fact]
    public async Task The_skills_bound_are_the_profiles_and_the_movements_and_each_game_entered_binds_them()
    {
        var (binder, hotkeys, _, logger) = Make();
        Assert.Equal(100, binder.Order);

        await binder.AfterEnteringAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal));
        await binder.BeforeLeavingAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal));
        Assert.Equal(1, hotkeys.Calls);
        Assert.Empty(logger.Lines);
        var profile = CharacterProfileProvider.Default.For(CharacterClass.Sorceress);
        Assert.Equal(SkillTableAttack.SkillsToBind(profile, [SkillId.Teleport]), hotkeys.Last);

        // A bind on entry does not hold back a failed key's (the throttle is the failed keys' own).
        await binder.KeyFailedAsync(SkillId.Teleport);
        Assert.Equal(2, hotkeys.Calls);
    }

    private static (SkillKeyBinder Binder, CountingHotkeys Hotkeys, FakeTimeProvider Time, ListLogger<SkillKeyBinder> Logger) Make()
    {
        var hotkeys = new CountingHotkeys();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
        var logger = new ListLogger<SkillKeyBinder>();
        var keys = new KeyBindingsCache(new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)));
        var profile = CharacterProfileProvider.Default.For(CharacterClass.Sorceress);
        var binder = new SkillKeyBinder(hotkeys, keys, () => profile, () => new Teleporting(), time, logger);
        return (binder, hotkeys, time, logger);
    }

    private sealed class CountingHotkeys : ISkillHotkeys
    {
        public int Calls { get; private set; }

        public IReadOnlyList<SkillId> Last { get; private set; } = [];

        public Task<int> EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default)
        {
            Calls++;
            Last = [.. skills];
            return Task.FromResult(2);
        }
    }

    private sealed class Teleporting : IMovement
    {
        public IReadOnlyList<SkillId> RequiredSkills => [SkillId.Teleport];

        public bool Can(MobilityKind kind) => true;

        public bool Can(MobilityKind kind, MoveContext context) => true;

        public bool Has(MobilityKind kind) => true;

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult<MobilityKind?>(MobilityKind.Walk);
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
