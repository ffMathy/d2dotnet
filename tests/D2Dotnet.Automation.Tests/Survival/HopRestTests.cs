using System.Collections.Frozen;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>
/// The rest before a hop, waited out on a fake clock: what ends it, what the walk is told (true: look round again before
/// the hop), and that what cannot fill up is not waited for before every hop.
/// </summary>
public sealed class HopRestTests
{
    private readonly FakeGame _game = new();
    private readonly FakeClock _clock = new();
    private readonly IHopRest _rest;

    private readonly NotedRefill _belt = new();

    public HopRestTests()
    {
        Character(life: 50, mana: 100);
        var provider = TestHost.Over(_game, s => s.AddSingleton<IGameClock>(_clock).AddSingleton<IActMap>(new NightmareAct()).AddSingleton<IFieldUpkeep>(new NoUpkeep()).AddSingleton<IBeltRefill>(_belt)
            .AddSingleton(FakeGame.NoCombatQueries(_game.Reader)).AddSingleton(new Movement.MoveWorld().ManaRule)
            // (What stands near is a nuisance: the character rests beside what is harmless alone.)
            .AddSingleton<IThreatAssessment>(new Combat.EngagementTests.Says(() => _game.Monsters.Count == 0 ? ThreatGrade.Harmless : _near)));
        _rest = provider.GetRequiredService<IHopRest>();
    }

    private ThreatGrade _near = ThreatGrade.Nuisance;

    [Fact]
    public async Task Beside_what_is_harmless_the_character_rests()
    {
        _near = ThreatGrade.Harmless;
        _game.Monsters.Add(new Monster { Id = new UnitId(5), Class = MonsterId.Zombie, Position = new Point(110, 100), Stats = new StatList([new Stat(StatId.Life, 100)]) });
        _clock.OnWait = () => Character(_game.Player!.GetStat(StatId.Life)!.Value + 1, mana: 100);
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.True(Waited > 1);
    }

    // (On a trip by teleport the walk's own refill does not run.)
    [Fact]
    public async Task The_belt_is_refilled_before_a_hop_with_nothing_near_even_when_there_is_nothing_to_wait_for()
    {
        Character(life: 100, mana: 100);
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.Equal(1, _belt.Refills);
        _game.Monsters.Add(new Monster { Id = new UnitId(5), Class = MonsterId.Zombie, Position = new Point(110, 100), Stats = new StatList([new Stat(StatId.Life, 100)]) });
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.Equal(1, _belt.Refills);
    }

    private double Waited => (_clock.Time.GetUtcNow() - Start).TotalSeconds;

    private static DateTimeOffset Start => new FakeClock().Time.GetUtcNow();

    [Fact]
    public async Task Filled_up_the_character_looks_round_again_before_the_hop()
    {
        _clock.OnWait = () => Character(_game.Player!.GetStat(StatId.Life)!.Value + 1, mana: 100);
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.Equal(1.5, Waited, 0.2);
    }

    [Fact]
    public async Task A_monster_come_near_or_another_area_ends_the_rest_and_the_character_looks_round_again()
    {
        _clock.OnWait = () =>
        {
            if (Waited >= 0.5 && _game.Monsters.Count == 0)
                _game.Monsters.Add(new Monster { Id = new UnitId(5), Class = MonsterId.Zombie, Position = new Point(110, 100), Stats = new StatList([new Stat(StatId.Life, 100)]) });
        };
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.Equal(0.5, Waited, 0.2);
        // Not begun with one near: what stands there is the walk's to see to.
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));

        _game.Monsters.Clear();
        _clock.OnWait = () => _game.Player = _game.Player! with { Area = AreaId.ColdPlains };
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport));
    }

    [Fact]
    public async Task Short_of_mana_alone_with_no_potion_for_it_the_character_goes_on_on_foot_meanwhile()
    {
        var steps = 0;
        Task<bool> OnFoot(CancellationToken stop) => Task.FromResult(++steps > 0);
        void Hopper() => _game.Player = _game.Player! with { Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.Teleport] = new(1, 0, 0) }.ToFrozenDictionary() };
        Character(life: 100, mana: 5);
        Hopper();
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport, OnFoot));
        Assert.Equal((1, 0.0), (steps, Waited));
        // Their life low too: that is seen to first, where nothing is near.
        Character(life: 50, mana: 5);
        Hopper();
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport, OnFoot));
        Assert.Equal(1, steps);
        Assert.True(Waited > 1);
    }

    [Fact]
    public async Task Still_short_after_twenty_seconds_the_character_looks_round_again_and_hops_on()
    {
        var beats = 0;
        _clock.OnWait = () => Character(50 + ++beats / 14, mana: 100);
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.Equal(20, Waited, 0.2);
        // Looked round: the hop now, no other rest first.
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.Equal(20, Waited, 0.2);
    }

    [Fact]
    public async Task What_does_not_rise_with_no_potion_for_it_is_not_waited_for_again_until_something_changes()
    {
        // No potion, and nothing that gives life back: given up on in a moment (what is round them looked at again), and
        // before the next hops not waited for.
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.InRange(Waited, 1, 2.5);
        var after = Waited;
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Character(life: 45, mana: 100);
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        // A point or two between the hops, a ring's: not worth standing for before each.
        Character(life: 52, mana: 100);
        Assert.False(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.Equal(after, Waited);

        // Their life up again and down: worth a look again.
        Character(life: 60, mana: 100);
        Assert.True(await _rest.RestBeforeHopAsync(SkillId.Teleport));
        Assert.True(Waited > after);
    }

    [Theory]
    [InlineData(95, 111, 24, 42, false)] // three hops and the reserve are 114, more than the character has: no potion at 85%
    [InlineData(66, 111, 24, 42, true)]
    [InlineData(67, 111, 24, 42, false)]
    [InlineData(63, 100, 24, 40, true)] // never short of the hop itself with its reserve
    [InlineData(64, 100, 24, 40, false)]
    [InlineData(59, 60, 24, 40, true)] // a pool that cannot hold even that: full is enough
    [InlineData(60, 60, 24, 40, false)]
    [InlineData(111, 200, 24, 40, true)]
    public void No_more_mana_is_waited_for_than_the_character_can_have(double mana, double most, double cost, double reserve, bool wanted) =>
        Assert.Equal(wanted, HopRest.Wanted(100, mana, cost, reserve, most));

    private void Character(int life, int mana) => _game.Player = new MainPlayer
    {
        Class = CharacterClass.Sorceress, Area = AreaId.BloodMoor, IsMainPlayer = true, Name = "Ayla", Position = new Point(100, 100),
        Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100), new Stat(StatId.Mana, mana), new Stat(StatId.MaxMana, 100)]),
    };

    private sealed class NotedRefill : IBeltRefill
    {
        public int Refills { get; private set; }

        public Task RefillBeltWhenQuietAsync(CancellationToken cancellationToken = default)
        {
            Refills++;
            return Task.CompletedTask;
        }
    }

    private sealed class NightmareAct : IActMap
    {
        public GeneratedAct Act => new() { Difficulty = Difficulty.Nightmare, Levels = [new MapLevel { Id = AreaId.BloodMoor }] };

        public GeneratedAct? KnownAct => Act;
    }

    // (The potions and the ways out are the survival check's, tested with it.)
    private sealed class NoUpkeep : IFieldUpkeep
    {
        public Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
