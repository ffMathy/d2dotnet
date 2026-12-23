using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// Stage 20 of the architecture's migration: casting and binding. The one bind list (<see cref="D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(D2Dotnet.CharacterClass)"/>)
/// is, for the Sorceress, the list the bot bound before; the select of <see cref="SkillCaster"/> keeps ClassCombat.Select's
/// and TeleportTo's timings (the presses counted on a clock the test moves); the key of a binding and its press are the
/// <see cref="VirtualKeys"/> extensions.
/// </summary>
public sealed class SkillCastingTests
{
    [Fact]
    public void For_the_Sorceress_the_bind_list_is_the_list_bound_before()
    {
        // Bot.BindSkillKeys and the quests' town visit bound this list (Bot.cs:70, Quests.cs:916).
        // (Stage 43's behaviour: commit: Frozen Armor, their buff, after the attacks; since 2026-12-14 Static Field, cast at last;
        // since 2026-12-16 their wand's Lower Resist, at fire immunes.)
        // (Since 17 December 2026 Teleport and the tome first: the free keys go in this order.)
        var before = new[] { SkillId.Teleport, SkillId.TomeOfTownPortal }.Concat(D2Dotnet.Automation.Combat.SkillTableAttack.AttackSkillsOf(CharacterClass.Sorceress)).Append(SkillId.FrozenArmor).Append(SkillId.LowerResist).Append(SkillId.StaticField);
        Assert.Equal(before.Distinct(), D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(CharacterClass.Sorceress));
        // D2_BIND's list (Program.cs:1746) lacked Teleport alone (and Frozen Armor, new at stage 43).
        var d2Bind = D2Dotnet.Automation.Combat.SkillTableAttack.AttackSkillsOf(CharacterClass.Sorceress).Append(SkillId.TomeOfTownPortal);
        Assert.Equal(new[] { SkillId.Teleport, SkillId.FrozenArmor, SkillId.LowerResist, SkillId.StaticField }, D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(CharacterClass.Sorceress).Except(d2Bind));
    }

    [Theory]
    [InlineData(CharacterClass.Amazon)]
    [InlineData(CharacterClass.Paladin)]
    [InlineData(CharacterClass.Necromancer)]
    [InlineData(CharacterClass.Barbarian)]
    [InlineData(CharacterClass.Druid)]
    [InlineData(CharacterClass.Assassin)]
    public void Every_class_binds_its_attack_skills_Teleport_and_the_tome_each_once(CharacterClass characterClass)
    {
        var list = D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(characterClass);
        Assert.Equal(list.Distinct(), list);
        Assert.Equal([SkillId.Teleport, SkillId.TomeOfTownPortal], list.Take(2));
        Assert.All(D2Dotnet.Automation.Combat.SkillTableAttack.AttackSkillsOf(characterClass), s => Assert.Contains(s, list));
    }

    [Fact]
    public void The_bind_list_puts_the_ways_round_and_home_first_and_each_skill_once()
    {
        Assert.Equal(
            new[] { SkillId.Teleport, SkillId.TomeOfTownPortal, SkillId.FireBall, SkillId.Meteor },
            SkillHotkeys.BindList([SkillId.FireBall, SkillId.Meteor, SkillId.FireBall], [SkillId.Teleport, SkillId.TomeOfTownPortal]));
    }

    [Fact]
    public void A_binding_s_key_is_its_primary_else_its_secondary()
    {
        Assert.Equal(0x70, new KeyBinding(new Key(0x70, 0), new Key(0x71, 0)).VirtualKey());
        Assert.Equal(0x71, new KeyBinding(default, new Key(0x71, 0)).VirtualKey());
        Assert.Equal(0x71, new KeyBinding(new Key(0xFF, 1), new Key(0x71, 0)).VirtualKey());
        Assert.Null(new KeyBinding(default, default).VirtualKey());
        Assert.Null(new KeyBinding(new Key(0, 1), new Key(0xFF, 0)).VirtualKey());
        Assert.Equal(0x71, new KeyBinding(default, new Key(0x71, 0)).VirtualKey());
    }

    [Fact]
    public void Pressing_an_unbound_key_stops_the_bot()
    {
        var input = new CountingInput();
        Assert.Throws<AutomationStoppedException>(() => input.Press(new KeyBinding(default, default)));
        input.Press(new KeyBinding(new Key(0x20, 0), default));
        Assert.Equal(new[] { 0x20 }, input.Keys);
    }

