using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

// Stage 62 of the architecture's migration: the fight is asynchronous. The tick awaits each tactic in its order and hands it the
// fight's token; a tactic that awaits ends the tick before the next is asked, as one that acted did; a cancelled fight
// ends at its first wait; the attack's hooks before the aim are awaited in turn, the first that casts ending them.
public sealed partial class FightEngineTests
{
    [Fact]
    public async Task The_tick_hands_the_fights_token_to_each_tactic_it_asks()
    {
        var f = new Fixture();
        using var source = new CancellationTokenSource();
        var first = new Awaiting(100, TacticResult.Pass);
        var second = new Awaiting(200, TacticResult.Handled);
        var (by, result) = await f.Engine([second, first]).TickAsync(f.Context(Foe(1, new Point(110, 100))), source.Token);
        Assert.Same(second, by);
        Assert.Equal(TacticVerdict.Handled, result.Verdict);
        Assert.Equal([source.Token], first.Tokens);
        Assert.Equal([source.Token], second.Tokens);
    }

    [Fact]
    public async Task A_tactic_that_awaits_ends_the_tick_before_the_next_is_asked()
    {
        var f = new Fixture();
        var asked = new List<string>();
        var waits = new Awaiting(100, TacticResult.Handled) { Clock = f.Clock };
        var next = new Stub("next", 200, asked, TacticResult.Handled);
        var (by, _) = await f.Engine([waits, next]).TickAsync(f.Context(Foe(1, new Point(110, 100))));
        Assert.Same(waits, by);
        Assert.Empty(asked);
        Assert.Equal(["Awaiting"], f.Clock.Waits);
    }

    [Fact]
    public async Task A_cancelled_fight_ends_at_the_first_wait_of_its_tactics()
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(110, 100), type: MonsterType.Champion));
        var waits = new Awaiting(100, TacticResult.Handled) { Clock = f.Clock };
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Engine([waits]).FightAsync(new UnitId(1), cancellationToken: source.Token));
        Assert.Equal(["Awaiting"], f.Clock.Waits);
        // (A champion's fight broken off says so, and what it had come to; no outcome is made up for it.)
        var line = Assert.Single(f.Lines.Lines, l => l.StartsWith("Zombie 1:", StringComparison.Ordinal));
        Assert.StartsWith("Zombie 1: broken off after ", line, StringComparison.Ordinal);
    }

    // (Thresh Socket fought three times in four minutes on the way past it, 89 % of its life left; run4520 15:17:21-15:21:18, 30 December 2026.)
    [Theory]
    [InlineData(8, 95, true)]
    [InlineData(8, 60, false)] // hurt well
    [InlineData(2, 100, false)] // hardly tried
    public async Task A_fight_the_character_had_to_leave_is_remembered_as_in_vain_when_it_took_next_to_nothing(int attacks, int left, bool inVain)
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(110, 100), type: MonsterType.Champion, life: Monster.FullLife));
        var driven = new Driven(session =>
        {
            session.Attacks = attacks;
            f.World.Monsters[0] = Foe(1, new Point(110, 100), type: MonsterType.Champion, life: Monster.FullLife * left / 100);
        });
        await Assert.ThrowsAsync<OperationCanceledException>(() => f.Engine([driven]).FightAsync(new UnitId(1)));
        Assert.Equal(inVain, f.Blacklist.WasInVain(new UnitId(1)));
        Assert.False(f.Blacklist.GivenUp(new UnitId(1))); // (fought all the same where it cannot be run past)
        f.Blacklist.ForgetGame();
        Assert.False(f.Blacklist.WasInVain(new UnitId(1)));
    }

    private sealed class Driven(Action<FightSession> first) : IFightTactic
    {
        public int Order => 100;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
        {
            first(context.Session);
            throw new OperationCanceledException();
        }
    }

    [Fact]
    public async Task The_hooks_before_the_aim_are_awaited_in_turn_and_the_first_that_casts_ends_them()
    {
        var asked = new List<string>();
        var none = new Hook("none", false, asked);
        var casts = new Hook("casts", true, asked);
        var last = new Hook("last", true, asked);
        Assert.True(await new AttackTacticsChain(none, casts, last).BeforeAttackAsync(new Fixture().Roles.Character));
        Assert.Equal(["none", "casts"], asked);
        asked.Clear();
        Assert.False(await new AttackTacticsChain(none).BeforeAttackAsync(new Fixture().Roles.Character));
        Assert.Equal(["none"], asked);
    }

    [Fact]
    public async Task No_pack_opener_casts_nothing()
    {
        Assert.False(await new NoPackOpener().OpenOnPackAsync(new Fixture().Roles.Character, new Point(120, 100)));
    }

    /// <summary>A tactic that yields (and waits on the clock when it has one) before it answers, and notes its tokens.</summary>
    private sealed class Awaiting(int order, TacticResult answer) : IFightTactic
    {
        public int Order => order;

        public FakeClock? Clock { get; init; }

        public List<CancellationToken> Tokens { get; } = [];

        public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            await Task.Yield();
            if (Clock is not null)
                await Clock.DelayAsync(TimeSpan.FromMilliseconds(100), "Awaiting", cancellationToken);
            return answer;
        }
    }

    /// <summary>A hook before the aim that yields, notes it was asked and answers as told.</summary>
    private sealed class Hook(string name, bool casts, List<string> asked) : IAttackTactics
    {
        public bool Allows(SkillId skill, Monster? target) => true;

        public async Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            asked.Add(name);
            return casts;
        }
    }
}
