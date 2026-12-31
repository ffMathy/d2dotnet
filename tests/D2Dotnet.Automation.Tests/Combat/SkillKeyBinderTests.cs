using System.Collections.Frozen;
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

    // Nine skills of the wind Druid's on the game's eight keys: the wolves share one, and no attack, buff or spirit gives theirs up.
    [Fact]
    public async Task A_wolf_without_a_key_is_lent_the_other_wolves_and_gives_it_back()
    {
        SkillId[] cast = [SkillId.TomeOfTownPortal, SkillId.Tornado, SkillId.ArcticBlast, SkillId.CycloneArmor, SkillId.Hurricane, SkillId.OakSage, SkillId.SummonGrizzly, SkillId.SummonDireWolf,
            SkillId.SummonSpiritWolf];
        var player = new MainPlayer { Class = CharacterClass.Druid, Skills = cast.ToDictionary(s => s, s => new SkillPoints((ushort)(s == SkillId.Tornado ? 20 : 1), 0, 0)).ToFrozenDictionary() };
        var game = new EightKeys(cast[..8]);
        var reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = game };
        var binder = new SkillKeyBinder(game, new KeyBindingsCache(reader), () => Profiles.WindDruid, () => new Standing());

        Assert.Equal(SkillId.SummonDireWolf, binder.LenderFor(player, SkillId.SummonSpiritWolf));
        Assert.True(await binder.LendAsync(player, SkillId.SummonSpiritWolf));
        Assert.Equal([.. cast[..7], SkillId.SummonSpiritWolf], game.OnKeys);
        Assert.True(await binder.LendAsync(player, SkillId.SummonDireWolf));
        Assert.Equal(cast[..8], game.OnKeys);

        // One the character has no point in, or that the build does not cast, is lent none; nor is any in a build with nothing that waits.
        Assert.Null(binder.LenderFor(player, SkillId.Firestorm));
        // (Unsummon is everyone's, without a point in it.)
        Assert.Null(binder.LenderFor(player, SkillId.Unsummon));
        Assert.Equal(SkillId.SummonDireWolf, binder.LenderFor(player with { Skills = player.Skills.Append(new(SkillId.Unsummon, new SkillPoints(0, 0, 0))).ToFrozenDictionary() }, SkillId.Unsummon));
        Assert.Null(binder.LenderFor(player with { Skills = player.Skills.Where(s => s.Key != SkillId.SummonSpiritWolf).ToFrozenDictionary() }, SkillId.SummonSpiritWolf));
        Assert.Null(Make().Binder.LenderFor(player, SkillId.SummonSpiritWolf));
    }

    // Nine skills of the trap Assassin's: the trap by the dead has its key, the throw out of the way borrows it and gives it back. (Run4446-4453, 29 December 2026.)
    [Fact]
    public async Task The_trap_by_the_dead_keeps_its_key_and_lends_it_for_a_throw_out_of_the_way()
    {
        SkillId[] cast = [SkillId.TomeOfTownPortal, SkillId.LightningSentry, SkillId.ChargedBoltSentry, SkillId.FireBlast, SkillId.Fade, SkillId.MindBlast, SkillId.CloakOfShadows,
            SkillId.DeathSentry, SkillId.PsychicHammer];
        var player = new MainPlayer { Class = CharacterClass.Assassin, Skills = cast.ToDictionary(s => s, s => new SkillPoints((ushort)(s == SkillId.LightningSentry ? 20 : 8), 0, 0)).ToFrozenDictionary() };
        Assert.Equal(cast, SkillTableAttack.SkillsToBind(Profiles.Trapsin, [], player).Where(player.Skills.ContainsKey).OrderBy(s => Array.IndexOf(cast, s)));
        Assert.Equal(SkillId.PsychicHammer, SkillTableAttack.SkillsToBind(Profiles.Trapsin, [], player).Last(player.Skills.ContainsKey));
        var game = new EightKeys(cast[..8]);
        var reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = game };
        var binder = new SkillKeyBinder(game, new KeyBindingsCache(reader), () => Profiles.Trapsin, () => new Standing());

        Assert.Equal(SkillId.DeathSentry, binder.LenderFor(player, SkillId.PsychicHammer));
        Assert.True(await binder.LendAsync(player, SkillId.PsychicHammer));
        Assert.True(await binder.LendAsync(player, SkillId.DeathSentry));
        Assert.Equal(cast[..8], game.OnKeys);
        Assert.Null(binder.LenderFor(player, SkillId.WakeOfFire));
    }

    // (A shadow, called once in a while, borrows the same key; one the character has a better for wants none.)
    [Fact]
    public async Task A_shadow_borrows_the_key_of_the_trap_by_the_dead_and_the_better_of_two_shadows_alone_wants_one()
    {
        SkillId[] cast = [SkillId.TomeOfTownPortal, SkillId.LightningSentry, SkillId.ChargedBoltSentry, SkillId.FireBlast, SkillId.Fade, SkillId.MindBlast, SkillId.CloakOfShadows,
            SkillId.DeathSentry, SkillId.PsychicHammer, SkillId.ShadowWarrior];
        var player = new MainPlayer { Class = CharacterClass.Assassin, Skills = cast.ToDictionary(s => s, s => new SkillPoints((ushort)(s == SkillId.LightningSentry ? 20 : 8), 0, 0)).ToFrozenDictionary() };
        Assert.Equal(cast, SkillTableAttack.SkillsToBind(Profiles.Trapsin, [], player).Where(player.Skills.ContainsKey).OrderBy(s => Array.IndexOf(cast, s)));
        Assert.Equal([SkillId.DeathSentry, SkillId.PsychicHammer, SkillId.ShadowWarrior], SkillTableAttack.SkillsToBind(Profiles.Trapsin, [], player).Where(player.Skills.ContainsKey).TakeLast(3));
        var game = new EightKeys(cast[..8]);
        var reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = game };
        var binder = new SkillKeyBinder(game, new KeyBindingsCache(reader), () => Profiles.Trapsin, () => new Standing());

        Assert.Equal(SkillId.DeathSentry, binder.LenderFor(player, SkillId.ShadowWarrior));
        Assert.True(await binder.LendAsync(player, SkillId.ShadowWarrior));
        Assert.True(await binder.LendAsync(player, SkillId.DeathSentry));
        Assert.Equal(cast[..8], game.OnKeys);

        var master = player with { Skills = player.Skills.Append(new(SkillId.ShadowMaster, new SkillPoints(1, 0, 0))).ToFrozenDictionary() };
        Assert.Contains(SkillId.ShadowMaster, SkillTableAttack.SkillsToBind(Profiles.Trapsin, [], master));
        Assert.DoesNotContain(SkillId.ShadowWarrior, SkillTableAttack.SkillsToBind(Profiles.Trapsin, [], master));
    }

    // (The River of Flame run at 85 % of a run's speed under Fade, Burst of Speed learned and never cast; run4474 00:08:51-00:12:04, 30 December 2026.)
    [Fact]
    public async Task For_a_run_burst_of_speed_stands_in_for_fade_on_its_key_and_fade_comes_back_after()
    {
        SkillId[] cast = [SkillId.TomeOfTownPortal, SkillId.LightningSentry, SkillId.ChargedBoltSentry, SkillId.FireBlast, SkillId.Fade, SkillId.MindBlast, SkillId.CloakOfShadows,
            SkillId.DeathSentry, SkillId.PsychicHammer, SkillId.BurstOfSpeed];
        var player = new MainPlayer { Class = CharacterClass.Assassin, Area = AreaId.RiverOfFlame, States = [StateId.Fade], Stats = new StatList([new Stat(StatId.Level, 75)]), Skills = cast.ToDictionary(s => s, s => new SkillPoints((ushort)(s == SkillId.LightningSentry ? 20 : 8), 0, 0)).ToFrozenDictionary() };
        Assert.Equal(SkillId.BurstOfSpeed, SkillTableAttack.SkillsToBind(Profiles.Trapsin, [], player).Last(player.Skills.ContainsKey));
        IEnumerable<SkillId> Due(MainPlayer now, bool running) => ProfileBuffs.Due(Profiles.Trapsin, now, _ => true, _ => false, running: running).Select(b => b.Skill);
        Assert.Empty(Due(player, false));
        Assert.Equal([SkillId.BurstOfSpeed], Due(player, true));
        var fast = player with { States = [StateId.Quickness] };
        Assert.Empty(Due(fast, true));
        Assert.Equal([SkillId.Fade], Due(fast, false));

        var game = new EightKeys(cast[..8]);
        var reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = game };
        var binder = new SkillKeyBinder(game, new KeyBindingsCache(reader), () => Profiles.Trapsin, () => new Standing());
        Assert.Equal(SkillId.Fade, binder.LenderFor(player, SkillId.BurstOfSpeed));
        Assert.True(await binder.LendAsync(player, SkillId.BurstOfSpeed));
        Assert.DoesNotContain(SkillId.Fade, game.OnKeys);
        Assert.Equal(SkillId.BurstOfSpeed, binder.LenderFor(player, SkillId.Fade));
        Assert.True(await binder.LendAsync(player, SkillId.Fade));
        Assert.Equal(cast[..8], game.OnKeys);
    }

    /// <summary>A game with eight skill keys, and the hotkeys' own rule: one earlier in the list without a key takes that of the last later one that has one.</summary>
    private sealed class EightKeys(IEnumerable<SkillId> bound) : ISkillHotkeys, IGameReadSource
    {
        public List<SkillId> OnKeys { get; } = [.. bound];

        public Task<int> EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default)
        {
            var list = skills.ToList();
            foreach (var skill in list.Where(s => !OnKeys.Contains(s)).ToList())
            {
                if (list.Skip(list.IndexOf(skill) + 1).LastOrDefault(OnKeys.Contains) is var later && OnKeys.Contains(later))
                    OnKeys[OnKeys.IndexOf(later)] = skill;
            }

            return Task.FromResult(1);
        }

        public T Read<T>(string read) => read == "KeyBindings"
            ? (T)(object)new KeyBindings { Skills = [.. OnKeys.Select((s, i) => new SkillBinding(s, new KeyBinding(new Key((byte)(0x70 + i), 0), default))),
                .. Enumerable.Repeat(new SkillBinding(SkillId.None, default), KeyBindings.SkillSlots - OnKeys.Count)] }
            : throw new InvalidOperationException(read);
    }

    private sealed class Standing : IMovement
    {
        public IReadOnlyList<SkillId> RequiredSkills => [];

        public bool Can(MobilityKind kind) => false;

        public bool Can(MobilityKind kind, MoveContext context) => false;

        public bool Has(MobilityKind kind) => false;

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) => Task.FromResult<MobilityKind?>(null);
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