    [Fact]
    public void A_skill_s_key_is_the_key_of_its_hotkey()
    {
        var (caster, _, _) = Caster(SkillId.FireBall);
        Assert.Equal(F1, caster.KeyFor(SkillId.Teleport));
        Assert.Equal(F2, caster.KeyFor(SkillId.Meteor));
        Assert.Null(caster.KeyFor(SkillId.Blizzard));
        Assert.Null(caster.KeyFor(SkillId.None));
    }

    [Fact]
    public async Task Nothing_is_pressed_when_the_skill_is_the_right_skill_already_or_has_no_key()
    {
        var (caster, input, _) = Caster(SkillId.Teleport);
        Assert.Equal(RightSkillSelection.Selected,
            await caster.SelectRightAsync(Player(SkillId.Teleport), SkillId.Teleport, SkillSelectTiming.InFight, "test"));
        Assert.Equal(RightSkillSelection.NoKey,
            await caster.SelectRightAsync(Player(SkillId.Teleport), SkillId.Blizzard, SkillSelectTiming.InFight, "test"));
        Assert.Empty(input.Keys);
    }

    [Fact]
    public async Task The_key_selects_the_skill_once_the_game_switches()
    {
        var (caster, input, game) = Caster(SkillId.FireBall);
        input.OnKey = key => game.Right = key == F2 ? SkillId.Meteor : game.Right;
        Assert.Equal(RightSkillSelection.Selected,
            await caster.SelectRightAsync(Player(SkillId.FireBall), SkillId.Meteor, SkillSelectTiming.InFight, "test"));
        Assert.Equal(new[] { F2 }, input.Keys);
    }

    [Fact]
    public async Task A_skill_that_was_the_right_one_when_the_caller_looked_and_is_not_now_is_selected_again()
    {
        var (caster, input, game) = Caster(SkillId.FireBall); // (cast since: the right button holds it)
        input.OnKey = key => game.Right = key == F2 ? SkillId.Meteor : game.Right;
        Assert.Equal(RightSkillSelection.Selected,
            await caster.SelectRightAsync(Player(SkillId.Meteor), SkillId.Meteor, SkillSelectTiming.InFight, "test"));
        Assert.Equal(new[] { F2 }, input.Keys);
    }

    [Fact]
    public async Task A_skill_whose_key_is_the_left_buttons_goes_there_and_leaves_the_right_one_alone()
    {
        var (caster, input, game) = Caster(SkillId.Concentration);
        input.OnKey = key => game.Left = key == F3 ? SkillId.BlessedHammer : game.Left;
        Assert.True(caster.OnLeft(SkillId.BlessedHammer));
        Assert.True(await caster.SelectLeftAsync(SkillId.BlessedHammer, SkillSelectTiming.InFight, "test"));
        Assert.Equal((SkillId.BlessedHammer, SkillId.Concentration), (game.Left, game.Right));
        Assert.Equal(new[] { F3 }, input.Keys);
        // One whose key is the right button's is not looked for on the left one.
        Assert.False(caster.OnLeft(SkillId.Meteor));
        Assert.False(await caster.SelectLeftAsync(SkillId.Meteor, SkillSelectTiming.InFight, "test"));
        Assert.Equal(new[] { F3 }, input.Keys);
    }

    [Fact]
    public async Task In_a_fight_the_key_is_pressed_again_at_each_poll_of_the_last_75_ms()
    {
        // ClassCombat.Select: 150 ms from before the press, polled every 15 ms, the key again when under 75 ms are left
        // (60, 45, 30, 15 and 0): six presses in all.
        var (caster, input, _) = Caster(SkillId.FireBall);
        Assert.Equal(RightSkillSelection.NotSelected,
            await caster.SelectRightAsync(Player(SkillId.FireBall), SkillId.Meteor, SkillSelectTiming.InFight, "test"));
        Assert.Equal(6, input.Keys.Count);
    }

    [Fact]
    public async Task Travelling_the_key_is_pressed_again_between_330_and_300_ms_left()
    {
        // TeleportTo: 500 ms from the press, polled every 15 ms, the key again at 320 and 305 ms left: three presses.
        var (caster, input, clock) = Caster(SkillId.FireBall);
        var started = clock.Time.GetUtcNow();
        Assert.Equal(RightSkillSelection.NotSelected,
            await caster.SelectRightAsync(Player(SkillId.FireBall), SkillId.Teleport, SkillSelectTiming.Travel, "test"));
        Assert.Equal(3, input.Keys.Count);
        Assert.InRange((clock.Time.GetUtcNow() - started).TotalMilliseconds, 500, 515);
    }

    [Fact]
    public async Task A_spammed_cast_presses_the_key_until_the_skill_is_selected_then_aims_and_clicks()
    {
        var (caster, input, _) = Caster(SkillId.FireBall);
        var aimed = 0;
        Assert.False(await caster.PressOrCastAsync(Player(SkillId.FireBall), SkillId.Teleport, F1, () => aimed++, "test"));
        Assert.Equal(new[] { F1 }, input.Keys);
        Assert.Equal(0, input.RightClicks);
        Assert.True(await caster.PressOrCastAsync(Player(SkillId.Teleport), SkillId.Teleport, F1, () => aimed++, "test"));
        Assert.Equal(1, aimed);
        Assert.Equal(1, input.RightClicks);
    }

    private const int F1 = 0x70, F2 = 0x71, F3 = 0x72;

    private static MainPlayer Player(SkillId right, SkillId left = SkillId.AttackSkill) => new() { RightSkill = right, LeftSkill = left };

    // Teleport on F1, Meteor on F2, Blessed Hammer on F3 for the left button, Fire Ball in a slot with no key.
    private static (SkillCaster Caster, CountingInput Input, FakeGame Game) Caster(SkillId right)
    {
        var skills = Enumerable.Repeat(new SkillBinding(SkillId.None, default), KeyBindings.SkillSlots).ToArray();
        skills[0] = new SkillBinding(SkillId.Teleport, new KeyBinding(new Key(F1, 0), default));
        skills[1] = new SkillBinding(SkillId.Meteor, new KeyBinding(new Key(F2, 0), default));
        skills[2] = new SkillBinding(SkillId.FireBall, default);
        skills[3] = new SkillBinding(SkillId.BlessedHammer, new KeyBinding(new Key(F3, 0), default)) { Left = true };
        var keys = new KeyBindings { Skills = skills };
        var game = new FakeGame { Right = right };
        var input = new CountingInput();
        return (new SkillCaster(input, () => keys, () => Player(game.Right, game.Left), game), input, game);
    }

    // The game's right skill, and a clock whose waits move a fake time on.
    private sealed class FakeGame : IGameClock
    {
        private readonly FakeTimeProvider _time = new();

        public SkillId Right { get; set; }

        public SkillId Left { get; set; } = SkillId.AttackSkill;

        public TimeProvider Time => _time;

        public void Sleep(TimeSpan duration, string why, CancellationToken cancellationToken = default) => _time.Advance(duration);

        public ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default)
        {
            _time.Advance(duration);
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> UntilAsync(Func<bool> done, TimeSpan timeout, string why, CancellationToken cancellationToken = default)
        {
            // (Looked at every 25 ms as the game clock does, the time moved on until met or the cap is gone.)
            for (var waited = TimeSpan.Zero; !done(); waited += TimeSpan.FromMilliseconds(25))
            {
                if (waited >= timeout)
                    return ValueTask.FromResult(false);
                _time.Advance(TimeSpan.FromMilliseconds(Math.Min(25, (timeout - waited).TotalMilliseconds)));
            }

            return ValueTask.FromResult(true);
        }

        public ClockWait? WaitOn(int managedThreadId) => null;
        public IDisposable BeatOn(IHeartbeat heartbeat) => new NoBeat();

        private sealed class NoBeat : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private sealed class CountingInput : IGameInput
    {
        public List<int> Keys { get; } = [];

        public int RightClicks { get; private set; }

        public Action<int>? OnKey { get; set; }

        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick()
        {
        }

        public void RightClick() => RightClicks++;

        public void ShiftLeftClick()
        {
        }

        public void RightClickStandingStill()
        {
        }

        public void PressKey(int virtualKey)
        {
            Keys.Add(virtualKey);
            OnKey?.Invoke(virtualKey);
        }

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }
}
