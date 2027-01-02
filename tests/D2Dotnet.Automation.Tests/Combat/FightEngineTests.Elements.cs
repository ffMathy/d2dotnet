using System.Collections.Frozen;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Combat;

// What the character does about those that resist their element: the share of their life (Static Field), and the build of two.
public sealed partial class FightEngineTests
{
    private static Monster Resisting(uint id, Point at, int fire = 0, int cold = 0, int lightning = 0, int lifePercent = 100, MonsterType type = MonsterType.Normal) =>
        Foe(id, at, type: type) with
        {
            Stats = new StatList([new Stat(StatId.Life, lifePercent * 32_768 / 100 + 1), new Stat(StatId.FireResist, fire), new Stat(StatId.ColdResist, cold), new Stat(StatId.LightningResist, lightning)]),
        };

    private static MainPlayer With(Fixture f, params (SkillId Skill, int Level)[] skills) => f.Roles.Character with
    {
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 75), new Stat(StatId.Mana, 1000)]),
        Skills = skills.ToFrozenDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Level, 0, 0)),
    };

    // (Vigor gone with the first monster within 12, on a run past them too; run4674 12:25:17-12:25:46, 2 January 2027.)
    [Theory]
    [InlineData(BuffMoment.Lapsed, 30, true)]
    [InlineData(BuffMoment.Lapsed, 8, false)]
    [InlineData(BuffMoment.Running, 8, true)]
    [InlineData(BuffMoment.RunningOnGuard, 8, true)]
    [InlineData(BuffMoment.BeforeBoss, 30, false)]
    public async Task The_aura_of_the_way_is_held_on_a_run_past_monsters_however_near_they_are(BuffMoment moment, int away, bool held)
    {
        var f = new Fixture();
        var me = With(f, (SkillId.Vigor, 20));
        f.Roles.Character = me with { Class = CharacterClass.Paladin };
        f.World.Monsters.Add(Foe(1, new Point(me.Position.X + away, me.Position.Y)));
        var log = new D2Dotnet.Automation.Tests.Interaction.InteractionTests.LogLines<ProfileBuffs>();
        var buffs = new ProfileBuffs(f.Roles.Heart, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock), f.Clock,
            logger: log, profiles: new CharacterProfileProvider([Profiles.Generic(CharacterClass.Paladin) with { TravelAura = SkillId.Vigor }])) { Monsters = f.Monsters };
        await buffs.KeepUpAsync(moment);
        Assert.Equal(held, log.Lines.Any(l => l.Contains("Vigor", StringComparison.Ordinal)));
    }

    // ---- The summons ----

    [Theory]
    [InlineData(60, 4, false, true)]
    [InlineData(95, 4, false, false)] // (nothing missing)
    [InlineData(60, 3, false, false)]
    [InlineData(60, 4, true, false)] // (a monster near)
    public async Task A_hurt_paladin_stands_among_the_dead_with_redemption_once_and_goes_on(int life, int bodies, bool monster, bool rests)
    {
        var f = new Fixture();
        var me = With(f, (SkillId.Redemption, 1));
        f.Roles.Character = me with { Class = CharacterClass.Paladin, Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100), new Stat(StatId.Mana, 90), new Stat(StatId.MaxMana, 100)]) };
        f.World.Corpses.AddRange(Enumerable.Range(0, bodies).Select(i => Foe((uint)(i + 20), new Point(me.Position.X + 3, me.Position.Y + i)) with { Mode = CorpseExplosionFollowUp.DeadMode }));
        if (monster)
            f.World.Monsters.Add(Foe(1, new Point(me.Position.X + 8, me.Position.Y)));
        var buffs = new ProfileBuffs(f.Roles.Heart, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock), f.Clock,
            profiles: new CharacterProfileProvider([Profiles.Generic(CharacterClass.Paladin) with { RestAura = SkillId.Redemption }])) { Monsters = f.Monsters, Bodies = f.Reader };
        Assert.Equal(rests, buffs.Wants(f.Roles.Character));
        await buffs.KeepUpAsync(BuffMoment.Lapsed);
        Assert.Equal(rests, f.Clock.Waits.Contains("ProfileBuffs.Rest"));
        Assert.False(buffs.Wants(f.Roles.Character)); // (not at the next step again)
    }

    // (Achmel's mummies raised the cold mages as fast as the hammers felled them: run4679 13:44-13:56, 2 January 2027.)
    [GoldenTheory]
    [InlineData(MonsterId.BaalSubjectMummy, 2, true, true)]
    [InlineData(MonsterId.BaalSubjectMummy, 1, true, false)]
    [InlineData(MonsterId.BaalSubjectMummy, 2, false, false)] // the character's own blows kill it
    [InlineData(MonsterId.BaalColdMage, 2, true, false)] // raises nobody
    public void The_dead_by_one_that_raises_them_and_that_nothing_hurts_are_taken_with_redemption_in_the_fight(MonsterId by, int bodies, bool immune, bool taken)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var me = With(f, (SkillId.Redemption, 1), (SkillId.Concentration, 1), (SkillId.BlessedHammer, 20)) with { Class = CharacterClass.Paladin };
        f.Roles.Character = me;
        f.World.Corpses.AddRange(Enumerable.Range(0, bodies).Select(i => Foe((uint)(i + 20), new Point(me.Position.X + 3, me.Position.Y + i)) with { Mode = CorpseExplosionFollowUp.DeadMode }));
        f.World.Monsters.Add(Foe(1, new Point(me.Position.X + 8, me.Position.Y), by));
        if (immune)
            f.Roles.Unhurt.Add(new UnitId(1));
        var profile = Profiles.Generic(CharacterClass.Paladin) with { RestAura = SkillId.Redemption, Auras = [SkillId.Concentration], Skills = new SkillTable([SkillId.BlessedHammer]) };
        Assert.Equal(taken ? SkillId.Redemption : SkillId.Concentration, FightAura.For(profile, me, f.Monsters, f.Reader));
    }

    // With the mummies 25 off the dead are taken before the aura of the way is put on, and not on a run past them.
    [GoldenTheory]
    [InlineData(BuffMoment.Lapsed, SkillId.Redemption)]
    [InlineData(BuffMoment.Running, SkillId.Vigor)]
    public async Task The_dead_are_taken_while_those_that_raise_them_are_waited_for(BuffMoment moment, SkillId held)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var me = With(f, (SkillId.Redemption, 1), (SkillId.Concentration, 1), (SkillId.Vigor, 20), (SkillId.BlessedHammer, 20)) with { Class = CharacterClass.Paladin };
        f.Roles.Character = me;
        f.World.Corpses.AddRange(Enumerable.Range(0, 2).Select(i => Foe((uint)(i + 20), new Point(me.Position.X + 3, me.Position.Y + i)) with { Mode = CorpseExplosionFollowUp.DeadMode }));
        f.World.Monsters.Add(Foe(1, new Point(me.Position.X + 25, me.Position.Y), MonsterId.BaalSubjectMummy));
        f.Roles.Unhurt.Add(new UnitId(1));
        var profile = Profiles.Generic(CharacterClass.Paladin) with { RestAura = SkillId.Redemption, TravelAura = SkillId.Vigor, Auras = [SkillId.Concentration], Skills = new SkillTable([SkillId.BlessedHammer]) };
        var keys = new AnyKey();
        var buffs = new ProfileBuffs(f.Roles.Heart, f.Mana, new SkillCast(keys, new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock), f.Clock,
            profiles: new CharacterProfileProvider([profile])) { Monsters = f.Monsters, Bodies = f.Reader };
        await buffs.KeepUpAsync(moment);
        Assert.Equal(held, keys.Held);
    }

    // (Osmund's Clay Golem, slower than the character, cast again and again while it walked after them; run3895 08:04:18, 23 December 2026.)
    [Fact]
    public void A_summon_left_behind_is_not_cast_again_while_it_comes_but_one_seen_dying_beside_them_is()
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.ClayGolem, 1)) with { Class = CharacterClass.Necromancer };
        var necro = Profiles.Generic(CharacterClass.Necromancer) with { Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem] }] };
        var summons = new ProfileSummons(f.Reader, f.Monsters, f.Roles.Heart, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            profiles: new CharacterProfileProvider([necro])) { Time = f.Clock.Time };
        bool Wants(BuffMoment moment = BuffMoment.Lapsed) => summons.Wants(f.Roles.Character, moment);
        void Golem(params int[] away)
        {
            f.World.Monsters.Clear();
            f.World.Monsters.AddRange(away.Select(a => Foe(7, new Point(100 + a, 100), MonsterId.ClayGolem)));
        }

        Assert.True(Wants());
        Golem(60);
        Assert.False(Wants()); // (walking after them)
        Assert.True(Wants(BuffMoment.BeforeBoss)); // (at their side there)
        Golem(30);
        Assert.False(Wants());
        Golem(); // (out of the game's reach of them: not dead)
        Assert.False(Wants());
        f.Clock.Fake.Advance(ProfileSummons.ComesWithin + TimeSpan.FromSeconds(1));
        Assert.True(Wants());
        Golem(5);
        Assert.False(Wants());
        Golem(); // (gone at their side: killed)
        Assert.True(Wants());
    }

    // The game lets a wolf stand for each level of the skill, three dire wolves and five spirit wolves at most; each kind beside the others, and the bear alone is put in a boss's face.
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2, 2, 2)]
    [InlineData(5, 3, 5)]
    public void Wolves_are_called_as_many_as_the_skill_s_level_lets_stand_beside_the_bear(int level, int dire, int spirit)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.SummonGrizzly, 1), (SkillId.SummonDireWolf, level), (SkillId.SummonSpiritWolf, level)) with { Class = CharacterClass.Druid };
        var summons = new ProfileSummons(f.Reader, f.Monsters, f.Roles.Heart, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            profiles: new CharacterProfileProvider([Profiles.WindDruid]));
        bool Wants(int bears, int dires, int spirits)
        {
            f.World.Monsters.Clear();
            var id = 7;
            foreach (var (kind, many) in new[] { (MonsterId.DruBear, bears), (MonsterId.DruFenris, dires), (MonsterId.DruSpiritWolf, spirits) })
                f.World.Monsters.AddRange(Enumerable.Range(0, many).Select(i => Foe((uint)id++, new Point(103 + i, 100), kind)));
            return summons.Wants(f.Roles.Character, BuffMoment.Lapsed);
        }

        Assert.False(Wants(1, dire, spirit));
        Assert.True(Wants(0, dire, spirit));
        Assert.True(Wants(1, dire - 1, spirit));
        Assert.True(Wants(1, dire, spirit - 1));
        Assert.Equal(SkillId.SummonGrizzly, Profiles.WindDruid.ShieldOf(f.Roles.Character)?.Skill);
        Assert.Equal(SkillId.SummonSpiritWolf, Profiles.WindDruid.ShieldOf(With(f, (SkillId.SummonSpiritWolf, 1)))?.Skill);
    }

    // (By the edge of the ice, five casts of each for nothing: run4087 12:22:10, 25 December 2026.)
    [Fact]
    public void A_summon_is_put_on_floor_beside_the_character()
    {
        var at = new Point(100, 100);
        Assert.Equal(new Point(102, 102), ProfileSummons.SpotBeside(null, at));
        Assert.Equal(new Point(102, 102), ProfileSummons.SpotBeside(Walled([]), at));
        // No floor from 101 down the screen: put on the other side, clear of the edge.
        var edge = Walled(Enumerable.Range(0, 200).SelectMany(x => Enumerable.Range(101, 20).Select(y => new Point(x, y))));
        Assert.Equal(new Point(102, 98), ProfileSummons.SpotBeside(edge, at));
        // Walled in all round: where the character stands.
        var closed = Walled(Enumerable.Range(90, 21).SelectMany(x => Enumerable.Range(90, 21).Select(y => new Point(x, y))).Where(p => p != at));
        Assert.Equal(at, ProfileSummons.SpotBeside(closed, at));
    }

    // (Andariel on Osmund with the golem out of sight behind them, run3902 08:48:49, 23 December 2026.)
    [Fact]
    public async Task A_summon_that_shields_is_cast_beside_the_boss_whenever_none_stands_there()
    {
        async Task<TacticResult> Fight(MonsterType type, int? golem, bool shields = true, int at = 110, int others = 0)
        {
            var f = new Fixture();
            f.Roles.Character = With(f, (SkillId.ClayGolem, 1)) with { Class = CharacterClass.Necromancer };
            var necro = Profiles.Generic(CharacterClass.Necromancer) with { Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem], Shields = shields }] };
            var boss = Foe(1, new Point(at, 100), MonsterId.Andariel, type: type);
            f.World.Monsters.Add(boss);
            f.World.Monsters.AddRange(Enumerable.Range(0, others).Select(n => Foe((uint)(20 + n), new Point(105, 98 + n), MonsterId.Zombie)));
            if (golem is { } x)
                f.World.Monsters.Add(Foe(7, new Point(x, 100), MonsterId.ClayGolem));
            var tactic = new SummonAtTheBoss(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
                new CharacterProfileProvider([necro]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
            return await tactic.TryAsync(f.Context(boss));
        }

        Assert.Equal(TacticResult.Handled, await Fight(MonsterType.Unique, golem: null));
        Assert.Equal(TacticResult.Handled, await Fight(MonsterType.Unique, golem: 85)); // (alive, left behind)
        // (As far as the character casts: Radament at 20 when the golem there fell, run3903 09:10:22, 23 December 2026.)
        Assert.Equal(TacticResult.Handled, await Fight(MonsterType.Unique, golem: null, at: 120));
        Assert.Equal(TacticResult.Pass, await Fight(MonsterType.Unique, golem: 108)); // (holding it)
        Assert.Equal(TacticResult.Pass, await Fight(MonsterType.Normal, golem: null));
        Assert.Equal(TacticResult.Pass, await Fight(MonsterType.Unique, golem: null, shields: false));
        // (A pack with no boss for its target: held too, once no summon stands by them; run3916 12:52:38, 23 December 2026.)
        Assert.Equal(TacticResult.Handled, await Fight(MonsterType.Normal, golem: null, others: 2));
        Assert.Equal(TacticResult.Handled, await Fight(MonsterType.Minion, golem: 80, others: 2));
        Assert.Equal(TacticResult.Pass, await Fight(MonsterType.Normal, golem: 106, others: 2));
        Assert.Equal(TacticResult.Pass, await Fight(MonsterType.Normal, golem: null, others: 1));
    }

    // (The Oak Sage dead for the whole of a fight with eight archers: run4319 06:32:28, 28 December 2026.)
    [Theory]
    [InlineData(true, false, 100, true)]
    [InlineData(true, true, 100, false)] // (it stands)
    [InlineData(true, false, 30, false)] // (their life low: each moment for the blow or the way out)
    [InlineData(false, false, 100, false)] // (one kept up only between fights)
    public async Task A_summon_worth_an_attack_s_time_is_called_again_in_a_fight(bool inFight, bool stands, int life, bool called)
    {
        var f = new Fixture();
        var druidIs = With(f, (SkillId.OakSage, 1)) with { Class = CharacterClass.Druid };
        f.Roles.Character = druidIs with { Stats = new StatList([.. druidIs.Stats.Where(s => s.Id != StatId.Life), new Stat(StatId.Life, life)]) };
        var druid = Profiles.Generic(CharacterClass.Druid) with { Summons = [new SummonSpec(SkillId.OakSage) { Units = [MonsterId.OakSage], InFight = inFight }] };
        var target = Foe(1, new Point(106, 100), MonsterId.Zombie);
        f.World.Monsters.Add(target);
        if (stands)
            f.World.Monsters.Add(Foe(7, new Point(102, 100), MonsterId.OakSage));
        var tactic = new SummonAtTheBoss(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            new CharacterProfileProvider([druid]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        var fight = f.Context(target);
        Assert.Equal(called ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(fight));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(fight)); // (not again at once)
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
        fight.Session.Attacks += 2;
        Assert.Equal(called ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(fight)); // (dead again: after two attacks, run4400 03:46:25)
    }

    // (A bear four times and the Oak Sage three in 15.9 s at the High Council, and no attack: run4357 15:49:08, 28 December 2026.)
    [Theory]
    [InlineData(0, 3, false)]
    [InlineData(1, 3, false)]
    [InlineData(2, 3, true)]
    [InlineData(0, 9, true)] // (no attack to be made: not kept from it for good)
    public async Task Attacks_come_between_two_summons_of_a_fight(int attacks, int seconds, bool again)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.ClayGolem, 1)) with { Class = CharacterClass.Necromancer };
        var necro = Profiles.Generic(CharacterClass.Necromancer) with { Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem], Shields = true }] };
        var boss = Foe(1, new Point(110, 100), MonsterId.Andariel, type: MonsterType.Unique);
        f.World.Monsters.Add(boss);
        var tactic = new SummonAtTheBoss(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            new CharacterProfileProvider([necro]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        var fight = f.Context(boss);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(fight));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(seconds));
        fight.Session.Attacks += attacks;
        Assert.Equal(again ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(fight));
    }

    // (Talic near the character, Korlic 19 off and shot at: run4116 22:16:49, 25 December 2026.)
    [Theory]
    [InlineData(MonsterId.AncientBarbarian3, 103, null, 2u, 2u)]
    [InlineData(MonsterId.AncientBarbarian3, 103, 105, 0u, 2u)] // (The golem holds the one at arm's length.)
    [InlineData(MonsterId.AncientBarbarian3, 115, null, 1u, 1u)] // (None near: the one fought.)
    [InlineData(MonsterId.Andariel, 103, null, 1u, 1u)] // (An act's boss itself, whoever is with it.)
    public async Task Of_several_bosses_the_one_that_presses_on_the_character_is_held_and_cursed(MonsterId fought, int other, int? golem, uint held, uint cursed)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.IronMaiden, 1), (SkillId.ClayGolem, 1)) with { Class = CharacterClass.Necromancer };
        var necro = Profiles.Generic(CharacterClass.Necromancer) with
        {
            BossCurse = new BuffSpec(SkillId.IronMaiden, StateId.IronMaiden),
            Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem], Shields = true }],
        };
        var target = Foe(1, new Point(117, 100), fought, type: MonsterType.SuperUnique);
        f.World.Monsters.AddRange([target, Foe(2, new Point(other, 100), MonsterId.AncientBarbarian, type: MonsterType.SuperUnique)]);
        if (golem is { } x)
            f.World.Monsters.Add(Foe(7, new Point(x, 100), MonsterId.ClayGolem));
        var steps = new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter);
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock);
        uint On(string line) => line.Contains(fought + ",", StringComparison.Ordinal) || line.Contains(fought + " at", StringComparison.Ordinal) ? 1u : 2u;

        var summoned = await new SummonAtTheBoss(f.Reader, f.Mana, cast, new CharacterProfileProvider([necro]), f.Clock, steps, f.Lines).TryAsync(f.Context(target));
        Assert.Equal(held, summoned == TacticResult.Handled ? On(f.Lines.Lines[^1]) : 0u);
        Assert.Equal(TacticResult.Handled, await new CurseTheBoss(f.Reader, f.Mana, cast, new CharacterProfileProvider([necro]), f.Clock, steps, f.Lines).TryAsync(f.Context(target)));
        Assert.Equal(cursed, On(f.Lines.Lines[^1]));
    }

    [Theory]
    [InlineData(AreaId.AncientsWay, SkillId.CloakOfShadows, true)]
    [InlineData(AreaId.ArreatSummit, SkillId.CloakOfShadows, false)]
    [InlineData(AreaId.ArreatSummit, SkillId.MindBlast, true)]
    public void Cloak_of_Shadows_is_never_cast_on_Arreat_Summit_where_it_crashes_the_game(AreaId area, SkillId skill, bool can)
    {
        var f = new Fixture();
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock);
        Assert.Equal(can, cast.CanSelect(f.Roles.Character with { Area = area }, skill));
    }

    [Fact]
    public async Task A_boss_is_cursed_whenever_the_builds_curse_does_not_lie_on_it()
    {
        async Task<TacticResult> Fight(MonsterType type, MonsterId who, params StateId[] on)
        {
            var f = new Fixture();
            f.Roles.Character = With(f, (SkillId.IronMaiden, 1)) with { Class = CharacterClass.Necromancer };
            var necro = Profiles.Generic(CharacterClass.Necromancer) with { BossCurse = new BuffSpec(SkillId.IronMaiden, StateId.IronMaiden) };
            var boss = Foe(1, new Point(110, 100), who, type: type) with { States = on };
            f.World.Monsters.Add(boss);
            var tactic = new CurseTheBoss(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
                new CharacterProfileProvider([necro]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
            var first = await tactic.TryAsync(f.Context(boss));
            // (One that takes no curse is not cast at again and again.)
            Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(boss)));
            return first;
        }

        Assert.Equal(TacticResult.Handled, await Fight(MonsterType.Unique, MonsterId.Andariel));
        Assert.Equal(TacticResult.Handled, await Fight(MonsterType.SuperUnique, MonsterId.Radament));
        Assert.Equal(TacticResult.Pass, await Fight(MonsterType.Unique, MonsterId.Andariel, StateId.IronMaiden));
        Assert.Equal(TacticResult.Pass, await Fight(MonsterType.Unique, MonsterId.Zombie));
    }

    // (Achmel's mummies in Hell, immune to magic, left to the mercenary uncursed: run4616 17:52:11, 1 January 2027.)
    [GoldenTheory]
    [InlineData(SkillId.AmplifyDamage, StateId.AmplifyDamage, true)]
    [InlineData(SkillId.Decrepify, StateId.Decrepify, true)]
    [InlineData(SkillId.LowerResist, StateId.LowerResist, false)] // (nothing to a mercenary's blows)
    public async Task What_is_left_to_the_mercenary_is_cursed_with_what_weakens_it_to_their_blows(SkillId curse, StateId lies, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (curse, 1));
        var build = Profiles.Generic(f.Roles.Character.Class) with { Immunity = new ImmunityFallback(Curses: [curse], Mercenary: true) };
        var weaken = new WeakenTheImmune(f.Data, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            new CharacterProfileProvider([build]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        var mummy = Foe(1, new Point(110, 100), MonsterId.BaalSubjectMummy);
        Assert.False(await weaken.CastAsync(f.Roles.Character, [mummy with { States = [lies] }]));
        Assert.False(await weaken.CastAsync(f.Roles.Character, [mummy with { Position = new Point(190, 100) }]));
        Assert.Equal(cast, await weaken.CastAsync(f.Roles.Character, [mummy]));
        // (One that takes no curse is not cast at again and again; another beside it is.)
        Assert.False(await weaken.CastAsync(f.Roles.Character, [mummy]));
        Assert.Equal(cast, await weaken.CastAsync(f.Roles.Character, [mummy, Foe(2, new Point(112, 100), MonsterId.BaalSubjectMummy)]));
        // (And again once it has run out: 8 s at its first level, Decrepify 4.)
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(9));
        Assert.Equal(cast, await weaken.CastAsync(f.Roles.Character, [mummy]));
    }

    [Theory]
    [InlineData(true, 143, false, 1)] // an Ancient of Hell
    [InlineData(true, 4, false, 0)] // dead before it is worth the cast
    [InlineData(true, 143, true, 0)] // cursed already
    [InlineData(false, 143, false, 0)] // no wand on the swap
    public async Task What_takes_long_to_kill_is_cursed_from_the_wand_on_the_swap_until_it_runs_out(bool wand, int seconds, bool cursed, int casts)
    {
        foreach (var build in new[] { Profiles.Trapsin, Profiles.FireSorceress })
        {
            var f = new Fixture();
            f.Roles.Character = f.Roles.Character with
            {
                Class = build.Class, Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Level), new Stat(StatId.Level, 81)]),
            };
            var foe = Foe(1, new Point(110, 100), MonsterId.AncientBarbarian, type: MonsterType.SuperUnique) with { States = cursed ? [StateId.LowerResist] : [] };
            f.World.Monsters.Add(foe);
            var (cast, marks) = (0, new CurseMarks(f.Clock.Time));
            var tactic = new CurseFromTheSwap(marks, new CharacterProfileProvider([build]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines)
            {
                OnSwap = curse => wand && curse == SkillId.LowerResist, SecondsToKill = (_, _) => seconds, Near = (_, _) => [], Cast = (_, _, _) => Task.FromResult<int?>(3 + (0 * ++cast)),
            };
            for (var look = 0; look < 5; look++)
                await tactic.TryAsync(f.Context(foe));
            Assert.Equal(casts, cast);
            Assert.Equal(casts == 1 ? 3 : null, marks.LowerResistOn(foe.Id));
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(25));
            await tactic.TryAsync(f.Context(foe));
            Assert.Equal(2 * casts, cast);
        }
    }

    [Theory]
    [InlineData(5, 6, 115, 1)] // Blood Lords in a bunch
    [InlineData(5, 6, 103, 0)] // the first of them at arm's length
    [InlineData(2, 6, 115, 0)] // two are no pack
    [InlineData(5, 1, 115, 0)] // dead in a few volleys
    [InlineData(4, 60, 103, 0)] // (Dark Lancers, immune to lightning, at arm's length: run4544 20:59:25, 30 December 2026)
    [InlineData(1, 60, 115, 0)] // (one of them alone)
    public async Task A_pack_that_takes_long_to_kill_is_cursed_from_the_wand_before_it_is_at_arms_length(int pack, int seconds, int at, int casts)
    {
        var f = new Fixture();
        f.Roles.Character = f.Roles.Character with
        {
            Class = CharacterClass.Assassin, Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Level), new Stat(StatId.Level, 81)]),
        };
        f.World.Monsters.AddRange(Enumerable.Range(0, pack).Select(n => Foe((uint)(n + 1), new Point(at, 98 + n), MonsterId.BloodLord8)));
        var cast = 0;
        var tactic = new CurseFromTheSwap(new CurseMarks(f.Clock.Time), new CharacterProfileProvider([Profiles.Trapsin]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines)
        {
            OnSwap = curse => curse == SkillId.LowerResist, SecondsToKill = (_, _) => seconds, Cast = (_, _, _) => Task.FromResult<int?>(3 + (0 * ++cast)),
            Near = (from, range) => f.World.Monsters.Where(m => m.Position.DistanceTo(from) <= range),
        };
        await tactic.TryAsync(f.Context(f.World.Monsters[0]));
        // (Left for the next one of them: no second curse at once.)
        await tactic.TryAsync(f.Context(f.World.Monsters[^1]));
        Assert.Equal(casts, cast);
    }

    // (Brakka never shouted it, 18 points in it: run4151 08:11:38, 26 December 2026.)
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public async Task A_War_Cry_Barbarian_shouts_Battle_Cry_at_the_Ancients_who_have_not_heard_it(bool heard, int shouted)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.BattleCry, 18), (SkillId.WarCry, 20)) with { Class = CharacterClass.Barbarian };
        StateId[] on = heard ? [StateId.BattleCry] : [];
        var fought = Foe(1, new Point(102, 100), MonsterId.AncientBarbarian, type: MonsterType.SuperUnique) with { States = on };
        f.World.Monsters.AddRange([fought, Foe(2, new Point(98, 100), MonsterId.AncientBarbarian2, type: MonsterType.SuperUnique) with { States = on }]);
        var tactic = new CurseTheBoss(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            new CharacterProfileProvider([Profiles.WarCryBarb]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        var shouts = 0;
        while (shouts < 5 && await tactic.TryAsync(f.Context(fought)) == TacticResult.Handled)
            shouts++;
        Assert.Equal(shouted, shouts);
    }

    // (Madawc's axes from 13 and 17 off, 195 and 305 of their 1,219 life a throw: run4543 20:54:05-20:54:08, 30 December 2026.)
    [GoldenTheory] // (that Madawc throws is in the game's tables)
    [InlineData(MonsterId.AncientBarbarian2, true, 40, true)]
    [InlineData(MonsterId.AncientBarbarian2, true, 95, false)] // (losing nothing)
    [InlineData(MonsterId.AncientBarbarian2, false, 40, false)] // (without traps the character's own shots would end)
    [InlineData(MonsterId.AncientBarbarian3, true, 40, false)] // (Korlic comes: no wall helps)
    public async Task Cover_is_taken_from_one_that_hits_hard_from_afar_while_the_traps_work(MonsterId kind, bool traps, int life, bool covers)
    {
        // A pillar between a spot beside the character and the one who throws.
        var walls = Enumerable.Range(103, 3).SelectMany(x => Enumerable.Range(103, 5).Select(y => new Point(x, y))).ToList();
        var f = new Fixture(GoldenGame.Install!.Data, Walled(walls));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        var thrower = Foe(1, new Point(115, 105), kind, MonsterType.SuperUnique);
        f.World.Monsters.Add(thrower);
        f.Monsters.HitHard(kind);
        var tactic = new TakeCover(f.Monsters, new MonsterStrength(f.Data), f.Data, f.Roles, f.Movement, f.Clock, f.Reporter, f.Lines) { TrapsWork = (_, _) => traps };
        var result = await tactic.TryAsync(f.Context(thrower));
        Assert.Equal(covers ? TacticResult.Handled : TacticResult.Pass, result);
        Assert.Equal(covers, f.Lines.Lines.Exists(l => l.Contains("Took cover", StringComparison.Ordinal)));
    }

    // (A Burning Soul 29 off, two bolts of 18 % each in a second: run4586 12:00:09-12:00:11, 31 December 2026.)
    [GoldenTheory] // (that it shoots, and how hard, is in the game's tables)
    [InlineData(MonsterId.BurningSoul, 127, 110, true)]
    [InlineData(MonsterId.BurningSoul, 115, 105, false)] // in reach: shot at
    [InlineData(MonsterId.VenomLord, 127, 110, true)]
    [InlineData(MonsterId.Corpulent, 127, 110, false)] // it does not shoot
    public async Task Cover_is_taken_from_one_that_hits_hard_from_beyond_the_character_s_own_reach(MonsterId kind, int x, int y, bool covers)
    {
        var walls = Enumerable.Range(103, 3).SelectMany(at => Enumerable.Range(103, 5).Select(down => new Point(at, down))).ToList();
        var f = new Fixture(GoldenGame.Install!.Data, Walled(walls));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 40), new Stat(StatId.MaxLife, 100)]) };
        var shooter = Foe(1, new Point(x, y), kind);
        f.World.Monsters.Add(shooter);
        f.Monsters.HitHard(kind);
        var tactic = new TakeCover(f.Monsters, new MonsterStrength(f.Data), f.Data, f.Roles, f.Movement, f.Clock, f.Reporter, f.Lines);
        Assert.Equal(covers ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(shooter)));
    }

    // (Two and three of a Dark Archer's pack in line, each arrow a fifth of the life, a wall and a doorway beside the character: run4562 02:32:47-02:32:52, 31 December 2026.)
    [GoldenTheory] // (that a Dark Archer shoots is in the game's tables)
    [InlineData(2, 92, true)]
    [InlineData(2, 76, false)] // (hurt, but not so fast: two are shot from where the character stands)
    [InlineData(1, 92, false)]
    [InlineData(2, 92, false, MonsterId.Infel2)] // (two that strike beside the character, as fast as they are: run4604 17:03:50-17:03:54, the same day)
    [InlineData(2, 92, true, MonsterId.Zombie)] // (left behind)
    public async Task Two_that_shoot_are_cover_enough_a_reason_when_they_hurt_so(int archers, int before, bool covers, MonsterId? beside = null)
    {
        // A wall down x = 98 beside the character, a doorway in it seven steps up.
        var walls = Enumerable.Range(60, 80).Where(y => y is < 91 or > 94).Select(y => new Point(98, y)).ToList();
        var f = new Fixture(GoldenGame.Install!.Data, Walled(walls));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 61), new Stat(StatId.MaxLife, 100)]) };
        for (var n = 0; n < archers; n++)
            f.World.Monsters.Add(Foe((uint)(n + 1), new Point(114, 98 + 4 * n), MonsterId.DarkArcher, MonsterType.Minion));
        for (var n = 0; beside is { } kind && n < 2; n++)
            f.World.Monsters.Add(Foe((uint)(n + 10), new Point(102, 100 + 2 * n), kind));
        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        vitals.Add(f.Clock.Time.GetUtcNow().UtcDateTime - TimeSpan.FromSeconds(1), before);
        List<Point> walked = [];
        var tactic = new TakeCover(f.Monsters, new MonsterStrength(f.Data), f.Data, f.Roles, f.Movement, f.Clock, f.Reporter, f.Lines)
        {
            Vitals = vitals,
            Walk = (_, to, _) =>
            {
                walked.Add(to);
                return Task.CompletedTask;
            }
        };
        Assert.Equal(covers ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(covers, walked.Count == 1 && walked[0].X < 98);
    }

    // (Three times back from Madawc over the open, 31 off and away from the traps: run4547 21:57:19-21:57:21, 30 December 2026.)
    [GoldenFact] // (that Madawc throws is in the game's tables)
    public async Task From_one_that_throws_in_the_open_the_character_stays_by_the_traps()
    {
        var f = new Fixture(GoldenGame.Install!.Data, Walled([]));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 40), new Stat(StatId.MaxLife, 100)]) };
        var thrower = Foe(1, new Point(115, 105), MonsterId.AncientBarbarian2, MonsterType.SuperUnique);
        f.World.Monsters.Add(thrower);
        f.Monsters.HitHard(MonsterId.AncientBarbarian2);
        var tactic = new TakeCover(f.Monsters, new MonsterStrength(f.Data), f.Data, f.Roles, f.Movement, f.Clock, f.Reporter, f.Lines) { TrapsWork = (_, _) => true };
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(thrower)));
        Assert.DoesNotContain(f.Lines.Lines, l => l.Contains("Back from", StringComparison.Ordinal));
    }

    // (Eight Dark Archers in the open of the tower, no wall within a straight walk: run4319 06:32:30, 28 December 2026.)
    [Fact]
    public void A_corner_farther_off_is_walked_round_when_no_cover_is_near()
    {
        // A wall down x = 85, a gap in it at y 100 to 102: behind it, beside the gap, none of them sees the character.
        var walls = Enumerable.Range(60, 80).Where(y => y is < 100 or > 102).Select(y => new Point(85, y)).ToList();
        var grid = Walled(walls);
        var here = new Point(100, 101);
        Monster[] archers = [.. Enumerable.Range(0, 6).Select(n => Foe((uint)(n + 1), new Point(112, 96 + 2 * n)))];
        Assert.Null(TakeCover.Spot(grid, here, archers, archers));
        var way = TakeCover.RoundACorner(grid, here, archers, archers);
        Assert.NotNull(way);
        Assert.True(way[^1].X < 85 && archers.Count(m => grid.IsLineClear(m.Position, way[^1])) <= 1, $"to {way[^1]}");
        // Not by one that stands in the gap.
        Assert.Null(TakeCover.RoundACorner(grid, here, archers, [.. archers, Foe(9, new Point(86, 101))]));
        // (Its end is cover while no more than two see it; where they stood never was: run4331 09:44:26, 28 December 2026.)
        Assert.False(TakeCover.IsBroken(grid, way![^1], archers));
        Assert.True(TakeCover.IsBroken(grid, here, archers));
        Assert.False(TakeCover.IsBroken(grid, here, [.. archers.Take(2)]));
        Assert.Null(TakeCover.RoundACorner(Walled([]), here, archers, archers));
    }

    // (Five Bone Mages, no wall near, five traps standing: run4102 16:56:40, 25 December 2026.)
    [Fact]
    public void Back_from_those_that_shoot_is_the_farthest_spot_of_a_straight_walk_clear_of_others()
    {
        var grid = new MapGrid(new MapLevel { Id = AreaId.FrozenRiver, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        var here = new Point(100, 100);
        Monster[] mages = [Foe(1, new Point(108, 100)), Foe(2, new Point(110, 96)), Foe(3, new Point(110, 104))];
        var back = TakeCover.Back(grid, here, mages, mages);
        Assert.True(back is { } at && mages.Min(m => m.Position.DistanceTo(at)) >= 17, $"back to {back}");
        // Not beside one behind the character.
        var behind = Foe(4, new Point(91, 100));
        Assert.True(TakeCover.Back(grid, here, mages, [.. mages, behind]) is not { } other || other.DistanceTo(behind.Position) >= 4);
        // With Teleport out of the range of all of them, never beside another, and nowhere the hop does not reach.
        Assert.True(TakeCover.Landing(grid, here, mages, [.. mages, behind], _ => true) is { Seen: 0 } hop && mages.All(m => m.Position.DistanceTo(hop.At) > MonsterStrength.ShotReach)
            && hop.At.DistanceTo(behind.Position) >= 9);
        Assert.Null(TakeCover.Landing(grid, here, mages, mages, _ => false));
    }

    // (Four seconds in a Venom Lord's fire while five were laid: run4466 22:31:41-22:31:45, 29 December 2026. In it before the first, with no way out of it, all are laid.)
    [Theory]
    [InlineData(2, 2)]
    [InlineData(0, 5)]
    public async Task Traps_are_laid_only_until_fire_comes_on_them(int after, int laid)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.LightningSentry, 1)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        var target = Foe(90, new Point(at.X + 9, at.Y));
        f.World.Monsters.Add(target);
        var input = new Clicks();
        var generic = Profiles.Generic(CharacterClass.Assassin);
        var profile = generic with { Style = generic.Style with { Kind = CombatKind.Trapper }, Skills = generic.Skills with { Attacks = [SkillId.LightningSentry] } };
        var tactic = new LayTraps(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), f.Clock, f.Reporter,
            f.Lines, new CharacterProfileProvider([profile])) { Monsters = f.Monsters, InFire = () => input.RightClicks >= after };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(laid, input.RightClicks);
    }

    // (Beside a barred cage: 14 throws in 4 s, the mana full throughout and not a trap; run4527 17:30:52, 30 December 2026.)
    [GoldenTheory] // (what a trap costs is in the game's tables)
    [InlineData(false)]
    [InlineData(true)]
    public async Task Traps_that_cost_no_mana_were_not_taken_and_go_down_at_their_own_feet(bool paid)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.LightningSentry, 1)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        var target = Foe(90, new Point(at.X + 9, at.Y));
        f.World.Monsters.Add(target);
        var input = new Clicks();
        var generic = Profiles.Generic(CharacterClass.Assassin);
        var profile = generic with { Style = generic.Style with { Kind = CombatKind.Trapper }, Skills = generic.Skills with { Attacks = [SkillId.LightningSentry] } };
        var tactic = new LayTraps(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), f.Clock, f.Reporter,
            f.Lines, new CharacterProfileProvider([profile]))
        {
            Monsters = f.Monsters,
            Character = () => f.Roles.Character with { Stats = new StatList([new Stat(StatId.Mana, paid ? 1000 - 30 * input.RightClicks : 1000)]) },
        };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(paid ? 5 : 2, input.RightClicks);
        Assert.Equal(!paid, f.Lines.Lines.Any(l => l.Contains("at their own feet", StringComparison.Ordinal)));
    }

    // (Three Infidels ran up while five traps were laid in one go: run4102 16:54:14, 25 December 2026.)
    [Theory]
    [InlineData(3, SkillId.LightningSentry, 1)]
    [InlineData(2, SkillId.LightningSentry, 5)]
    [InlineData(0, SkillId.LightningSentry, 5)]
    [InlineData(1, SkillId.LightningSentry, 1, MonsterType.Unique)]
    [InlineData(3, SkillId.LightningSentry, 1, MonsterType.Normal, true)]
    [InlineData(0, SkillId.LightningSentry, 5, MonsterType.Normal, true)]
    public async Task Traps_are_laid_only_until_a_crowd_or_a_leader_comes_to_arms_length(int come, SkillId trap, int laid, MonsterType type = MonsterType.Normal,
        bool leaderBeside = false)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (trap, 1)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        var target = Foe(90, new Point(at.X + 9, at.Y));
        f.World.Monsters.Add(target);
        if (leaderBeside)
            f.World.Monsters.Add(Foe(91, new Point(at.X - 2, at.Y), type: MonsterType.Unique));
        var input = new Clicks();
        input.OnCast = () =>
        {
            for (var i = 0; i < come && input.RightClicks == 1; i++)
                f.World.Monsters.Add(Foe((uint)i + 1, new Point(at.X + 2, at.Y + i - 1), type: type));
        };
        var generic = Profiles.Generic(CharacterClass.Assassin);
        var profile = generic with { Style = generic.Style with { Kind = CombatKind.Trapper }, Skills = generic.Skills with { Attacks = [trap] } };
        var tactic = new LayTraps(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), f.Clock, f.Reporter,
            f.Lines, new CharacterProfileProvider([profile])) { Monsters = f.Monsters };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(laid, input.RightClicks);
    }

    // (A unique Urdar walked up from 5 off while five were laid, twice; run4507 09:07:58 and 09:08:20, 30 December 2026.)
    [GoldenTheory] // (how fast an Urdar comes is in the game's tables)
    [InlineData(5, 2, 1)]
    [InlineData(5, 5, 5)]
    [InlineData(2, 2, 5)] // (beside them before the first)
    [InlineData(2, 2, 1, 124, MonsterId.Blunderbore2)] // (and walked away from: Blunderbores, run4517 14:40:48, 30 December 2026)
    public async Task Traps_are_laid_only_until_a_strong_leader_near_before_is_at_arms_length(int from, int to, int laid, int velocity = 35, MonsterId kind = MonsterId.Urdar)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.LightningSentry, 1)) with { Class = CharacterClass.Assassin };
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.VelocityPercent), new Stat(StatId.VelocityPercent, velocity)]) };
        var at = f.Roles.Character.Position;
        var target = Foe(90, new Point(at.X + 9, at.Y));
        f.World.Monsters.Add(target);
        f.World.Monsters.Add(Foe(91, new Point(at.X - from, at.Y), kind, MonsterType.Unique));
        f.Monsters.HitHard(kind);
        var input = new Clicks { OnCast = () => f.World.Monsters[1] = Foe(91, new Point(at.X - to, at.Y), kind, MonsterType.Unique) };
        var generic = Profiles.Generic(CharacterClass.Assassin);
        var profile = generic with { Style = generic.Style with { Kind = CombatKind.Trapper }, Skills = generic.Skills with { Attacks = [SkillId.LightningSentry] } };
        var tactic = new LayTraps(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), f.Clock, f.Reporter,
            f.Lines, new CharacterProfileProvider([profile])) { Monsters = f.Monsters };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(laid, input.RightClicks);
    }

    // (Traps 18 off Korlic with Madawc, whom no lightning hurts, 13 off them: run4531 18:09:01-18:09:22, 30 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.AncientBarbarian2, 6, true)] // (Madawc nearer the traps)
    [InlineData(MonsterId.AncientBarbarian2, -20, false)] // (farther from them than the one fought)
    [InlineData(MonsterId.AncientBarbarian, 6, false)] // (Talic nearer: hurt too)
    public async Task Traps_that_shoot_at_one_nearer_they_do_nothing_to_are_laid_anew_by_the_one_fought(MonsterId other, int off, bool anew)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.KnownAct = new() { Levels = f.Roles.KnownAct!.Levels, Difficulty = Difficulty.Hell };
        f.Roles.Character = With(f, (SkillId.LightningSentry, 20), (SkillId.FireBlast, 8)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        var target = Foe(90, new Point(at.X + 4, at.Y), MonsterId.AncientBarbarian3, MonsterType.SuperUnique);
        var traps = new Point(at.X - 11, at.Y);
        f.World.Monsters.AddRange([target, Foe(91, new Point(traps.X + off, traps.Y), other, MonsterType.SuperUnique)]);
        var standing = Enumerable.Range(0, 5).Select(i => Foe((uint)(10 + i), traps) with { Class = MonsterId.LightningSentry }).ToList();
        var input = new Clicks();
        var tactic = new LayTraps(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), f.Clock, f.Reporter,
            f.Lines, new CharacterProfileProvider([Profiles.Trapsin])) { Monsters = f.Monsters, Standing = () => standing };
        await tactic.TryAsync(f.Context(target));
        Assert.Equal(anew, input.RightClicks > 0);
    }

    // (62 rounds in 60 s in the Tower Cellar; run4461 21:37:27-21:38:28, 29 December 2026.)
    [GoldenTheory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public async Task One_by_whom_no_trap_comes_to_stand_is_left_after_two_rounds(bool lands, int looks)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.LightningSentry, 20)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        var target = Foe(90, new Point(at.X + 9, at.Y));
        f.World.Monsters.Add(target);
        var input = new Clicks();
        var context = f.Context(target);
        List<Monster> standing = [];
        var tactic = new LayTraps(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), f.Clock, f.Reporter,
            f.Lines, new CharacterProfileProvider([Profiles.Trapsin])) { Monsters = f.Monsters, Standing = () => standing };
        var handled = 0;
        while (handled < 4 && await tactic.TryAsync(context) == TacticResult.Handled)
        {
            handled++;
            if (lands && handled == 1)
                standing.AddRange(Enumerable.Range(0, 5).Select(i => Foe((uint)(10 + i), target.Position) with { Class = MonsterId.LightningSentry }));
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.1));
        }

        Assert.Equal(looks, handled);
    }

    // One goes by the corpse with the most of the living round it; none where one that sees the corpse stands, nor by a corpse with nobody round it.
    // (Not one laid in eight runs in Hell, three Scarabs immune to lightning at the Maggot Lair's door for four minutes: run4422 11:29:20, 29 December 2026.)
    [Theory]
    [InlineData(null, true)]
    [InlineData(112, false)]
    [InlineData(135, true)] // too far off to see it
    public void A_death_sentry_goes_by_the_dead_with_the_most_monsters_round_them(int? standing, bool laid)
    {
        var grid = new Fixture().Roles.GridHere();
        Point[] dead = [new(110, 100), new(100, 112)];
        Point[] living = [new(113, 100), new(110, 103), new(100, 115)];
        Point[] traps = standing is { } x ? [new Point(x, 100), new Point(96, 114)] : [];
        var spot = DeathTraps.Spot(new Point(100, 100), dead, living, traps, grid, range: 15, reach: 16, radius: 5);
        Assert.Equal(laid, spot is not null);
        if (spot is { } at)
        {
            Assert.Equal(2, at.Caught);
            Assert.True(at.At.DistanceTo(dead[0]) <= TrapPlacement.SpotRadius);
        }

        Assert.Null(DeathTraps.Spot(new Point(100, 100), dead, [new Point(130, 130)], [], grid, 15, 16, 5));
    }

    // Laid once by the same dead, first of all the traps, and not at all without a point in it.
    [GoldenTheory]
    [InlineData(1, CorpseExplosionFollowUp.DeadMode, 1)]
    [InlineData(1, 0, 1)] // still falling
    [InlineData(0, CorpseExplosionFollowUp.DeadMode, 0)]
    public async Task A_death_sentry_is_laid_once_by_the_same_dead(int points, uint mode, int laid)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.DeathSentry, points)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        f.World.Monsters.Add(Foe(1, new Point(at.X + 9, at.Y)));
        f.World.Corpses.Add(Foe(2, new Point(at.X + 7, at.Y)) with { Mode = mode });
        var input = new Clicks();
        var traps = new DeathTraps(f.Reader, f.Monsters, f.Roles, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock),
            f.Clock.Time, CharacterProfileProvider.Default, new StepScope(f.Reporter), f.Lines);
        Assert.Equal(laid > 0, await traps.LayAsync(f.Roles.Character));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
        Assert.False(await traps.LayAsync(f.Roles.Character));
        Assert.Equal(laid, input.RightClicks);
    }

    // (The user, 31 December 2026: "Doing so as soon as a corpse is available deals insane damage and should always be prioritized first.")
    [GoldenTheory]
    [InlineData(MonsterId.VenomLord, 1, 100, 0, true)] // one by it is enough
    [InlineData(MonsterId.VenomLord, 0, 100, 0, false)] // no corpse
    [InlineData(MonsterId.TrappedSoul, 1, 100, 0, false)] // nothing hurts it
    [InlineData(MonsterId.VenomLord, 1, 100, 100, false)] // nor this one: neither fire nor force
    [InlineData(MonsterId.VenomLord, 1, 30, 0, false)] // first out of what burns
    public async Task A_corpse_by_a_monster_is_blown_up_before_all_else(MonsterId kind, int dead, int life, int immune, bool blown)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.CorpseExplosion, 6)) with { Class = CharacterClass.Necromancer };
        f.Roles.Character = f.Roles.Character with
        {
            Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id is not (StatId.Life or StatId.MaxLife)), new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]),
        };
        var at = f.Roles.Character.Position;
        var foe = Foe(1, new Point(at.X + 9, at.Y), kind);
        f.World.Monsters.Add(foe with { Stats = new StatList([.. foe.Stats, new Stat(StatId.FireResist, immune), new Stat(StatId.DamageReduced, immune)]) });
        if (dead > 0)
            f.World.Corpses.Add(Foe(2, new Point(at.X + 7, at.Y)) with { Mode = CorpseExplosionFollowUp.DeadMode });
        var input = new Clicks();
        var tactic = new CorpsesFirst(new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock)), f.Clock);
        Assert.True(tactic.Order < new FireStep(f.Hazards).Order);
        Assert.Equal(blown ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(foe)));
        Assert.Equal(blown ? 1 : 0, input.RightClicks);
        // (Once each.)
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(foe)));
    }

    // (3.6 s pressed against a wall of the barricade two steps off; run4598 15:35:46-15:35:49, 31 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.BarricadeDoor, true)]
    [InlineData(MonsterId.BarricadeWallLeft, true)]
    [InlineData(MonsterId.PrisonDoor, true)]
    [InlineData(MonsterId.BoneWall, false)] // these fall by themselves
    [InlineData(MonsterId.BonePrison3, false)]
    [InlineData(MonsterId.DeathMauler, false)]
    public void What_only_stands_there_is_gone_round_until_it_is_broken(MonsterId kind, bool stands) =>
        Assert.Equal(stands, new Fixture(GoldenGame.Install!.Data).Monsters.StandsInTheWay(Foe(1, new Point(105, 100), kind)));

    // (Blasts, rings and steps aside took every turn, and none was a shot, before which alone it was renewed; run4598 15:21:11-15:21:27, 31 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Necromancer, SkillId.BoneArmor, 725, 10, false)]
    [InlineData(CharacterClass.Necromancer, SkillId.BoneArmor, 200, 10, true)]
    [InlineData(CharacterClass.Necromancer, SkillId.BoneArmor, 0, 10, true)]
    [InlineData(CharacterClass.Necromancer, SkillId.BoneArmor, 0, 35, false)] // none near
    [InlineData(CharacterClass.Druid, SkillId.CycloneArmor, 0, 10, true)]
    [InlineData(CharacterClass.Druid, SkillId.CycloneArmor, 725, 10, false)]
    public async Task Armour_that_soaks_blows_is_renewed_before_the_blasts_and_the_steps(CharacterClass who, SkillId skill, int left, int off, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var profile = who == CharacterClass.Necromancer ? Profiles.BoneNecro : Profiles.WindDruid;
        var spec = Assert.Single(profile.Buffs, b => b.Skill == skill);
        f.Roles.Character = With(f, (skill, 1)) with { Class = who, States = left > 0 ? [spec.State] : [] };
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(spec.Soaks!.Value.Left, left), new Stat(spec.Soaks.Value.Full, 725)]) };
        var at = f.Roles.Character.Position;
        var foe = Foe(1, new Point(at.X + off, at.Y), life: Monster.FullLife);
        f.World.Monsters.Add(foe);
        var tactic = new ArmourFirst(new FightBuffs(f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock), f.Clock.Time, f.Reporter, f.Lines,
            new CharacterProfileProvider([profile])), f.Monsters);
        Assert.True(tactic.Order < 160);

        Assert.Equal(cast ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(foe)));
        // (Not again before it has had time to show.)
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(foe)));
    }

    // (Twelve ran up through ten blasts and killed Osmund; run4596 14:26:01-14:26:13, 31 December 2026.)
    [GoldenTheory]
    [InlineData(4, 20, MonsterId.VenomLord, true)] // running up: where they will be
    [InlineData(3, 10, MonsterId.VenomLord, false)] // beside the character by the time a ring stands
    [InlineData(1, 20, MonsterId.VenomLord, false)] // one is no pack
    [InlineData(4, 14, MonsterId.DoomKnight, true)]
    [InlineData(4, 14, MonsterId.Wraith, false)] // these fly over bones
    public async Task While_a_pack_runs_loose_a_ring_and_a_blast_take_turns(int foes, int off, MonsterId kind, bool walled)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.CorpseExplosion, 6), (SkillId.BonePrison, 20)) with { Class = CharacterClass.Necromancer };
        var at = f.Roles.Character.Position;
        for (var i = 0; i < foes; i++)
            f.World.Monsters.Add(Foe((uint)(10 + i), new Point(at.X + off, at.Y + (i - foes / 2) * 5), kind, type: MonsterType.Minion, life: Monster.FullLife) with { Mode = 2 });
        f.World.Corpses.Add(Foe(2, new Point(at.X + off, at.Y), MonsterId.VenomLord) with { Mode = CorpseExplosionFollowUp.DeadMode });
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock);
        var tactic = new CorpsesFirst(new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, cast), f.Clock)
        {
            Walls = new WallThePack(f.Monsters, f.Mana, cast, new CharacterProfileProvider([Profiles.Generic(CharacterClass.Necromancer) with { PackWall = SkillId.BonePrison }]), f.Clock,
                new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines),
        };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(walled ? 1 : 0, f.Lines.Lines.Count(l => l.Contains("Bone Prison round")));
        if (walled) // the blast's turn
            Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(walled ? 1 : 0, f.Lines.Lines.Count(l => l.Contains("Bone Prison round")));
    }

    // (Maggot young blown up twenty times among Urdars for next to nothing; run4593 13:26:02-13:26:20, 31 December 2026.)
    [GoldenTheory]
    [InlineData(1, MonsterId.WorldKillerYoung, null, null)] // a spear takes more
    [InlineData(8, MonsterId.WorldKillerYoung, null, MonsterId.WorldKillerYoung)] // of so many it takes enough
    [InlineData(1, MonsterId.MawFiend, null, MonsterId.MawFiend)]
    [InlineData(2, MonsterId.WorldKillerYoung, MonsterId.MawFiend, MonsterId.MawFiend)] // the strongest first, the other nearer
    public async Task The_corpse_whose_blast_takes_the_most_goes_first_and_none_that_takes_less_than_a_shot(int urdars, MonsterId dead, MonsterId? other, MonsterId? blown)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.BoneSpear, 20), (SkillId.BonePrison, 20), (SkillId.BoneWall, 20), (SkillId.Teeth, 14), (SkillId.CorpseExplosion, 6)) with
        {
            Class = CharacterClass.Necromancer, Area = AreaId.RiverOfFlame,
        };
        var at = f.Roles.Character.Position;
        for (var i = 0; i < urdars; i++)
        {
            var foe = Foe((uint)(10 + i), new Point(at.X + 9, at.Y + i - urdars / 2), MonsterId.Urdar, life: Monster.FullLife);
            f.World.Monsters.Add(foe with { Stats = new StatList([.. foe.Stats, new Stat(StatId.FireResist, 75), new Stat(StatId.DamageReduced, 55)]) });
        }

        f.World.Corpses.Add(Foe(2, new Point(at.X + 7, at.Y), dead) with { Mode = CorpseExplosionFollowUp.DeadMode });
        if (other is { } second)
            f.World.Corpses.Add(Foe(3, new Point(at.X + 8, at.Y), second) with { Mode = CorpseExplosionFollowUp.DeadMode });
        var spell = new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock), logger: f.Lines)
        {
            Damage = new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Hell),
        };
        Assert.Equal(blown is not null, await spell.BeforeAttackAsync(f.Roles.Character));
        Assert.Equal(blown is null ? 0 : 1, f.Lines.Lines.Count(l => l.Contains($"on a dead {blown}:", StringComparison.Ordinal)));
    }

    // (An Infidel one Bone Spear from dead at arm's length among ten more, and walls, armour and the golem cast instead; run4604 17:07:33-17:07:38, 31 December 2026.)
    [GoldenTheory]
    [InlineData(1, 3, 100, true)]
    [InlineData(60, 3, 100, false)] // no shot kills it
    [InlineData(1, 12, 100, false)] // nobody within its blast
    [InlineData(1, 3, 30, false)] // hurt: first out of what burns
    public async Task One_the_next_shot_kills_is_shot_first_for_its_corpse(int left, int apart, int life, bool shot)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.BoneSpear, 20), (SkillId.CorpseExplosion, 6)) with { Class = CharacterClass.Necromancer, Area = AreaId.CrystallinePassage };
        f.Roles.Character = f.Roles.Character with
        {
            Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id is not (StatId.Life or StatId.MaxLife)), new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]),
        };
        var at = f.Roles.Character.Position;
        var whole = Foe(10, new Point(at.X + 8, at.Y + apart), MonsterId.Infel2, life: Monster.FullLife);
        f.World.Monsters.AddRange([whole, Foe(11, new Point(at.X + 8, at.Y), MonsterId.Infel2, life: Monster.FullLife * left / 100)]);
        var damage = new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Hell);
        var nearly = new NearlyDead(damage, f.Mana, CharacterProfileProvider.Default, f.Clock);
        var spell = new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock)) { Damage = damage };
        var attack = new KeptAttack();
        var tactic = new FirstCorpse(spell, attack, (me, m) => nearly.ByTheNextCast(me, m, 0) == true, f.Clock, new StepScope(f.Reporter));
        Assert.Equal(shot ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(whole)));
        Assert.Equal(shot ? 1 : 0, attack.Attacks.Count);
    }

    // (The two mages Achmel's mummies raised again and again: run4617 18:20:29-18:21:56, 1 January 2027.)
    [GoldenTheory]
    [InlineData(SkillId.CorpseExplosion, CharacterClass.Necromancer)]
    [InlineData(SkillId.DeathSentry, CharacterClass.Assassin)]
    public async Task One_raised_from_the_dead_is_blown_up_again_when_it_dies_again(SkillId skill, CharacterClass character)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (skill, 6)) with { Class = character };
        var at = f.Roles.Character.Position;
        f.World.Monsters.Add(Foe(1, new Point(at.X + 9, at.Y)));
        var mage = Foe(2, new Point(at.X + 7, at.Y), MonsterId.BaalColdMage);
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock);
        var spell = new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, cast);
        var traps = new DeathTraps(f.Reader, f.Monsters, f.Roles, f.Mana, cast, f.Clock.Time, CharacterProfileProvider.Default, new StepScope(f.Reporter), f.Lines);
        Task<bool> BlownUp() => skill == SkillId.DeathSentry ? traps.LayAsync(f.Roles.Character).AsTask() : spell.BeforeAttackAsync(f.Roles.Character);

        f.World.Corpses.Add(mage with { Mode = CorpseExplosionFollowUp.DeadMode });
        Assert.True(await BlownUp());
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(30));
        Assert.False(await BlownUp());
        f.World.Corpses.Clear();
        f.World.Monsters.Add(mage);
        await BlownUp();
        f.World.Monsters.Remove(mage);
        f.World.Corpses.Add(mage with { Mode = CorpseExplosionFollowUp.DeadMode });
        Assert.True(await BlownUp());
    }

    // (Achmel's mummies, immune to magic, the mercenary dead: run4616 18:01:26, 1 January 2027.)
    [GoldenTheory]
    [InlineData(true, true)]
    [InlineData(false, false)] // what the character's own spells hurt is blown up at once
    public async Task What_only_a_blast_hurts_is_cursed_before_it(bool immune, bool cursed)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.CorpseExplosion, 6), (SkillId.AmplifyDamage, 1)) with { Class = CharacterClass.Necromancer };
        var at = f.Roles.Character.Position;
        f.World.Monsters.Add(Foe(1, new Point(at.X + 9, at.Y), MonsterId.BaalSubjectMummy, type: MonsterType.Unique));
        if (immune)
            f.Roles.Unhurt.Add(new UnitId(1));
        f.World.Corpses.Add(Foe(2, new Point(at.X + 7, at.Y), MonsterId.BaalColdMage) with { Mode = CorpseExplosionFollowUp.DeadMode });
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock);
        var spell = new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, cast)
            { Curse = new WeakenTheImmune(f.Data, f.Mana, cast, CharacterProfileProvider.Default, f.Clock, new StepScope(f.Reporter), f.Lines) };
        Assert.True(await spell.BeforeAttackAsync(f.Roles.Character));
        Assert.Equal(cursed, f.Lines.Lines.Any(l => l.Contains("Amplify Damage cast on", StringComparison.Ordinal)));
        // (The corpse is still there for the blast after the curse, and for one blast only.)
        Assert.Equal(cursed, await spell.BeforeAttackAsync(f.Roles.Character));
        Assert.False(await spell.BeforeAttackAsync(f.Roles.Character));
    }

    // (Achmel raised the same mage every 5 s from 17 off: run4618 19:22:30, 1 January 2027.)
    [GoldenTheory]
    [InlineData(MonsterId.BaalSubjectMummy, 17, true, true)]
    [InlineData(MonsterId.BaalSubjectMummy, 45, true, false)] // too far off to raise it
    [InlineData(MonsterId.BaalSubjectMummy, 17, false, false)] // the character's own shots kill it
    [InlineData(MonsterId.DoomKnight3, 17, true, false)] // raises none
    public async Task A_corpse_is_blown_up_before_one_nothing_hurts_raises_it_again(MonsterId kind, int off, bool immune, bool blownUp)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.CorpseExplosion, 6)) with { Class = CharacterClass.Necromancer };
        var at = f.Roles.Character.Position;
        f.World.Monsters.Add(Foe(1, new Point(at.X + 12 + off, at.Y), kind, type: MonsterType.SuperUnique));
        if (immune)
            f.Roles.Unhurt.Add(new UnitId(1));
        f.World.Corpses.Add(Foe(2, new Point(at.X + 12, at.Y), MonsterId.BaalColdMage) with { Mode = CorpseExplosionFollowUp.DeadMode });
        var spell = new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock));
        Assert.False(await spell.BeforeAttackAsync(f.Roles.Character));
        // Not while one is about that the character can kill.
        f.World.Monsters.Add(Foe(5, new Point(at.X - 30, at.Y), MonsterId.BaalColdMage));
        Assert.False(await spell.DenyTheRaisersAsync(f.Roles.Character));
        f.World.Monsters.RemoveAll(m => m.Id == new UnitId(5));
        Assert.Equal(blownUp, await spell.DenyTheRaisersAsync(f.Roles.Character));
        Assert.False(await spell.DenyTheRaisersAsync(f.Roles.Character));
    }

    // Kept for a boss whom nothing but their blasts hurts: none is laid by dead that lie away from it, whoever stands about them.
    // (The Grand Vizier at 60 % with no dead left, ten guards blown up mostly far from the boss: run4512 11:55:51, 30 December 2026.)
    [GoldenTheory]
    [InlineData(9, true)]
    [InlineData(30, false)]
    public async Task The_dead_are_kept_for_a_boss_nothing_else_hurts(int bossOff, bool laid)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.DeathSentry, 1)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        f.World.Monsters.AddRange([Foe(1, new Point(at.X + 9, at.Y)), Foe(3, new Point(at.X + bossOff, at.Y + 1), type: MonsterType.SuperUnique)]);
        f.World.Corpses.Add(Foe(2, new Point(at.X + 7, at.Y)) with { Mode = CorpseExplosionFollowUp.DeadMode });
        var traps = new DeathTraps(f.Reader, f.Monsters, f.Roles, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            f.Clock.Time, CharacterProfileProvider.Default, new StepScope(f.Reporter), f.Lines) { KeptFor = new UnitId(3) };
        Assert.Equal(laid, await traps.LayAsync(f.Roles.Character));
    }

    // Lord De Seis resistant to magic: nothing but the blasts of the dead hurts them, and the dead lie 30 off, by the character. (Six games were left for it; run4510 10:17:16, 30 December 2026.)
    [GoldenTheory]
    [InlineData(1, 1, true)]
    [InlineData(1, 0, false)] // no dead to blow up
    [InlineData(0, 1, false)] // nor the trap
    public async Task A_boss_nothing_else_hurts_is_led_to_the_dead_and_killed_with_their_blasts(int points, int dead, bool killed)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.DeathSentry, points)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        f.World.Monsters.Add(Foe(1, new Point(at.X + 30, at.Y), kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        f.Roles.Unhurt.Add(new UnitId(1));
        if (dead > 0)
            f.World.Corpses.Add(Foe(2, new Point(at.X + 2, at.Y)) with { Mode = CorpseExplosionFollowUp.DeadMode });
        var input = new Clicks();
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock);
        // The boss comes a step at each wait, and falls to the trap.
        f.Clock.OnWait = () =>
        {
            if (f.World.Monsters.Count > 0)
                f.World.Monsters[0] = f.World.Monsters[0] with { Position = new Point(Math.Max(at.X + 2, f.World.Monsters[0].Position.X - 2), at.Y) };
            if (input.RightClicks > 0)
                f.World.Monsters.Clear();
        };
        var steps = new StepScope(f.Reporter);
        var fight = new BlastBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new AtOnceThere(f.Roles)), CharacterProfileProvider.Default,
            new DeathTraps(f.Reader, f.Monsters, f.Roles, f.Mana, cast, f.Clock.Time, CharacterProfileProvider.Default, steps, f.Lines), new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, cast),
            f.Mana, cast, steps, f.Clock, f.Lines);
        Assert.Equal(points > 0, fight.CanFight(f.Roles.Character, f.World.Monsters[0]));
        Assert.Equal(killed, fight.HasDead(f.Roles.Character, f.World.Monsters[0]));
        Assert.Equal(killed, await fight.FightAsync(m => m.Id.Value == 1, "Lord De Seis"));
        Assert.Equal(killed ? 1 : 0, input.RightClicks);
    }

    // Half of a blast is fire, half plain force: a Doom Knight's lord resistant to magic takes a third of it, one with stone skin besides nothing.
    [Theory]
    [InlineData(100, 33, 33)]
    [InlineData(0, 50, 75)]
    [InlineData(130, 110, 0)]
    public void A_blast_is_half_fire_and_half_plain_force(int fire, int force, int share) => Assert.Equal(share, BlastBossFight.Share(fire, force));

    // The character stands past the dead, seen from the boss.
    [Fact]
    public void The_boss_is_led_over_the_dead()
    {
        var f = new Fixture();
        var way = BlastBossFight.PastTheNearest(f.Roles.GridHere(), new Point(100, 100), new Point(130, 100), [new Point(110, 100)], 8);
        Assert.Equal((new Point(110, 100), new Point(102, 100)), way);
        Assert.Null(BlastBossFight.PastTheNearest(f.Roles.GridHere(), new Point(100, 100), new Point(130, 100), [new Point(126, 100)], 8)); // beside it already
    }

    // (Five traps 16 to 19 off a Fallen that lost nothing, 5 s of standing by: run4416 09:58:51, 29 December 2026.)
    [Theory]
    [InlineData(8, 13, 18, true)]
    [InlineData(7, 13, 18, false)] // not a second yet
    [InlineData(8, 13, 4, false)] // one stands beside it already
    [InlineData(8, 8, 18, false)] // the character cannot throw beside it
    public void A_target_the_traps_do_not_hurt_gets_one_beside_it(int looks, int spot, int trap, bool one)
    {
        var target = new Point(116, 100);
        Assert.Equal(one, TrapPlacement.OneBeside(looks, new Point(100 + spot, 100), target, [Foe(1, new Point(target.X - trap, 100))]));
    }

    // Thrown until they are there, or three quarters of the mana are gone, or none has come for long; never from afar, nor by a build without hammers.
    [Theory]
    [InlineData(20, 0, 300, true)]
    [InlineData(int.MaxValue, 0, 300, true)]
    [InlineData(20, 9, 300, false)]
    [InlineData(20, 0, 150, true)] // (One before the second wave with half of the mana kept: run4709 19:34:19, 2 January 2027.)
    [InlineData(20, 0, 90, false)]
    [InlineData(20, 0, 90, true, true)] // a potion gives it back
    public async Task Hammers_are_thrown_where_monsters_are_about_to_come(int thereAfter, int off, int mana, bool thrown, bool potion = false)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.BlessedHammer, 20), (SkillId.Concentration, 20)) with { Class = CharacterClass.Paladin };
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Mana, mana), new Stat(StatId.MaxMana, 400)]) };
        var at = f.Roles.Character.Position;
        var (input, keys) = (new Clicks(), new AnyKey { Left = true });
        var ahead = new HammersAhead(f.Roles.Heart, f.Mana, keys, new SkillCast(keys, new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), new FakeAim(), input, f.Clock,
            new CharacterProfileProvider([Profiles.Hammerdin]), new D2Dotnet.Automation.Steps.Routines.StepScope())
        {
            Potion = () =>
            {
                if (potion)
                    f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Mana, 200), new Stat(StatId.MaxMana, 400)]) };
                return potion;
            },
        };
        Assert.Equal(thrown, await ahead.ThrowAsync(new Point(at.X + off, at.Y), "where they come", () => input.ShiftLeftClicks >= thereAfter));
        Assert.Equal(thrown, input.ShiftLeftClicks > 0);
        Assert.Equal(thrown, keys.Held == SkillId.Concentration);
        if (thrown && thereAfter < 100)
            Assert.Equal(thereAfter, input.ShiftLeftClicks);
    }

    // A Blizzard rains for four seconds: laid from four before the soonest they can come, one that goes off at once not before they are announced.
    [Theory]
    [InlineData(4, 6, false)]
    [InlineData(4, 4, true)]
    [InlineData(4, -2, true)]
    [InlineData(0, -2, false)]
    public void What_stays_on_the_ground_is_laid_so_that_it_is_there_as_they_come(int stays, int comesIn, bool laid) =>
        Assert.Equal(laid, AreaPrecast.StaysUntil(TimeSpan.FromSeconds(stays), TimeSpan.FromSeconds(comesIn)));

    // Laid before the Ancients' altar is touched: all five, fewer once the monsters are there, and none by a build that lays no traps.
    [Theory]
    [InlineData(CombatKind.Trapper, 99, 5)]
    [InlineData(CombatKind.Trapper, 2, 2)]
    [InlineData(CombatKind.Ranged, 99, 0)]
    public async Task A_trapper_lays_their_traps_where_the_monsters_are_about_to_come(CombatKind kind, int thereAfter, int laid)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (SkillId.LightningSentry, 1)) with { Class = CharacterClass.Assassin };
        var at = f.Roles.Character.Position;
        var input = new Clicks();
        var generic = Profiles.Generic(CharacterClass.Assassin);
        var profile = generic with { Style = generic.Style with { Kind = kind }, Skills = generic.Skills with { Attacks = [SkillId.LightningSentry] } };
        var ahead = new TrapsAhead(f.Reader, f.Roles.Heart, f.Roles, f.Mana,
            new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), new CharacterProfileProvider([profile]), new D2Dotnet.Automation.Steps.Routines.StepScope());
        Assert.Equal(laid > 0, await ahead.LayAsync(new Point(at.X + 6, at.Y), "by the altar", () => input.RightClicks >= thereAfter));
        Assert.Equal(laid, input.RightClicks);
    }

    [Theory]
    [InlineData(CharacterClass.Assassin, SkillId.MindBlast)]
    [InlineData(CharacterClass.Barbarian, SkillId.WarCry)]
    public async Task A_crowd_at_arms_length_is_stunned_once_and_again_only_as_the_stun_runs_out(CharacterClass characterClass, SkillId skill)
    {
        async Task<TacticResult> Fight(int about, MonsterType type = MonsterType.Normal, bool hard = false, params StateId[] on)
        {
            var f = new Fixture();
            f.Roles.Character = With(f, (skill, 1)) with { Class = characterClass };
            if (hard)
                f.Monsters.HitHard(Foe(1, f.Roles.Character.Position).Class);
            var profile = Profiles.Generic(characterClass) with { CrowdStun = new BuffSpec(skill, StateId.Stunned) };
            var at = f.Roles.Character.Position;
            for (var i = 0; i < about; i++)
                f.World.Monsters.Add(Foe((uint)i + 1, new Point(at.X + 2, at.Y + i - 1), type: type) with { States = on });
            var tactic = new StunTheCrowd(f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
                new CharacterProfileProvider([profile]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
            var context = f.Context(f.World.Monsters[0]);
            // (Before a portal home: held when stunned now or already, not when nobody hems them in.)
            Assert.Equal((hard || about >= StunTheCrowd.Crowd) && type == MonsterType.Normal && on.Length > 0, on.Length > 0 && await tactic.HoldAsync(f.Roles.Character));
            var first = await tactic.TryAsync(context);
            Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
            // (On the way home, those come up since the last cast are held by another at once: run4487 03:16:51, 30 December 2026.)
            await f.Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "Test");
            Assert.Equal((hard || about >= StunTheCrowd.Crowd) && type == MonsterType.Normal, await tactic.HoldAsync(f.Roles.Character));
            return first;
        }

        Assert.Equal(TacticResult.Handled, await Fight(3));
        Assert.Equal(TacticResult.Pass, await Fight(2));
        Assert.Equal(TacticResult.Pass, await Fight(3, MonsterType.Champion)); // (no stun holds one)
        Assert.Equal(TacticResult.Pass, await Fight(3, on: StateId.Stunned));
        Assert.Equal(TacticResult.Pass, await Fight(3, MonsterType.Unique));
        // (One whose blows take a tenth of their life is a crowd alone, a leader no stun holds: run4476 00:50:14, 30 December 2026.)
        Assert.Equal(TacticResult.Handled, await Fight(1, hard: true));
        Assert.Equal(TacticResult.Pass, await Fight(1, hard: true, on: StateId.Stunned));
        Assert.Equal(TacticResult.Pass, await Fight(1, MonsterType.Unique, hard: true));
    }

    // (Beside a unique Urdar, chilled to 35 % of their pace, 88 % to 50 % of Kessra's life in one blow; run4505 08:53:30, 30 December 2026.)
    [GoldenTheory] // (how fast an Urdar comes is in the game's tables)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Unique, 35, 2, false, true)]
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Champion, 35, 2, false, true)]
    [InlineData(CharacterClass.Barbarian, SkillId.WarCry, MonsterType.Unique, 35, 2, false, true)] // (any build with such a skill)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Normal, 35, 2, false, false)] // (the stun's)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Unique, 35, 9, false, false)] // (not beside them)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Unique, 35, 7, false, false)]
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Unique, 35, 7, true, true)] // (beside them before the next cast is over: run4511 10:20:05, the same day)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Unique, 300, 2, false, false)] // (walked away from)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.Unique, 35, 7, true, false, MonsterId.DarkArcher2)] // (it shoots, and does not come up: run4529 17:46:07, the same day)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, MonsterType.SuperUnique, 35, 2, false, false, MonsterId.AncientBarbarian3)] // (no blow moves it: run4531 18:08:50, the same day)
    public async Task The_strong_that_cannot_be_walked_away_from_is_thrown_back(CharacterClass characterClass, SkillId skill, MonsterType type, int pace, int off, bool comes, bool thrown, MonsterId kind = MonsterId.Urdar)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (skill, 1)) with { Class = characterClass };
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.VelocityPercent), new Stat(StatId.VelocityPercent, pace)]) };
        var at = f.Roles.Character.Position;
        f.World.Monsters.Add(Foe(1, new Point(at.X + off, at.Y), kind, type) with { Mode = comes ? 2u : 1u });
        f.Monsters.HitHard(f.World.Monsters[0].Class);
        var profiles = new CharacterProfileProvider([Profiles.Generic(characterClass) with { PushAside = skill }]);
        var push = new PushAside(f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock), profiles, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter)) { StandsFirm = f.Monsters.StandsFirm };
        var trapsWork = false;
        var tactic = new ThrowTheStrongBack(f.Monsters, push, f.Clock, f.Lines) { TrapsWork = (_, _) => trapsWork };
        var context = f.Context(f.World.Monsters[0]);
        Assert.Equal(thrown ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context)); // (an attack between two throws)
        trapsWork = true;
        Assert.Equal(thrown ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context)); // (none lost with the traps at work)
        for (var i = 0u; i < StunTheCrowd.Crowd; i++)
            f.World.Monsters.Add(Foe(10 + i, new Point(at.X - 3, at.Y + (int)i), MonsterId.Zombie));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context)); // (eleven throws at a leader while its guards struck on: run4527 17:29:58, the same day)
        f.World.Monsters.RemoveRange(1, StunTheCrowd.Crowd);
        f.World.Monsters.Add(Foe(2, new Point(at.X - 7, at.Y), MonsterId.Urdar, MonsterType.Champion));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context)); // (nine throws in turn at a pack of them and no attack: run4509 09:24:11, the same day)
        await f.Clock.DelayAsync(TimeSpan.FromSeconds(2), "Test");
        Assert.Equal(thrown ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
    }

    // (Fourteen Ghosts and Dark Archers threw a trap Assassin off the Countess's floor four times, Cloak of Shadows learned and never cast: run4419 10:24:27, 29 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Assassin, SkillId.CloakOfShadows, StateId.Cloaked)]
    [InlineData(CharacterClass.Necromancer, SkillId.DimVision, StateId.DimVision)]
    public async Task Many_that_shoot_or_come_from_afar_are_blinded_once_while_it_lasts(CharacterClass characterClass, SkillId skill, StateId blinded)
    {
        async Task<TacticResult> Fight(int about, int off = 12, MonsterType type = MonsterType.Normal, params StateId[] on)
        {
            var f = new Fixture();
            f.Roles.Character = With(f, (skill, 1)) with { Class = characterClass };
            var profile = Profiles.Generic(characterClass) with { CrowdBlind = new BuffSpec(skill, blinded) };
            var at = f.Roles.Character.Position;
            for (var i = 0; i < about; i++)
                f.World.Monsters.Add(Foe((uint)i + 1, new Point(at.X + off, at.Y + i - 1), type: type) with { States = on });
            var tactic = new BlindTheCrowd(f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
                new CharacterProfileProvider([profile]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
            var context = f.Context(f.World.Monsters[0]);
            // (One who goes away from them has those at arm's length blinded too: they do not come after.)
            Assert.Equal(about >= BlindTheCrowd.Crowd && type != MonsterType.Champion && on.Length == 0, tactic.IsWanted(f.Roles.Character, goingOn: true));
            // (Seen ahead on a run, they count from some steps further off: 25 away, beyond its reach; run4523 16:14:39, 30 December 2026.)
            Assert.Equal(tactic.IsWanted(f.Roles.Character, goingOn: true), tactic.IsWantedSoon(f.Roles.Character, f.World.Monsters));
            var first = await tactic.TryAsync(context);
            Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
            Assert.False(first == TacticResult.Handled && tactic.IsWantedSoon(f.Roles.Character, f.World.Monsters)); // just cast
            return first;
        }

        Assert.Equal(TacticResult.Handled, await Fight(4));
        Assert.Equal(TacticResult.Handled, await Fight(4, type: MonsterType.Minion));
        Assert.Equal(TacticResult.Pass, await Fight(3));
        Assert.Equal(TacticResult.Pass, await Fight(4, off: 2)); // at arm's length they strike blind too
        Assert.Equal(TacticResult.Pass, await Fight(4, type: MonsterType.Champion));
        Assert.Equal(TacticResult.Pass, await Fight(4, on: blinded));
    }

    [Theory]
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, 1, true)]
    [InlineData(CharacterClass.Sorceress, SkillId.Telekinesis, 1, true)] // (whichever class has one)
    [InlineData(CharacterClass.Assassin, SkillId.PsychicHammer, 0, false)] // not learned
    [InlineData(CharacterClass.Assassin, null, 1, false)]
    public async Task One_that_stands_in_the_way_is_thrown_back_by_who_has_the_skill(CharacterClass characterClass, SkillId? skill, int points, bool thrown)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, points > 0 ? [(skill ?? SkillId.PsychicHammer, points)] : []) with { Class = characterClass };
        var input = new Clicks();
        var push = new PushAside(f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock),
            new CharacterProfileProvider([Profiles.Generic(characterClass) with { PushAside = skill }]), new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter));
        var at = f.Roles.Character.Position;
        Assert.Equal(thrown, await push.TryAsync(f.Roles.Character, Foe(1, new Point(at.X + 3, at.Y))));
        Assert.Equal(thrown ? 1 : 0, input.RightClicks);
    }

    // (Five rings and two Bone Spears in fifteen seconds among 18 in the Frozen River, none killed; run4606 17:20:39-17:20:53, 31 December 2026.)
    [GoldenFact]
    public async Task With_no_corpse_to_blow_up_an_attack_goes_between_two_rings()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.CorpseExplosion, 6), (SkillId.BonePrison, 20)) with { Class = CharacterClass.Necromancer };
        var at = f.Roles.Character.Position;
        for (var i = 0; i < 6; i++)
            f.World.Monsters.Add(Foe((uint)(10 + i), new Point(at.X + 14, at.Y + (i - 3) * 5), MonsterId.DoomKnight, type: MonsterType.Minion, life: Monster.FullLife) with { Mode = 1 });
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock);
        var walls = new WallThePack(f.Monsters, f.Mana, cast, new CharacterProfileProvider([Profiles.Generic(CharacterClass.Necromancer) with { PackWall = SkillId.BonePrison }]), f.Clock,
            new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        var fight = f.Context(f.World.Monsters[0]);
        Assert.Equal(TacticResult.Pass, await new CorpsesFirst(new CorpseExplosionFollowUp(f.Reader, f.Monsters, f.Mana, cast), f.Clock) { Walls = walls }.TryAsync(fight));

        Assert.Equal(TacticResult.Handled, await walls.TryAsync(fight));
        await f.Clock.DelayAsync(WallThePack.Every, "Test");
        Assert.Equal(TacticResult.Pass, await walls.TryAsync(fight)); // the attack's turn
        fight.Session.Attacks++;
        Assert.Equal(TacticResult.Handled, await walls.TryAsync(fight));
        await f.Clock.DelayAsync(WallThePack.Every * 3, "Test"); // none could be made meanwhile
        Assert.Equal(TacticResult.Handled, await walls.TryAsync(fight));
    }

    // (Seven Minions of Destruction at their side within 3 s, and twenty points in Bone Prison never cast: run4118 22:51:04, 25 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Necromancer, SkillId.BonePrison)]
    [InlineData(CharacterClass.Druid, SkillId.Fissure)] // (whichever class has a wall)
    public async Task A_named_pack_running_up_is_walled_in_one_after_the_other(CharacterClass characterClass, SkillId skill)
    {
        var f = new Fixture();
        f.Roles.Character = With(f, (skill, 1)) with { Class = characterClass };
        var profile = Profiles.Generic(characterClass) with { PackWall = skill };
        var at = f.Roles.Character.Position;
        var input = new Clicks();
        var tactic = new WallThePack(f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock),
            new CharacterProfileProvider([profile]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        async Task<TacticResult> After(params (int Off, int Aside, MonsterType Type)[] foes)
        {
            f.World.Monsters.Clear();
            f.World.Monsters.AddRange(foes.Select((o, i) => Foe((uint)i + 1, new Point(at.X + o.Off, at.Y + o.Aside), type: o.Type)));
            await f.Clock.DelayAsync(WallThePack.Every, "Test");
            return await tactic.TryAsync(f.Context(f.World.Monsters[0]));
        }

        var minion = MonsterType.Minion;
        Assert.Equal(TacticResult.Pass, await After((6, 0, minion), (7, 0, minion))); // two are no pack
        Assert.Equal(TacticResult.Pass, await After((6, 0, MonsterType.Normal), (7, 0, MonsterType.Normal), (8, 0, MonsterType.Normal)));
        Assert.Equal(TacticResult.Pass, await After((2, 0, minion), (2, 1, minion), (2, -1, minion))); // at arm's length the ring holds the character too
        Assert.Equal(TacticResult.Handled, await After((6, 0, minion), (7, 0, minion), (6, 8, minion)));
        Assert.Equal(TacticResult.Handled, await After((6, 0, minion), (7, 0, minion), (6, 8, minion))); // the one beside the first ring
        Assert.Equal(TacticResult.Pass, await After((6, 0, minion), (7, 0, minion), (6, 8, minion))); // all held
        Assert.Equal(2, input.RightClicks);
        Assert.Equal(TacticResult.Handled, await After((6, 0, minion), (6, -5, minion), (6, 8, minion))); // one broke out
    }

    // (Bone Prison round a Fallen 6 off, 2 off as it stood, closed round Osmund as well: run4562 02:17:17, 31 December 2026.)
    [GoldenTheory]
    [InlineData(6, false)]
    [InlineData(12, true)]
    public async Task One_that_will_be_beside_them_as_the_ring_stands_is_not_walled_in(int off, bool walled)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.BonePrison, 1)) with { Class = CharacterClass.Necromancer };
        var at = f.Roles.Character.Position;
        for (var i = 0; i < WallThePack.Pack; i++)
            f.World.Monsters.Add(Foe((uint)i + 1, new Point(at.X + off, at.Y + i), MonsterId.Fallen, MonsterType.Minion));
        var tactic = new WallThePack(f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            new CharacterProfileProvider([Profiles.Generic(CharacterClass.Necromancer) with { PackWall = SkillId.BonePrison }]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        Assert.Equal(walled ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
    }

    // (A Doom Knight held 17 off got a second ring 3 s later; run4597 14:48:44, 31 December 2026.)
    [GoldenTheory]
    [InlineData(17, 11, 11, false)] // caught on its way, and held there
    [InlineData(17, 17, 17, false)]
    [InlineData(17, 15, 10, true)] // it broke out
    public async Task One_caught_as_it_ran_up_gets_no_second_ring_while_it_is_held(int off, int caught, int later, bool again)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.KnownAct = new() { Levels = f.Roles.KnownAct!.Levels, Difficulty = Difficulty.Hell };
        f.Roles.Character = With(f, (SkillId.BonePrison, 1)) with { Class = CharacterClass.Necromancer, Area = AreaId.OuterSteppes };
        var at = f.Roles.Character.Position;
        var tactic = new WallThePack(f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            new CharacterProfileProvider([Profiles.Generic(CharacterClass.Necromancer) with { PackWall = SkillId.BonePrison }]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines);
        async Task<TacticResult> At(int x)
        {
            f.World.Monsters.Clear();
            f.World.Monsters.AddRange(Enumerable.Range(0, WallThePack.Pack).Select(i => Foe((uint)i + 1, new Point(at.X + x, at.Y + i), MonsterId.DoomKnight, MonsterType.Minion, life: Monster.FullLife) with { Mode = 2 }));
            var said = await tactic.TryAsync(f.Context(f.World.Monsters[0]));
            await f.Clock.DelayAsync(WallThePack.Every, "Test");
            return said;
        }

        Assert.Equal(TacticResult.Handled, await At(off));
        Assert.Equal(TacticResult.Pass, await At(caught));
        Assert.Equal(again ? TacticResult.Handled : TacticResult.Pass, await At(later));
    }

    // (Venom Lords took 3,500 of Osmund's life in Hell's Act IV, and none was walled in: run4584-4585, 31 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.VenomLord, 2, 7, 8, true)] // breathing its fire, it stands
    [InlineData(MonsterId.VenomLord, 2, 7, 2, false)] // running up: it would be beside them as the ring stands
    [InlineData(MonsterId.VenomLord, 1, 7, 8, false)]
    [InlineData(MonsterId.DoomKnight, 2, 13, 2, true)]
    [InlineData(MonsterId.PitLord, 1, 20, 2, true)] // it outruns the character
    [InlineData(MonsterId.DoomKnight, 1, 13, 1, false)] // standing where it is
    [InlineData(MonsterId.Fallen, 3, 13, 2, false)]
    [InlineData(MonsterId.DarkArcher, 3, 13, 4, false)] // (stands off and shoots over it)
    public async Task Ordinary_ones_that_strike_hard_are_walled_in_too(MonsterId who, int count, int off, uint mode, bool walled)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.KnownAct = new() { Levels = f.Roles.KnownAct!.Levels, Difficulty = Difficulty.Hell };
        f.Roles.Character = With(f, (SkillId.BonePrison, 1)) with { Class = CharacterClass.Necromancer, Area = AreaId.OuterSteppes };
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.MaxLife), new Stat(StatId.MaxLife, 980)]) };
        var at = f.Roles.Character.Position;
        for (var i = 0; i < count; i++)
            f.World.Monsters.Add(Foe((uint)i + 1, new Point(at.X + off, at.Y + i), who, life: Monster.FullLife) with { Mode = mode });
        var tactic = new WallThePack(f.Monsters, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), new Clicks(), f.Clock),
            new CharacterProfileProvider([Profiles.Generic(CharacterClass.Necromancer) with { PackWall = SkillId.BonePrison }]), f.Clock, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter), f.Lines)
            { Shooters = new Shooters(new MonsterStrength(GoldenGame.Install!.Data), GoldenGame.Install!.Data, f.Roles) };
        Assert.Equal(walled ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
    }

    // ---- Static Field ----

    [GoldenFact]
    public void Static_Field_takes_a_quarter_of_the_life_round_them_down_to_the_difficulty_s_floor()
    {
        var data = GoldenGame.Install!.Data;
        var share = ShareOfLife.Of(data, SkillId.StaticField)!;
        Assert.Equal(new ShareOfLife(25, 5, 1, Element.Lightning), share);
        Assert.Equal((0, 5, 10), (share.ReachAt(0), share.ReachAt(1), share.ReachAt(6)));
        Assert.Null(ShareOfLife.Of(data, SkillId.FireBall));
        Assert.Equal([0, 33, 50], new[] { Difficulty.Normal, Difficulty.Nightmare, Difficulty.Hell }.Select(d => ShareOfLife.Floor(data, d)));
    }

    private static (LifeShare Share, Clicks Input) ShareOf(Fixture f, Difficulty difficulty = Difficulty.Nightmare, MonsterMotionTracker? motion = null)
    {
        f.Roles.KnownAct = new() { Levels = f.Roles.KnownAct!.Levels, Difficulty = difficulty };
        f.Roles.Character = With(f, (SkillId.StaticField, 6), (SkillId.FireBall, 20));
        var input = new Clicks();
        input.OnCast = () => f.Roles.Character = f.Roles.Character with
        {
            Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Mana), new Stat(StatId.Mana, f.Roles.Character.GetStat(StatId.Mana)!.Value - 9)]),
        };
        var (attack, _) = AttackOf(f);
        var monsters = new MonsterQueries(f.Reader, f.Data, f.Roles, new Lazy<IHurtCheck>(() => attack));
        var blast = new CrowdBlast(f.Reader, monsters, motion ?? new MonsterMotionTracker(f.Clock.Time), f.Roles.Heart, f.Mana, new AnyKey(), AttackRoles.Keys(), new FakeAim(), input, f.Clock,
            new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits), logger: f.Lines);
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock);
        return (new LifeShare(f.Data, monsters, f.Roles, f.Mana, new SkillOnTarget(f.Data, monsters, () => difficulty), cast, blast, CharacterProfileProvider.Default, f.Reporter, f.Clock, logger: f.Lines), input);
    }

    [GoldenTheory]
    [InlineData(1, 10, 100, 100, MonsterType.SuperUnique, Difficulty.Nightmare, true)] // the Grand Vizier in their reach
    [InlineData(1, 8, 0, 100, MonsterType.SuperUnique, Difficulty.Nightmare, true)] // a boss at full life their Fire Ball burns: a share of their life is more
    [InlineData(1, 10, 50, 100, MonsterType.Unique, Difficulty.Nightmare, true)] // a boss the character can hurt too
    [InlineData(1, 11, 100, 100, MonsterType.SuperUnique, Difficulty.Nightmare, false)] // out of it: never walked up to
    [InlineData(1, 8, 100, 43, MonsterType.SuperUnique, Difficulty.Nightmare, true)] // down to the floor
    [InlineData(1, 8, 100, 34, MonsterType.SuperUnique, Difficulty.Nightmare, false)] // at the floor
    [InlineData(1, 8, 100, 55, MonsterType.SuperUnique, Difficulty.Hell, true)]
    [InlineData(1, 8, 100, 51, MonsterType.SuperUnique, Difficulty.Hell, false)] // Hell's is higher
    [InlineData(1, 8, 100, 55, MonsterType.SuperUnique, Difficulty.Nightmare, true)]
    [InlineData(3, 8, 100, 100, MonsterType.Normal, Difficulty.Nightmare, true)] // three Doom Knights
    [InlineData(2, 8, 100, 100, MonsterType.Normal, Difficulty.Nightmare, true)] // two their fire cannot hurt: anything beats nothing
    [InlineData(3, 8, 0, 50, MonsterType.Normal, Difficulty.Nightmare, false)] // a pack near the floor their Fire Ball burns
    [InlineData(3, 8, 20, 100, MonsterType.Normal, Difficulty.Nightmare, false)] // a pack their fire burns
    public void It_is_cast_only_when_it_takes_more_each_second_than_their_best_other_attack(int count, int off, int fire, int life, MonsterType type, Difficulty difficulty, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        for (var i = 0; i < count; i++)
            f.World.Monsters.Add(Resisting((uint)(i + 1), new Point(100 + off, 100), fire, lifePercent: life, type: type));
        Assert.Equal(cast ? count : 0, ShareOf(f, difficulty).Share.Worth(f.Roles.Character).Count);
    }

    [GoldenFact]
    public async Task It_is_the_tick_s_cast_after_the_steps_back_and_is_let_be_when_it_takes_nothing()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var vizier = Resisting(1, new Point(109, 100), fire: 125, lifePercent: 100, type: MonsterType.SuperUnique);
        f.World.Monsters.Add(vizier);
        var (share, input) = ShareOf(f);
        var tactic = new ShareOfLifeCast(share, f.Clock);
        Assert.InRange(tactic.Order, 1301, 1349); // after Kite, before the one at arm's length is attacked
        var context = f.Context(vizier);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Equal((1, 1), (context.Session.Attacks, input.RightClicks));
        // Their life falls: on with it.
        f.World.Monsters[0] = Resisting(1, vizier.Position, fire: 125, lifePercent: 94, type: MonsterType.SuperUnique);
        Assert.True(await share.CastAsync(f.Roles.Character));
        // Nothing off them by that one and the next: it is let be for a while.
        Assert.True(await share.CastAsync(f.Roles.Character));
        Assert.False(await share.CastAsync(f.Roles.Character));
        Assert.Contains(f.Lines.Lines, l => l.EndsWith("let be for 20 s.", StringComparison.Ordinal));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(21));
        Assert.True(await share.CastAsync(f.Roles.Character));
    }

    // (The mages round Baal's mummy, the mummy out of its reach: run4286 00:18:59, 28 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.BaalSubjectMummy, false)]
    [InlineData(MonsterId.DoomKnight, true)]
    public async Task With_one_that_raises_the_others_the_target_the_others_get_no_cast_of_it(MonsterId target, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        for (var i = 0u; i < 3; i++)
            f.World.Monsters.Add(Resisting(i + 1, new Point(108, 100), fire: 100, lifePercent: 100));
        var far = Foe(9, new Point(118, 100), target);
        f.World.Monsters.Add(far);
        var (share, input) = ShareOf(f);
        await new ShareOfLifeCast(share, f.Clock) { Monsters = f.Monsters }.TryAsync(f.Context(far));
        Assert.Equal(cast ? 1 : 0, input.RightClicks);
    }

    // (A Hell Witch behind a pillar, eight casts aimed at it that hurt those beside it: run4071 08:05:16, 25 December 2026.)
    [GoldenFact]
    public async Task One_it_takes_nothing_off_is_let_be_though_it_hurts_the_others()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var behind = Resisting(1, new Point(106, 100), fire: 0, cold: 0, lifePercent: 100, type: MonsterType.SuperUnique);
        f.World.Monsters.Add(behind);
        f.World.Monsters.Add(Resisting(2, new Point(100, 106), fire: 0, lifePercent: 100, type: MonsterType.SuperUnique));
        var (share, input) = ShareOf(f);
        var (spend, life) = (input.OnCast!, 100);
        input.OnCast = () =>
        {
            spend();
            life -= 5;
            f.World.Monsters[1] = Resisting(2, new Point(100, 106), fire: 0, lifePercent: life, type: MonsterType.SuperUnique);
        };
        Assert.NotNull(share.ReachFor(f.Roles.Character, behind));
        Assert.True(await share.CastAsync(f.Roles.Character));
        Assert.True(await share.CastAsync(f.Roles.Character));
        Assert.Null(share.ReachFor(f.Roles.Character, behind));
        Assert.Equal(new UnitId(2), Assert.Single(share.Worth(f.Roles.Character)).Id);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(21));
        Assert.NotNull(share.ReachFor(f.Roles.Character, behind));
    }

    // (Seventeen Static Fields and six Blizzards in 27 s among the High Council of Hell, none killed: run4221 05:04:41, 27 December 2026.)
    [GoldenTheory]
    [InlineData(0, 1)]
    [InlineData(120, 0)] // (immune to it: the share alone)
    public async Task A_Blizzard_that_is_ready_goes_before_the_share_which_fills_the_wait_for_the_next(int cold, int blizzards)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        for (var i = 0; i < 3; i++)
            f.World.Monsters.Add(Resisting((uint)(i + 1), new Point(108, 100 + i), fire: 120, cold: cold, lifePercent: 100, type: MonsterType.Unique));
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var (share, input) = ShareOf(f, Difficulty.Nightmare, motion);
        f.Roles.Character = With(f, (SkillId.StaticField, 6), (SkillId.Blizzard, 20));
        input.OnCast = () => f.Roles.Character = f.Roles.Character with
        {
            Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Mana), new Stat(StatId.Mana, f.Roles.Character.GetStat(StatId.Mana)!.Value - 60)]),
        };
        for (var i = 0; i < 3; i++)
        {
            motion.Read(f.World.Monsters);
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(200));
        }

        Assert.True(await share.CastAsync(f.Roles.Character));
        Assert.Equal(blizzards, f.Lines.Lines.Count(l => l.Contains("Cast as Blizzard", StringComparison.Ordinal)));
        Assert.True(await share.CastAsync(f.Roles.Character));
        Assert.Equal(blizzards, f.Lines.Lines.Count(l => l.Contains("Cast as Blizzard", StringComparison.Ordinal)));
        Assert.Contains(f.Lines.Lines, l => l.Contains("Cast as StaticField", StringComparison.Ordinal));
    }

    // (Beside Lister's pack, two casts given up on as they began, and the spell let be: run4011 16:05:12, 24 December 2026.)
    [GoldenFact]
    public async Task A_cast_begun_as_the_character_reels_from_a_blow_is_waited_for()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Resisting(1, new Point(109, 100), fire: 125, lifePercent: 100, type: MonsterType.SuperUnique));
        var (share, input) = ShareOf(f);
        var (spend, began) = (input.OnCast!, f.Clock.Time.GetUtcNow());
        f.Roles.Character = f.Roles.Character with { Mode = 4 };
        input.OnCast = () =>
        {
            var gone = f.Clock.Time.GetUtcNow() - began;
            if (gone >= TimeSpan.FromMilliseconds(400))
                f.Roles.Character = f.Roles.Character with { Mode = 10 };
            if (gone >= TimeSpan.FromMilliseconds(700))
                spend();
        };
        Assert.True(await share.CastAsync(f.Roles.Character));
    }

    // (A champion Arach at 24 %, "dies of what is on its way", 3 off and striking: run4421 10:58:12, 29 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Assassin, SkillId.LightningSentry, false)] // a trap shoots when and at whom it likes
    [InlineData(CharacterClass.Sorceress, SkillId.FireBall, true)]
    public void A_trap_yet_to_be_laid_finishes_nobody_off(CharacterClass who, SkillId skill, bool finished)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = Resisting(1, new Point(103, 100), fire: 0, lifePercent: 1, type: MonsterType.Champion);
        f.World.Monsters.Add(boss);
        f.Roles.Character = With(f, (skill, 20)) with { Class = who };
        var nearly = new NearlyDead(new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Normal), f.Mana, CharacterProfileProvider.Default, f.Clock);
        Assert.Equal(finished, nearly.ByDirectCasts(f.Roles.Character, boss));
    }

    // (Diablo at 10 %, the mana for the last Fire Balls spent on a hop away: run4004 14:09:19, 24 December 2026.)
    [GoldenTheory]
    [InlineData(1, 100, 200, true)]
    [InlineData(1, 40, 200, false)] // hurt: away first
    [InlineData(1, 100, 3, false)] // not the mana for the casts
    [InlineData(100, 100, 200, false)] // far from dead
    public async Task A_boss_the_next_casts_kill_is_not_moved_away_from(int bossLife, int life, int mana, bool finished)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = Resisting(1, new Point(105, 100), fire: 0, lifePercent: bossLife, type: MonsterType.Unique) with { Class = MonsterId.Diablo };
        f.World.Monsters.Add(boss);
        f.Roles.Character = With(f, (SkillId.FireBall, 20));
        var most = f.Roles.Character.GetStat(StatId.MaxLife)!.Value;
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id is not (StatId.Life or StatId.Mana)),
            new Stat(StatId.Life, most * life / 100), new Stat(StatId.Mana, mana)]) };
        var nearly = new NearlyDead(new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Normal), f.Mana, CharacterProfileProvider.Default, f.Clock);
        Assert.Equal(finished, nearly.Is(f.Roles.Character, boss));
        Assert.Equal(bossLife == 1 && mana > 3, nearly.ByDirectCasts(f.Roles.Character, boss)); // (however hurt: no Meteor at it then)
        await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { NearlyDead = nearly.Is }.TryAsync(f.Context(boss));
        Assert.Equal(finished ? 0 : 1, f.Movement.Moves.Count);
    }

    // (Wyand Voidbringer at 17 % stepped away from beside another of the High Council, at 64 % three seconds later: run4583 10:22:42, 31 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.CouncilMember3, true)]
    [InlineData(MonsterId.Zombie, false)]
    public void One_that_would_be_healed_is_finished_from_further_off(MonsterId beside, bool further)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(2, new Point(110, 100), beside, life: Monster.FullLife));
        f.Roles.Character = With(f, (SkillId.FireBall, 20));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id is not StatId.Mana), new Stat(StatId.Mana, 5000)]) };
        var nearly = new NearlyDead(new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Nightmare), f.Mana, CharacterProfileProvider.Default, f.Clock);
        Monster At(int percent) => Resisting(1, new Point(105, 100), fire: 0, lifePercent: percent, type: MonsterType.SuperUnique) with { Class = MonsterId.CouncilMember2 };
        Assert.True(nearly.Is(f.Roles.Character, At(1)));
        Assert.False(nearly.Is(f.Roles.Character, At(100)));
        Assert.Equal(further, Enumerable.Range(1, 99).Any(p => nearly.Is(f.Roles.Character, At(p)) && !nearly.ByDirectCasts(f.Roles.Character, At(p))));
    }

    // (Korlic alone: 54 hops in 96 s and the Meteors down where it no longer was; run4266 16:30:22, 27 December 2026.)
    [GoldenTheory]
    [InlineData(100, 1.5, false, true)]
    [InlineData(100, 1.5, false, false, 20)] // it comes down where the boss will not be
    [InlineData(100, 0.2, false, false)] // it has only just left their hands: away first
    [InlineData(100, 1.5, true, false)] // another at them too
    [InlineData(40, 1.5, false, false)] // hurt
    public async Task A_boss_alone_is_waited_for_under_a_Meteor_that_is_about_to_land(int life, double since, bool another, bool stays, int off = 0)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = Resisting(1, new Point(105, 100), fire: 70, lifePercent: 46, type: MonsterType.Unique) with { Class = MonsterId.AncientBarbarian3 };
        f.World.Monsters.Add(boss);
        if (another)
            f.World.Monsters.Add(Resisting(2, new Point(108, 100), fire: 0));
        f.Roles.Character = With(f, (SkillId.Meteor, 20));
        var most = f.Roles.Character.GetStat(StatId.MaxLife)!.Value;
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Life), new Stat(StatId.Life, most * life / 100)]) };
        var casts = new SkillCooldowns(f.Clock.Time);
        casts.Cast(SkillId.Meteor, new Point(f.Roles.Character.Position.X, f.Roles.Character.Position.Y + off));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(since));

        var falling = new BlastAboutToLand(f.Monsters, casts, new D2Dotnet.Automation.Survival.VitalsHistory(), f.Clock);
        await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { NearlyDead = falling.On }.TryAsync(f.Context(boss));

        Assert.Equal(stays ? 0 : 1, f.Movement.Moves.Count);
    }

    // (Thirty Meteors on Korlic's way to the character while it stood 14 off and struck the mercenary: run4274 19:57:01-19:57:45, 27 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_boss_busy_with_another_gets_the_Meteor_where_it_stands(bool stands)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        (f.Movement.Blink, f.Movement.Kind) = (true, MobilityKind.Blink);
        Monster At(int off) => Resisting(1, new Point(100 + off, 100), fire: 70, lifePercent: 46, type: MonsterType.SuperUnique) with { Class = MonsterId.AncientBarbarian3 };
        f.Roles.Character = With(f, (SkillId.Meteor, 20), (SkillId.FireBolt, 1));
        var input = new Clicks();
        input.OnCast = () => f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Mana), new Stat(StatId.Mana, f.Roles.Character.GetStat(StatId.Mana)!.Value - 27)]) };
        var casts = new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits);
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var blast = new CrowdBlast(f.Reader, f.Monsters, motion, f.Roles.Heart, f.Mana, new AnyKey(), AttackRoles.Keys(), new FakeAim(), input, f.Clock, casts, logger: f.Lines);
        var lure = new LureUnderTheBlast(f.Monsters, new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Normal), casts, f.Mana, blast, f.Movement, new D2Dotnet.Automation.Survival.VitalsHistory(), f.Clock, new()) { Motion = motion };
        for (var look = 0; look < 6; look++)
        {
            var boss = At(stands ? 14 : 34 - (4 * look));
            f.World.Monsters.Clear();
            f.World.Monsters.Add(boss);
            motion.Read([boss]);
            await lure.TryAsync(f.Context(boss));
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(0.45));
        }

        Assert.Equal(stands, casts.Landing(TimeSpan.FromSeconds(3)).Any(b => b.At.DistanceTo(new Point(114, 100)) <= 1));
        if (stands)
            Assert.Empty(f.Movement.Moves);
    }

    // (37 hops, 23 Fire Balls and 6 Meteors in 66 s at Korlic, immune to cold: 4 % of its life; run4267 17:39:35, 27 December 2026.)
    [GoldenTheory]
    [InlineData(38, null, false, SkillId.FireBolt, 0, true)] // so far off that it runs up as the Meteor lands
    [InlineData(5, null, false, SkillId.FireBolt, 1, false)] // beside them: far off first
    [InlineData(5, 1.0, false, SkillId.FireBolt, 0, false)] // one comes down on it in a moment: the character stays
    [InlineData(5, null, true, SkillId.FireBolt, 0, false)] // another at them too
    [InlineData(38, null, false, SkillId.Blizzard, 0, false)] // hurt by another skill of theirs as well
    public async Task A_boss_alone_that_only_a_Meteor_hurts_is_lured_under_it(int off, double? cast, bool another, SkillId other, int hops, bool meteor)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        (f.Movement.Blink, f.Movement.Kind) = (true, MobilityKind.Blink);
        var boss = Resisting(1, new Point(100 + off, 100), fire: 70, lifePercent: 46, type: MonsterType.SuperUnique) with { Class = MonsterId.AncientBarbarian3 };
        f.World.Monsters.Add(boss);
        if (another)
            f.World.Monsters.Add(Resisting(2, new Point(108, 100), fire: 0));
        f.Roles.Character = With(f, (SkillId.Meteor, 20), (other, other == SkillId.Blizzard ? 20 : 1));
        var input = new Clicks();
        input.OnCast = () => f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Mana), new Stat(StatId.Mana, f.Roles.Character.GetStat(StatId.Mana)!.Value - 27)]) };
        var casts = new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits);
        if (cast is { } since)
        {
            casts.Cast(SkillId.Meteor, f.Roles.Character.Position);
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(since));
        }

        var blast = new CrowdBlast(f.Reader, f.Monsters, new MonsterMotionTracker(f.Clock.Time), f.Roles.Heart, f.Mana, new AnyKey(), AttackRoles.Keys(), new FakeAim(), input, f.Clock, casts, logger: f.Lines);
        var lure = new LureUnderTheBlast(f.Monsters, new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Normal), casts, f.Mana, blast, f.Movement, new D2Dotnet.Automation.Survival.VitalsHistory(), f.Clock, new());
        var result = await lure.TryAsync(f.Context(boss));

        Assert.Equal(another || other == SkillId.Blizzard ? TacticResult.Pass : TacticResult.Handled, result);
        Assert.Equal(hops, f.Movement.Moves.Count);
        Assert.Equal(meteor, cast is null && casts.Landing(TimeSpan.FromSeconds(3)).Count == 1);
        if (hops > 0)
            Assert.True(f.Movement.Moves[0].To.DistanceTo(boss.Position) >= 20);
    }

    // (Hopped away from the deaths of Venom Lords at 60 % life, 24 times in 25 s: run4045 00:40:21, 25 December 2026.)
    [GoldenTheory]
    [InlineData(1, true)]
    [InlineData(55, false)] // several casts from dead: shot at
    public async Task Only_one_the_next_cast_may_kill_is_hopped_away_from_for_the_nova_of_its_death(int bossLife, bool dodged)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var cold = Resisting(1, new Point(105, 100), fire: 0, lifePercent: bossLife, type: MonsterType.Unique) with { Class = MonsterId.Diablo, Mods = [(int)MonsterMod.ColdEnchanted] };
        f.World.Monsters.Add(cold);
        f.Movement.Blink = true;
        f.Roles.Character = With(f, (SkillId.FireBall, 20));
        var nearly = new NearlyDead(new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Normal), f.Mana, CharacterProfileProvider.Default, f.Clock);
        var dodge = new DeathNovaDodge(f.Monsters, f.Data.Missiles.Values, f.Movement, f.Reporter) { NextCastKills = (me, m) => nearly.ByTheNextCast(me, m, 0) };

        await dodge.TryAsync(f.Context(cold));

        Assert.Equal(dodged ? 1 : 0, f.Movement.Moves.Count);
        // What is on its way counts, and one of which nothing is known is dodged by its life alone.
        Assert.True(nearly.ByTheNextCast(f.Roles.Character, cold, 1e9));
        await new DeathNovaDodge(f.Monsters, f.Data.Missiles.Values, f.Movement, f.Reporter) { NextCastKills = (_, _) => null }.TryAsync(f.Context(cold));
        Assert.Equal(dodged ? 2 : 1, f.Movement.Moves.Count);
    }

    // (Six hops in eight seconds from one of the High Council at 43 %, not a cast between: run4228 06:27:22, 27 December 2026.)
    [GoldenFact]
    public void A_blast_yet_to_be_cast_is_no_reason_to_step_out_of_a_death_nova_and_one_on_its_way_is()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var cold = Resisting(1, new Point(105, 100), fire: 0, lifePercent: 40, type: MonsterType.Unique) with { Class = MonsterId.CouncilMember, Mods = [(int)MonsterMod.ColdEnchanted] };
        f.Roles.Character = With(f, (SkillId.Blizzard, 25), (SkillId.IceBlast, 1));
        var damage = new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Normal);
        var nearly = new NearlyDead(damage, f.Mana, CharacterProfileProvider.Default, f.Clock);
        var blizzard = damage.DamageTo(f.Roles.Character, SkillId.Blizzard, cold);
        var left = damage.LifeLeft(f.Roles.Character, cold)!.Value;
        Assert.InRange(left, 1, 1.5 * blizzard);
        Assert.False(nearly.ByTheNextCast(f.Roles.Character, cold, 0));
        Assert.True(nearly.ByTheNextCast(f.Roles.Character, cold, blizzard));
    }

    // (Toorc Icefist, fire and cold immune: thirty hops away from a death nobody was about to cause, run4232 07:48:30, 27 December 2026.)
    [GoldenFact]
    public async Task One_that_nothing_of_the_character_s_hurts_is_not_hopped_away_from_for_its_death()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var cold = Resisting(1, new Point(105, 100), fire: 120, lifePercent: 40, type: MonsterType.Unique) with { Class = MonsterId.CouncilMember, Mods = [(int)MonsterMod.ColdEnchanted] };
        f.World.Monsters.Add(cold);
        f.Movement.Blink = true;
        f.Roles.Character = With(f, (SkillId.FireBall, 20));
        var nearly = new NearlyDead(new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Normal), f.Mana, CharacterProfileProvider.Default, f.Clock);
        Assert.False(nearly.ByTheNextCast(f.Roles.Character, cold, 0));
        await new DeathNovaDodge(f.Monsters, f.Data.Missiles.Values, f.Movement, f.Reporter) { NextCastKills = (me, m) => nearly.ByTheNextCast(me, m, 0) }.TryAsync(f.Context(cold));
        Assert.Empty(f.Movement.Moves);
    }

    // (Eleven steps from a Dark Hunter at 3 % life that kept up with them, and not a trap laid: run4415 09:49:44, 29 December 2026.)
    [GoldenTheory]
    [InlineData(false, 1, 2)]
    [InlineData(true, 2, 3)] // a teleport leaves it behind each time
    public async Task On_foot_a_cast_comes_between_two_steps_out_of_a_death_nova(bool blink, int withoutACast, int afterACast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = blink;
        var cold = Resisting(1, new Point(105, 100), fire: 0, lifePercent: 3, type: MonsterType.Champion) with { Mods = [(int)MonsterMod.ColdEnchanted] };
        f.World.Monsters.Add(cold);
        var dodge = new DeathNovaDodge(f.Monsters, f.Data.Missiles.Values, f.Movement, f.Reporter);
        var context = f.Context(cold);

        await dodge.TryAsync(context);
        await dodge.TryAsync(context);
        Assert.Equal(withoutACast, f.Movement.Moves.Count);

        context.Session.Attacks++;
        await dodge.TryAsync(context);
        Assert.Equal(afterACast, f.Movement.Moves.Count);
    }

    // (Ten seconds of running from one Fallen of Baal's first wave: run4092 13:15:28-13:15:49, 25 December 2026.)
    [GoldenTheory]
    [InlineData(20, true)]
    [InlineData(7, false)] // a Tornado: from beyond the nova it reaches nothing
    public async Task One_who_casts_from_close_by_does_not_run_from_a_death_nova(int reach, bool dodged)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var cold = Resisting(1, new Point(105, 100), fire: 0, lifePercent: 1, type: MonsterType.Minion) with { Mods = [(int)MonsterMod.ColdEnchanted] };
        f.World.Monsters.Add(cold);
        await new DeathNovaDodge(f.Monsters, f.Data.Missiles.Values, f.Movement, f.Reporter).TryAsync(f.Context(cold, reach: reach));
        Assert.Equal(dodged ? 1 : 0, f.Movement.Moves.Count);
    }

    // (Diablo within 7 of them five times in 27 s, and each time a hop away instead: run4002 13:40:20-13:40:47, 24 December 2026.)
    [GoldenTheory]
    [InlineData(100, 5, 1, 100, true)]
    [InlineData(100, 5, 1, 50, false)] // hurt: away first
    [InlineData(60, 5, 1, 90, false)] // a third of their life lost within a second: away first
    [InlineData(100, 16, 1, 100, false)] // out of its reach: never walked up to
    [InlineData(100, 5, 4, 100, false)] // among a pack: out of it first
    public async Task A_boss_beside_them_loses_a_share_of_its_life_before_the_character_hops_away(int life, int off, int about, int before, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = Resisting(1, new Point(100 + off, 100), fire: 33, lifePercent: 100, type: MonsterType.Unique) with { Class = MonsterId.Diablo };
        f.World.Monsters.Add(boss);
        for (var i = 1; i < about; i++)
            f.World.Monsters.Add(Resisting((uint)(i + 1), new Point(100, 100 + i + 1), fire: 0, lifePercent: 100, type: MonsterType.Normal));
        var (share, input) = ShareOf(f);
        var now = f.Clock.Time.GetUtcNow().UtcDateTime;
        var most = f.Roles.Character.GetStat(StatId.MaxLife)!.Value;
        var left = Math.Min(life, before);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Life), new Stat(StatId.Life, most * left / 100)]) };
        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        vitals.Add(now - TimeSpan.FromSeconds(1), Math.Max(life, before));
        if (before == 50)
            vitals.Clear();
        var tactic = new ShareOfABossFirst(share, f.Monsters, f.Clock) { Vitals = vitals };
        Assert.True(tactic.Order < 550, "before the hop out of a pack and the hop away from a boss");
        // Never within its blows under a curse that multiplies them (run4218 04:32:13-15).
        var well = f.Roles.Character;
        f.Roles.Character = well with { States = [.. well.States, StateId.AmplifyDamage] };
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(boss)));
        f.Roles.Character = well;
        Assert.Equal(cast ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(boss)));
        Assert.Equal(cast ? 1 : 0, input.RightClicks);
    }

    // (Ismail Vilehand 2 off and one of the guard 3 off, no curse yet as the cast began: 80 % to 11 % in two seconds; run4223 05:57:19, 27 December 2026.)
    [GoldenTheory]
    [InlineData(3, false)] // one of the guard at arm's length: away first
    [InlineData(12, true)] // the guard still a way off
    public async Task No_share_of_a_boss_is_taken_with_one_of_its_guard_striking_too(int off, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Area = AreaId.Travincal };
        var boss = Resisting(1, new Point(105, 100), fire: 33, lifePercent: 100, type: MonsterType.SuperUnique) with { Class = MonsterId.Diablo };
        f.World.Monsters.Add(boss);
        f.World.Monsters.Add(Foe(2, new Point(100, 100 + off), MonsterId.CouncilMember, type: MonsterType.Minion));
        var (share, _) = ShareOf(f);
        var tactic = new ShareOfABossFirst(share, f.Monsters, f.Clock);
        Assert.Equal(cast ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(boss)));
    }

    // (Toorc Icefist alone, no curse: 95 % to 34 % within two seconds; run4233 08:06:17, 27 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.CouncilMember, 5, false)]
    [InlineData(MonsterId.Diablo, 5, true)] // an act's boss: a sixth of its life is worth the blow
    [InlineData(MonsterId.AncientBarbarian3, 5, false)] // no blow by the tables: it swings the weapon it carries
    public async Task No_share_is_taken_within_the_blows_of_a_unique_that_strikes_hard(MonsterId kind, int off, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Area = AreaId.Travincal };
        var boss = Resisting(1, new Point(100 + off, 100), fire: 33, lifePercent: 100, type: MonsterType.SuperUnique) with { Class = kind };
        f.World.Monsters.Add(boss);
        var (share, _) = ShareOf(f);
        Assert.Equal(cast ? TacticResult.Handled : TacticResult.Pass, await new ShareOfABossFirst(share, f.Monsters, f.Clock).TryAsync(f.Context(boss)));
    }

    // (Eleven of Baal's cold mages, none within 8: 78 % to dead within 1.5 s of two casts; run4281 22:36:16, 27 December 2026.)
    [GoldenTheory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task No_share_is_taken_with_three_shooting_from_out_of_arm_s_length(int mages, bool cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Area = AreaId.ThroneOfDestruction };
        Assert.True(GoldenGame.Install!.Data.Monsters.Find(MonsterId.BaalColdMage)!.CastsCold);
        var boss = Resisting(1, new Point(105, 100), fire: 33, lifePercent: 100, type: MonsterType.SuperUnique) with { Class = MonsterId.Diablo };
        f.World.Monsters.Add(boss);
        for (var i = 0; i < mages; i++)
            f.World.Monsters.Add(Foe((uint)(2 + i), new Point(110, 98 + 2 * i), MonsterId.BaalColdMage));
        var (share, _) = ShareOf(f);
        var shooters = new Shooters(new MonsterStrength(GoldenGame.Install!.Data), GoldenGame.Install!.Data, new ThreatAssessmentTests.Acts(Difficulty.Hell));
        Assert.Equal(cast ? TacticResult.Handled : TacticResult.Pass,
            await new ShareOfABossFirst(share, f.Monsters, f.Clock) { Shooters = shooters }.TryAsync(f.Context(boss)));
    }

    // (Two dozen Undead Soul Killers in Baal's throne room in Hell: run4282 22:54:26, 27 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.UndeadSoulKiller2, true)]
    [InlineData(MonsterId.BaalColdMage, false)]
    public void The_blast_of_one_that_blows_up_is_weighed_against_the_character_s_life(MonsterId kind, bool half)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.KnownAct = new() { Levels = f.Roles.KnownAct!.Levels, Difficulty = Difficulty.Hell };
        f.Roles.Character = f.Roles.Character with { Area = AreaId.ThroneOfDestruction, Stats = new StatList([new Stat(StatId.MaxLife, 1025)]) };
        Assert.Equal(half, f.Monsters.BlastTakesHalf(f.Roles.Character, Foe(1, new Point(105, 100), kind)));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.MaxLife, 100_000)]) };
        Assert.False(f.Monsters.BlastTakesHalf(f.Roles.Character, Foe(1, new Point(105, 100), kind)));
    }

    // (Four Dark Lords in Baal's throne room in Hell, none dead in five minutes: run4282 22:58:55-23:03:44, 27 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.DarkLord2, 6, true)]
    [InlineData(MonsterId.DarkLord2, 60, false)]
    [InlineData(MonsterId.BaalColdMage, 20, false)]
    public void One_that_heals_back_a_third_of_what_the_best_attack_takes_is_told(MonsterId kind, int fireBall, bool heals)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.KnownAct = new() { Levels = f.Roles.KnownAct!.Levels, Difficulty = Difficulty.Hell };
        f.Roles.Character = With(f, (SkillId.FireBall, fireBall)) with { Area = AreaId.ThroneOfDestruction };
        var on = new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Hell);
        Assert.Equal(heals, on.HealsItBack(f.Roles.Character, Foe(1, new Point(105, 100), kind), [SkillId.FireBall, SkillId.Meteor]));
        Assert.Equal(kind == MonsterId.DarkLord2, f.Monsters.HealsFast(Foe(1, new Point(105, 100), kind)));
    }

    // (Two of the High Council left for one another at 58 and 30 %, each healed by the rest: run4581 09:20:17-09:20:42, 31 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.CouncilMember2, 10, true)]
    [InlineData(MonsterId.CouncilMember2, 40, false)] // too far off to heal it
    [InlineData(MonsterId.Heirophant, 10, true)]
    [InlineData(MonsterId.Zealot, 10, false)]
    public void One_beside_a_healer_has_its_life_back_soon(MonsterId beside, int off, bool heals)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var member = Foe(1, new Point(105, 100), MonsterId.CouncilMember2, life: Monster.FullLife / 3);
        f.World.Monsters.Add(member);
        f.World.Monsters.Add(Foe(2, new Point(105 + off, 100), beside, life: Monster.FullLife));
        Assert.False(f.Monsters.HealsFast(member));
        Assert.Equal(heals, f.Monsters.HealsBack(member));
    }

    [Fact]
    public void A_kind_that_has_landed_a_hard_blow_strikes_hard_from_then_on()
    {
        var f = new Fixture();
        Assert.False(f.Monsters.StrikesHard(f.Roles.Character, Foe(1, new Point(105, 100), MonsterId.Zombie)));
        f.Monsters.HitHard(MonsterId.Zombie);
        Assert.True(f.Monsters.StrikesHard(f.Roles.Character, Foe(1, new Point(105, 100), MonsterId.Zombie)));
        Assert.False(f.Monsters.StrikesHard(f.Roles.Character, Foe(2, new Point(105, 100), MonsterId.Skeleton)));
    }

    // (One of the High Council of Hell left at 17 % for a Zealot and healed to 67 % a minute later; run4223 05:50:38, 27 December 2026.)
    [GoldenTheory]
    [InlineData(17, MonsterType.Minion, true)]
    [InlineData(70, MonsterType.Minion, false)]
    [InlineData(17, MonsterType.Normal, false)] // a priest of the crowd is no boss's guard
    public void A_badly_wounded_healer_of_a_bosss_guard_is_finished(int life, MonsterType type, bool finished)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        Assert.Equal(finished, f.Monsters.WoundedHealer(Foe(1, new Point(110, 100), MonsterId.CouncilMember, type: type, life: Monster.FullLife * life / 100)));
    }

    [GoldenFact]
    public async Task What_the_cast_takes_is_measured_from_their_life_before_it_even_when_the_game_shows_it_at_once()
    {
        // (run2782: the game had taken the share by the time their mana was spent; read then, 20 of 53 casts "took nothing".)
        var f = new Fixture(GoldenGame.Install!.Data);
        var knight = Resisting(1, new Point(103, 100), fire: 125, lifePercent: 74, type: MonsterType.SuperUnique);
        f.World.Monsters.Add(knight);
        var (share, input) = ShareOf(f);
        var spend = input.OnCast;
        input.OnCast = () =>
        {
            spend?.Invoke();
            f.World.Monsters[0] = Resisting(1, knight.Position, fire: 125, lifePercent: 59, type: MonsterType.SuperUnique);
        };
        Assert.True(await share.CastAsync(f.Roles.Character));
        Assert.Contains(f.Lines.Lines, l => l.Contains("StaticField landed", StringComparison.Ordinal) && l.Contains("74% to 59%", StringComparison.Ordinal));
    }

    [GoldenFact]
    public async Task Beside_their_mercenary_at_a_boss_immune_to_them_the_character_takes_a_share_of_their_life()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Resisting(1, new Point(110, 100), fire: 125, type: MonsterType.SuperUnique));
        f.World.Monsters.Add(Foe(3, new Point(111, 100), kind: MonsterId.Guard, life: 32_768));
        var (share, input) = ShareOf(f);
        f.Roles.Unhurt.Add(new UnitId(1));
        var started = f.Now;
        f.Clock.OnWait = () =>
        {
            if (f.Now - started > TimeSpan.FromSeconds(3))
                f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        var fight = new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), CharacterProfileProvider.Default, f.Reporter, f.Clock) { Share = share };
        Assert.True(await fight.FightAsync(m => m.Id.Value == 1, "Grand Vizier of Chaos"));
        Assert.True(input.RightClicks > 0);
    }

    // ---- Two elements ----

    private static SkillTableAttack TwoElements(Fixture f, int coldMastery = 10, CharacterProfile? build = null, ShotsInFlight? shots = null)
    {
        f.Monsters.Pierce = new ResistancePierce(new(() => new SkillDamage(f.Data)));
        f.Roles.Character = With(f, (SkillId.FrozenOrb, 20), (SkillId.ColdMastery, coldMastery), (SkillId.FireBall, 20), (SkillId.FireBolt, 12), (SkillId.FireMastery, 1), (SkillId.IceBolt, 1));
        return new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), new Clicks(),
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([build ?? Profiles.OrbFireSorceress]))
        { Damage = new(() => new SkillDamage(f.Data)), Shots = shots };
    }

    // (A new Necromancer's wand gives Raise Skeleton, which hurts nothing: the wand is swung instead, run3890, 23 December 2026.)
    [GoldenTheory]
    [InlineData(SkillId.RaiseSkeleton, true)]
    [InlineData(SkillId.FireBolt, false)]
    public void Without_a_skill_of_the_build_the_right_button_is_used_only_for_an_attack(SkillId right, bool swings)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (right, 1)) with { RightSkill = right };
        var attack = new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), new Clicks(),
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([Profiles.BoneNecro]));
        Assert.Equal(swings, attack.Melees(f.Roles.Character, Resisting(1, new Point(103, 100), 0, 0)));
    }

    [GoldenTheory]
    [InlineData(100, 20, SkillId.FrozenOrb)] // a Doom Knight
    [InlineData(80, 0, SkillId.FrozenOrb)] // a Venom Lord: hurt by both, far more by the cold
    [InlineData(60, 180, SkillId.FireBall)] // Lord De Seis in Hell
    [InlineData(-100, 94, SkillId.FireBall, 1)] // hurt by both, and little pierced yet: far more by the fire, though the Orb is first in the table
    public void Of_two_elements_the_character_casts_the_one_that_does_more_to_the_target(int fire, int cold, SkillId cast, int coldMastery = 10)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = TwoElements(f, coldMastery);
        var target = Resisting(1, new Point(112, 100), fire, cold, type: MonsterType.Champion);
        Assert.Equal(cast, attack.Choose(f.Roles.Character, target));
        Assert.True(attack.CanHurt(f.Roles.Character, target));
        // In a pack the same.
        f.World.Monsters.AddRange([target, Resisting(2, new Point(113, 100), fire, cold), Resisting(3, new Point(112, 101), fire, cold)]);
        Assert.Equal(cast, attack.Choose(f.Roles.Character, target));
    }

    [GoldenFact]
    public void While_the_Orb_cools_down_the_character_casts_the_other_or_waits_for_it_at_an_immune()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = TwoElements(f);
        attack.Casts.Cast(SkillId.FrozenOrb);
        Assert.Equal(SkillId.FireBall, attack.Choose(f.Roles.Character, Resisting(1, new Point(112, 100), fire: 80, type: MonsterType.Champion)));
        var immune = Resisting(2, new Point(112, 100), fire: 100, type: MonsterType.Champion);
        // (At one immune to fire, the cold the character has besides: an Ice Bolt while the Orb cools down, never their staff.)
        Assert.Equal(SkillId.IceBolt, attack.Choose(f.Roles.Character, immune));
        Assert.False(attack.Melees(f.Roles.Character, immune));
        // (Back in less than a cast: the character waits for the Orb.)
        f.Clock.Fake.Advance(attack.Casts.CooldownOf(SkillId.FrozenOrb) - TimeSpan.FromMilliseconds(40));
        Assert.Equal(SkillId.FrozenOrb, attack.Choose(f.Roles.Character, immune));
    }

    // (The guides' Sorceress: Blizzard, then Glacial Spike while it cools down; the first point in Meteor waits for more, unless the cold does nothing.)
    [GoldenTheory]
    [InlineData(1, 0, false, SkillId.Blizzard)]
    [InlineData(1, 0, true, SkillId.GlacialSpike)]
    [InlineData(1, 130, false, SkillId.Meteor)]
    public void The_Blizzard_build_casts_what_does_the_most(int meteor, int cold, bool cooling, SkillId cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = TwoElements(f, build: Profiles.BlizzardSorceress);
        f.Roles.Character = With(f, (SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.IceBlast, 7), (SkillId.IceBolt, 1), (SkillId.ColdMastery, 3), (SkillId.Meteor, meteor), (SkillId.FireBall, 1), (SkillId.FireBolt, 1));
        if (cooling)
            attack.Casts.Cast(SkillId.Blizzard);
        var target = Resisting(1, new Point(112, 100), 0, cold, type: MonsterType.Champion);
        Assert.Equal(cast, attack.Choose(f.Roles.Character, target));
        f.World.Monsters.AddRange([target, Resisting(2, new Point(113, 100), 0, cold), Resisting(3, new Point(112, 101), 0, cold)]);
        Assert.Equal(cast, attack.Choose(f.Roles.Character, target));
    }

    // (Three points in Meteor beside a Blizzard of 20, at Hell's Huntresses, and at a cold enchanted Radament: run4195, 26 December 2026.)
    [GoldenTheory]
    [InlineData(3, 130, false)]
    [InlineData(20, 130, true)]
    [InlineData(3, 60, true)]
    public void A_skill_of_a_few_points_beside_the_builds_best_makes_nothing_a_monster_to_fight(int meteor, int cold, bool hurts)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = TwoElements(f, build: Profiles.BlizzardSorceress);
        f.Roles.Character = With(f, (SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.IceBlast, 7), (SkillId.IceBolt, 1), (SkillId.ColdMastery, 3), (SkillId.Meteor, meteor), (SkillId.FireBall, 1), (SkillId.FireBolt, 1));
        Assert.Equal(hurts, attack.CanHurt(f.Roles.Character, Resisting(1, new Point(112, 100), 0, cold)));
        Assert.True(attack.CanHurt(f.Roles.Character, Resisting(1, new Point(112, 100), 0, cold, type: MonsterType.SuperUnique)));
        Assert.Equal(hurts, attack.CanHurt(f.Roles.Character, Resisting(1, new Point(112, 100), 0, cold, type: MonsterType.Unique)));
    }

    [GoldenFact]
    public void What_a_monster_resists_is_that_of_the_attack_that_hurts_it_most()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var venomLord = Resisting(1, new Point(112, 100), fire: 80, cold: 0);
        Assert.Equal(-65, TwoElements(f).Resisted(f.Roles.Character, venomLord)); // (its 0 of cold, less their Cold Mastery)
        // (A point of Ice Bolt on the way to another skill is no attack.)
        f.Roles.Character = With(f, (SkillId.FireBall, 20), (SkillId.IceBolt, 1));
        Assert.Equal(80, AttackOf(f).Attack.Resisted(f.Roles.Character, venomLord));
    }

    // (Fissure's 2.0 s by the table, refused up to 2.5 s after the cast with the state still on, run3884, 23 December 2026.)
    [GoldenTheory]
    [InlineData(SkillId.Fissure)]
    [InlineData(SkillId.Meteor)]
    public void A_skill_cools_until_the_game_says_it_no_longer_does(SkillId skill)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var shown = true;
        var casts = new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits) { StateShown = () => shown };
        Assert.False(casts.Cooling(skill)); // (another skill's)
        casts.Cast(skill);
        f.Clock.Fake.Advance(casts.CooldownOf(skill) + TimeSpan.FromMilliseconds(400));
        Assert.True(casts.Cooling(skill));
        shown = false;
        Assert.False(casts.Cooling(skill));
        // Kept on by another skill, it holds this one back for a second at the most.
        shown = true;
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
        Assert.False(casts.Cooling(skill));
    }

    // (The Smith, run4076 09:00:41, 25 December 2026: Firestorm cast 0.7 s before counted as cooling by Fissure's state, and Fissure was clicked on 13 times.)
    [GoldenFact]
    public void The_games_one_sign_of_cooling_is_not_taken_for_a_skill_while_another_explains_it()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var casts = new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits) { StateShown = () => true };
        casts.Cast(SkillId.Firestorm);
        casts.Cast(SkillId.Fissure);
        f.Clock.Fake.Advance(casts.CooldownOf(SkillId.Firestorm) + TimeSpan.FromMilliseconds(100));
        Assert.True(casts.Cooling(SkillId.Fissure));
        Assert.False(casts.Cooling(SkillId.Firestorm));
        // Both over by the table: whose it is shows once the game has refused one of them.
        f.Clock.Fake.Advance(casts.CooldownOf(SkillId.Fissure) - casts.CooldownOf(SkillId.Firestorm));
        casts.Cast(SkillId.Firestorm);
        f.Clock.Fake.Advance(casts.CooldownOf(SkillId.Firestorm) + TimeSpan.FromMilliseconds(100));
        Assert.True(casts.Cooling(SkillId.Firestorm));
        casts.Refused(SkillId.Fissure, TimeSpan.FromMilliseconds(600));
        Assert.False(casts.Cooling(SkillId.Firestorm));
    }

    // (Blood Raven, run4074 08:32:37-08:32:49, 25 December 2026: Fissure clicked on for 0.9 s at a time with Firestorm ready.)
    [GoldenFact]
    public void One_cooling_is_not_clicked_on_because_another_is_nearly_back_nor_when_the_game_refused_it()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (attack, _) = Druid(f, (SkillId.Fissure, 19), (SkillId.Firestorm, 14), (SkillId.MoltenBoulder, 2));
        var target = Foe(1, new Point(110, 100), type: MonsterType.Champion);
        attack.Casts.Cast(SkillId.MoltenBoulder);
        f.Clock.Fake.Advance(attack.Casts.CooldownOf(SkillId.MoltenBoulder) - TimeSpan.FromMilliseconds(100));
        attack.Casts.Cast(SkillId.Fissure);
        Assert.Equal(SkillId.Firestorm, attack.Choose(f.Roles.Character, target));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(SkillId.Fissure, attack.Choose(f.Roles.Character, target));
        // Refused all the same: another for the time of a cast, and then it is tried again.
        attack.Casts.Refused(SkillId.Fissure, TimeSpan.FromMilliseconds(600));
        Assert.Equal(SkillId.Firestorm, attack.Choose(f.Roles.Character, target));
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(700));
        Assert.Equal(SkillId.Fissure, attack.Choose(f.Roles.Character, target));
        // A whole burst for nothing at one spot: another there, until the target or the character is elsewhere, or ten seconds on.
        attack.Casts.RefusedFrom(SkillId.Fissure, f.Roles.Character.Position, target.Position);
        Assert.Equal(SkillId.Firestorm, attack.Choose(f.Roles.Character, target));
        Assert.Equal(SkillId.Fissure, attack.Choose(f.Roles.Character, target with { Position = new Point(110, 104) }));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(SkillId.Fissure, attack.Choose(f.Roles.Character, target));
    }

    // ---- An attack kept for the immune ----

    // (The Grand Vizier of Chaos and six Storm Casters, immune to a Druid's fire, run3871, 22 December 2026.)
    private static (SkillTableAttack Attack, Clicks Input) Druid(Fixture f, params (SkillId, int)[] skills)
    {
        f.Roles.Character = With(f, skills) with { Class = CharacterClass.Druid };
        var input = new Clicks();
        return (new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), input,
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([Profiles.WindDruid])), input);
    }

    [GoldenFact]
    public void One_point_in_Arctic_Blast_is_cast_at_what_fire_does_not_hurt_and_at_nothing_else()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (attack, _) = Druid(f, (SkillId.Fissure, 12), (SkillId.Firestorm, 12), (SkillId.MoltenBoulder, 2), (SkillId.ArcticBlast, 1));
        var (immune, other) = (Resisting(1, new Point(110, 100), fire: 125), Resisting(2, new Point(110, 100), fire: 0));
        Assert.Equal(SkillId.ArcticBlast, attack.Choose(f.Roles.Character, immune));
        Assert.True(attack.CanHurt(f.Roles.Character, immune));
        Assert.NotEqual(SkillId.ArcticBlast, attack.Choose(f.Roles.Character, other));
        Assert.NotEqual(SkillId.ArcticBlast, attack.Choose(f.Roles.Character));
        var (without, _) = Druid(f, (SkillId.Fissure, 12), (SkillId.Firestorm, 12));
        Assert.False(without.CanHurt(f.Roles.Character, immune));
    }

    // (A Storm Caster eight steps out over the lava, fought four times for nothing: run4502 08:19:13-08:20:25, 30 December 2026.)
    [GoldenTheory]
    [InlineData(109, true)] // on the floor
    [InlineData(112, false)] // two steps off it: 21 thrown at the floor beside one for nothing, run4515 13:08:08-13:08:19
    [InlineData(118, false)]
    public void What_hovers_off_the_floor_is_not_hurt_by_a_thrown_bomb(int x, bool hurt)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.LightningSentry, 20), (SkillId.FireBlast, 8)) with { Class = CharacterClass.Assassin };
        var target = Foe(1, new Point(x, 100)) with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.LightningResist, 110)]) };
        var lava = new Point(118, 100);
        f.Roles.GridHere().Block(lava, radius: 8);
        var attack = new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), new Clicks(),
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([Profiles.Trapsin])) { Grid = f.Roles };
        Assert.Equal(hurt, attack.CanHurt(f.Roles.Character, target));
        // (Out there or not yet anywhere, it is no monster immune to them: the Grand Vizier of Chaos, weighed before the seal; run4505 08:43:24, 30 December 2026.)
        var monsters = new MonsterQueries(f.Reader, GoldenGame.Install!.Data, f.Roles, new Lazy<IHurtCheck>(() => attack));
        Assert.Equal((!hurt, false, false), (monsters.IsImmune(f.Roles.Character, target), monsters.IsImmuneAnywhere(f.Roles.Character, target), monsters.IsImmuneEveryGame(f.Roles.Character, target)));
        Assert.True(attack.CanHurt(f.Roles.Character, target with { Position = default }));
    }

    // (Fourteen mercenaries lost to the Scarabs of Hell's Maggot Lair, no trap of theirs hurting one: run4425-4434, 29 December 2026.)
    [GoldenTheory]
    [InlineData(8, 110, 0, true)]
    [InlineData(1, 110, 0, false)] // a point is no attack
    [InlineData(8, 110, 100, false)] // immune to that too
    [InlineData(8, 0, 0, false)] // the traps' own
    public async Task A_trapper_throws_the_attack_kept_for_what_is_immune_to_the_traps_and_lays_none_there(int points, int lightning, int fire, bool thrown)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f, (SkillId.LightningSentry, 20), (SkillId.FireBlast, points)) with { Class = CharacterClass.Assassin };
        var target = Foe(1, new Point(109, 100)) with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.LightningResist, lightning), new Stat(StatId.FireResist, fire)]) };
        f.World.Monsters.Add(target);
        var input = new Clicks();
        var profiles = new CharacterProfileProvider([Profiles.Trapsin]);
        var attack = new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), input,
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: profiles);
        Assert.Equal(thrown ? SkillId.FireBlast : null, attack.Choose(f.Roles.Character, target));
        Assert.Equal(thrown || lightning < 95, attack.CanHurt(f.Roles.Character, target));
        var traps = new LayTraps(f.Reader, f.Mana, new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), input, f.Clock), f.Clock, f.Reporter, f.Lines, profiles)
            { Monsters = new MonsterQueries(f.Reader, GoldenGame.Install!.Data, f.Roles, new Lazy<IHurtCheck>(() => attack)) };
        Assert.Equal(thrown ? TacticResult.Pass : TacticResult.Handled, await traps.TryAsync(f.Context(target)));
        if (!thrown)
            return;
        // (One beside it that they do hurt: laid for that one first, and not again while those are in the air; run4457 20:31:33, 29 December 2026.)
        f.World.Monsters.Add(Foe(2, new Point(108, 102)) with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100)]) });
        // (And before the character steps off the target's own lightning; the same day 21:27:14.)
        var before = new TrapThoseAbout(traps);
        Assert.Equal(TacticResult.Handled, await before.TryAsync(f.Context(target)));
        Assert.Equal(TacticResult.Pass, await traps.TryAsync(f.Context(target)));
    }

    // (Brakka at Blood Raven, out of War Cry's mana with 56 Bashes' worth in a full pool and so no spare potions; run4145 04:40, 26 December 2026.)
    [GoldenFact]
    public void A_full_pool_is_reckoned_in_casts_of_the_main_attack_not_of_the_cheapest()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        Druid(f, (SkillId.WarCry, 6), (SkillId.Bash, 1), (SkillId.BattleCry, 13));
        var barbarian = f.Roles.Character with { Class = CharacterClass.Barbarian, Stats = new StatList([new Stat(StatId.Mana, 20), new Stat(StatId.MaxMana, 113), new Stat(StatId.Level, 35)]) };
        Assert.InRange(f.Mana.CastsOfAFullPool(barbarian) ?? 0, 5, 11);
    }

    // (80 s at 6 % mana at the Grand Vizier of Chaos, a Firestorm's 4 mana at hand and no fire hurting them; run3874, 22 December 2026.)
    [GoldenFact]
    public void The_casts_left_are_of_the_skills_that_hurt_those_near()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (attack, _) = Druid(f, (SkillId.Fissure, 12), (SkillId.Firestorm, 12), (SkillId.MoltenBoulder, 2), (SkillId.ArcticBlast, 1));
        var character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Mana, 9), new Stat(StatId.MaxMana, 104)]) };
        var (immune, other) = (Resisting(1, new Point(110, 100), fire: 125), Resisting(2, new Point(110, 100), fire: 0));
        Assert.True(attack.SkillHurts(character, SkillId.ArcticBlast, immune));
        Assert.False(attack.SkillHurts(character, SkillId.Firestorm, immune));
        Assert.Equal(2, f.Mana.CastsLeft(character));
        Assert.Equal(2, f.Mana.CastsLeft(character, s => attack.SkillHurts(character, s, other)));
        Assert.Equal(1, f.Mana.CastsLeft(character, s => attack.SkillHurts(character, s, immune)));
        // Nothing of theirs hurts any of them: counted as ever.
        Assert.Equal(2, f.Mana.CastsLeft(character, _ => false));
    }

    [GoldenFact]
    public async Task A_stream_is_held_for_the_burst_and_let_go_of()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var immune = Resisting(1, new Point(110, 100), fire: 125);
        f.World.Monsters.Add(immune);
        var (attack, input) = Druid(f, (SkillId.Fissure, 12), (SkillId.ArcticBlast, 1));
        await attack.AttackAsync(f.Roles.Character, immune);
        Assert.Equal((1, 1), input.Held);
        Assert.Equal(0, input.RightClicks);
    }

    // (Brakka at Radament: 12 War Crys in 11.2 s, clicked as a weapon's swing is; run4147 05:15:56, 26 December 2026.)
    [GoldenFact]
    public async Task A_cast_of_a_build_that_fights_hand_to_hand_is_held_too()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var target = Resisting(1, new Point(102, 100), fire: 0);
        f.World.Monsters.Add(target);
        f.Roles.Character = With(f, (SkillId.WarCry, 9), (SkillId.BattleCry, 14)) with { Class = CharacterClass.Barbarian, Stats = new StatList([new Stat(StatId.Mana, 100), new Stat(StatId.MaxMana, 100), new Stat(StatId.Life, 900), new Stat(StatId.MaxLife, 900), new Stat(StatId.Level, 35)]) };
        var input = new Clicks();
        var attack = new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), input,
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([Profiles.WarCryBarb]));
        Assert.Equal(SkillId.WarCry, attack.Choose(f.Roles.Character, target));
        await attack.AttackAsync(f.Roles.Character, target);
        Assert.Equal((1, 1), input.Held);
        Assert.Equal(0, input.RightClicks);
    }

    [GoldenTheory]
    [InlineData(SkillId.WarCry, true)]
    [InlineData(SkillId.Nova, true)]
    [InlineData(SkillId.Bash, false)]
    [InlineData(SkillId.Zeal, false)]
    [InlineData(SkillId.Jab, false)]
    public void The_table_says_which_skills_are_cast_and_which_are_swung(SkillId skill, bool cast) =>
        Assert.Equal(cast, GoldenGame.Install!.Data.SkillTraits.Find(skill)!.IsCast);

    [GoldenTheory]
    [InlineData(SkillId.ArcticBlast, true, 6)]
    [InlineData(SkillId.Inferno, true, 6)]
    [InlineData(SkillId.Fissure, false, 0)]
    public void The_table_says_which_skills_are_held(SkillId skill, bool held, int startMana)
    {
        var trait = GoldenGame.Install!.Data.SkillTraits.Find(skill)!;
        Assert.Equal((held, startMana), (trait.Held, trait.StartMana));
    }

    // (Duriel, 16 off after every hop and beside the character a second later: eight Blizzards took 1 % of their life; run4204, 27 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.Duriel, 16, 2, 104)] // charging: in front of the character
    [InlineData(MonsterId.Duriel, 16, 1, null)] // standing there: at them
    [InlineData(MonsterId.Duriel, 7, 2, null)] // under it either way
    [InlineData(MonsterId.Zombie, 16, 2, null)] // not here before most of it has rained
    [InlineData(MonsterId.UndeadSoulKiller, 20, 2, 111)] // blows up as it dies: where its burst does not reach the character
    [InlineData(MonsterId.UndeadSoulKiller, 14, 2, null)]
    public void A_storm_for_one_that_runs_up_to_them_falls_in_front_of_them(MonsterId kind, int off, uint mode, int? at)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = TwoElements(f);
        var target = Resisting(1, new Point(100 + off, 100), 0, 0) with { Class = kind, Mode = mode };
        f.World.Monsters.Add(target);
        Assert.Equal(at is { } x ? new Point(x, 100) : (Point?)null, attack.StormBefore(f.Roles.Character, target, GoldenGame.Install!.Data.SkillTraits.Find(SkillId.Blizzard)!.AtItsSpot));
    }

    // ---- Along the ground ----

    // A ledge (not to be walked on, though every arrow flies over it) between the character at (100, 100) and what stands at (110, 100).
    // (Run3870 19:52:08-26, 22 December 2026: 27 casts at a Storm Caster hovering behind one, the fires ending at the ledge.)
    private static (Fixture F, SkillTableAttack Attack, RangedPositioning Positioning) BehindALedge(CharacterProfile profile, params (SkillId, int)[] skills) =>
        BehindALedge(105, profile, skills);

    private static (Fixture F, SkillTableAttack Attack, RangedPositioning Positioning) BehindALedge(int ledge, CharacterProfile profile, params (SkillId, int)[] skills)
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            cells[y * 200 + ledge] = CollisionMap.BlockPlayer;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        grid.Overlay(new Rect(0, 0, 200, 200), cells); // (as the running game has it: a generated map's ledge is taken for a wall)
        var f = new Fixture(GoldenGame.Install!.Data, grid);
        f.Roles.Character = With(f, skills) with { Class = profile.Class };
        var profiles = new CharacterProfileProvider([profile]);
        var attack = new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), new Clicks(),
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: profiles) { Grid = f.Roles };
        var reach = new CastReach(profiles, () => f.Data.SkillTraits, () => attack);
        return (f, attack, new RangedPositioning(f.Hazards, f.Roles.Heart, f.Roles, f.Monsters) { Reach = reach });
    }

    // (Seven off to a wall from five that shoot, four Claw Vipers striking: run4143 04:02:40, 26 December 2026.)
    [Theory]
    [InlineData(2, 4, true)]
    [InlineData(2, 9, false)] // one alone at them
    [InlineData(9, 12, false)]
    public void Those_striking_at_arms_length_come_along_behind_the_wall(int first, int second, bool along) =>
        Assert.Equal(along, TakeCover.ComeAlong(new Point(100, 100), [Foe(1, new Point(100 + first, 100)), Foe(2, new Point(100, 100 + second))]));

    // (Four swings of the sceptre at one with nine about: run4142 03:33:13-18, 26 December 2026.)
    [GoldenTheory]
    [InlineData(0, false, null)] // alone, and the hammers pass it by: the weapon
    [InlineData(1, false, null)]
    [InlineData(2, false, SkillId.BlessedHammer)] // a crowd in the open
    [InlineData(2, true, null)] // every hammer ends at the wall
    public void One_the_hammers_pass_by_is_struck_with_the_weapon_only_without_a_crowd_in_the_open(int others, bool walled, SkillId? cast)
    {
        var (f, attack, _) = BehindALedge(walled ? 99 : 150, Profiles.Hammerdin, (SkillId.BlessedHammer, 20), (SkillId.Concentration, 5));
        var target = Foe(1, new Point(100, 103), type: MonsterType.Champion);
        f.World.Monsters.Add(target);
        for (var i = 0; i < others; i++)
            f.World.Monsters.Add(Foe((uint)(i + 2), new Point(106, 101 + i)));
        Assert.Equal(cast, attack.Choose(f.Roles.Character, target));
    }

    [GoldenFact]
    public void Over_a_ledge_a_Druid_casts_what_erupts_under_the_target_and_waits_for_it()
    {
        var (f, attack, positioning) = BehindALedge(Profiles.WindDruid, (SkillId.Fissure, 12), (SkillId.Firestorm, 12), (SkillId.MoltenBoulder, 2));
        var (over, near) = (Foe(1, new Point(110, 100), type: MonsterType.Champion), Foe(2, new Point(103, 100), type: MonsterType.Champion));
        Assert.Equal(SkillId.Fissure, attack.Choose(f.Roles.Character, over));
        attack.Casts.Cast(SkillId.Fissure);
        Assert.Equal(SkillId.Fissure, attack.Choose(f.Roles.Character, over));
        Assert.True(positioning.HasShot(f.Roles.Character, over, f.Roles.GridHere()));
        Assert.Equal(SkillId.Firestorm, attack.Choose(f.Roles.Character, near));
    }

    [GoldenFact]
    public void With_only_skills_along_the_ground_there_is_no_shot_over_a_ledge()
    {
        var (f, attack, positioning) = BehindALedge(Profiles.WindDruid, (SkillId.Firestorm, 12));
        var (over, near) = (Foe(1, new Point(107, 100)), Foe(2, new Point(103, 100)));
        Assert.Equal(SkillId.Firestorm, attack.Choose(f.Roles.Character, over));
        Assert.False(positioning.HasShot(f.Roles.Character, over, f.Roles.GridHere()));
        Assert.True(positioning.HasShot(f.Roles.Character, near, f.Roles.GridHere()));
    }

    [GoldenFact]
    public void A_ledge_stops_no_Fire_Ball()
    {
        var (f, _, positioning) = BehindALedge(Profiles.OrbFireSorceress, (SkillId.FireBall, 12));
        Assert.True(positioning.HasShot(f.Roles.Character, Foe(1, new Point(110, 100)), f.Roles.GridHere()));
    }

    [GoldenTheory]
    [InlineData(SkillId.Firestorm, true)]
    [InlineData(SkillId.MoltenBoulder, true)]
    [InlineData(SkillId.FlameWave, true)]
    [InlineData(SkillId.Fissure, false)]
    [InlineData(SkillId.FireWall, false)] // laid where it is aimed
    [InlineData(SkillId.FireBall, false)]
    [InlineData(SkillId.Tornado, false)]
    public void The_table_says_which_skills_run_along_the_ground(SkillId skill, bool along) =>
        Assert.Equal(along, GoldenGame.Install!.Data.SkillTraits.Find(skill)!.AlongTheGround);

    // (A Fire Blast's bomb and a Shock Web come to nothing on blocked ground: run4496 06:20:05, 30 December 2026.)
    [GoldenTheory]
    [InlineData(SkillId.FireBlast, true)]
    [InlineData(SkillId.ShockWeb, true)]
    [InlineData(SkillId.FireBall, false)]
    [InlineData(SkillId.Meteor, false)]
    [InlineData(SkillId.Firestorm, false)]
    [InlineData(SkillId.Tornado, false)]
    public void The_table_says_which_skills_go_off_on_the_ground_where_they_land(SkillId skill, bool lands) =>
        Assert.Equal(lands, GoldenGame.Install!.Data.SkillTraits.Find(skill)!.LandsOnGround);

    // (Eight Tornados at a Bone Mage 13 off, none hit: run4089 12:37:24, 25 December 2026.)
    [GoldenFact]
    public void A_Tornado_wanders_and_gets_to_none_past_its_range()
    {
        var traits = GoldenGame.Install!.Data.SkillTraits;
        Assert.True(traits.Find(SkillId.Tornado)!.Wanders);
        Assert.All(new[] { SkillId.FireBall, SkillId.Firestorm, SkillId.IceBolt }, s => Assert.False(traits.Find(s)!.Wanders));
        // (Nor counted on across lava, where a Fire Ball is: nine from 16 off came no nearer than 5, run4399 03:22:19, 29 December 2026.)
        var (f, _, positioning) = BehindALedge(Profiles.WindDruid, (SkillId.Tornado, 12));
        Assert.InRange(positioning.Reach!.Flight(f.Roles.Character, Foe(1, new Point(116, 100))), 1, Profiles.WindDruid.Style.CastRange + 1);
        // (At one that stands long it is cast from so near that most hit.)
        var ancient = Foe(2, new Point(110, 100)) with { Class = MonsterId.AncientBarbarian3, Type = MonsterType.SuperUnique };
        Assert.Equal(4, positioning.Reach!.For(f.Roles.Character, ancient));
        Assert.Equal(positioning.Reach!.For(f.Roles.Character), positioning.Reach!.For(f.Roles.Character, Foe(1, new Point(110, 100))));
        var (fire, _, straight) = BehindALedge(Profiles.OrbFireSorceress, (SkillId.FireBall, 12));
        Assert.True(straight.Reach!.Flight(fire.Roles.Character, Foe(1, new Point(116, 100))) > 16);
        Assert.True(straight.Reach!.For(fire.Roles.Character, ancient) > 4);
    }

    // ---- Any class, any element ----

    // A Javazon whose table is said to hold two elements, with what their items give.
    private static SkillTableAttack Javazon(Fixture f, params Stat[] items)
    {
        var two = new SkillTable([SkillId.LightningFury, SkillId.PoisonJavelin]) { HitsPerCast = new Dictionary<SkillId, double> { [SkillId.LightningFury] = 1 }.ToFrozenDictionary() };
        var character = With(f, (SkillId.LightningFury, 20), (SkillId.PoisonJavelin, 20));
        f.Roles.Character = character with { Class = CharacterClass.Amazon, Stats = new StatList([.. character.Stats, .. items]) };
        f.Monsters.Pierce = new ResistancePierce(new(() => new SkillDamage(f.Data)));
        return new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), new Clicks(),
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([Profiles.Javazon with { Skills = two, Phases = [] }]))
        { Damage = new(() => new SkillDamage(f.Data)) };
    }

    // (Any build from afar: the Amazon as played, and a Paladin of afar with a strike of theirs.)
    [GoldenTheory]
    [InlineData(CharacterClass.Amazon, 2, 0, SkillId.ChargedStrike)] // one within reach
    [InlineData(CharacterClass.Amazon, 8, 0, SkillId.LightningFury)] // one farther off
    [InlineData(CharacterClass.Amazon, 2, 3, SkillId.LightningFury)] // a pack round it
    [InlineData(CharacterClass.Paladin, 2, 0, SkillId.Vengeance)]
    [InlineData(CharacterClass.Amazon, 5, 0, SkillId.LightningFury)] // one a few steps off
    [InlineData(CharacterClass.Amazon, 5, 0, SkillId.ChargedStrike, MonsterType.SuperUnique)] // a boss upon them, its middle out of reach
    [InlineData(CharacterClass.Paladin, 5, 0, SkillId.Vengeance, MonsterType.SuperUnique)]
    [InlineData(CharacterClass.Amazon, 8, 0, SkillId.LightningFury, MonsterType.SuperUnique)]
    [InlineData(CharacterClass.Paladin, 8, 0, SkillId.HolyBolt)]
    public void One_alone_within_reach_is_struck_hand_to_hand_and_the_rest_from_afar(CharacterClass who, int away, int others, SkillId cast, MonsterType type = MonsterType.Champion)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var amazon = who == CharacterClass.Amazon;
        var profile = amazon ? Profiles.Javazon
            : Profiles.Javazon with { Class = who, Phases = [], Skills = new SkillTable([SkillId.HolyBolt]) { Strikes = [SkillId.Vengeance] } };
        f.Roles.Character = With(f, amazon ? [(SkillId.LightningFury, 9), (SkillId.ChargedStrike, 18)] : [(SkillId.HolyBolt, 9), (SkillId.Vengeance, 18)]) with { Class = who };
        var target = Foe(1, new Point(100 + away, 100), type: type) with
        {
            Stats = new StatList([new Stat(StatId.Life, 32_768)]),
        };
        f.World.Monsters.Add(target);
        for (var i = 0; i < others; i++)
            f.World.Monsters.Add(Foe((uint)(i + 2), new Point(101 + away, 99 + i)));
        var attack = new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), new Clicks(),
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([profile]));
        Assert.Equal(cast, attack.Choose(f.Roles.Character, target));
    }

    [GoldenTheory]
    [InlineData(10, 0, SkillId.Teeth)]
    [InlineData(10, 1, SkillId.BoneSpear)]
    [InlineData(10, 3, SkillId.BoneSpear)]
    public void A_Necromancer_casts_Bone_Spear_once_it_does_more_than_Teeth(int teeth, int spear, SkillId cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var character = With(f, [(SkillId.Teeth, teeth), .. spear > 0 ? new[] { (SkillId.BoneSpear, spear) } : []]);
        f.Roles.Character = character with { Class = CharacterClass.Necromancer };
        var attack = new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), new FakeAim(), new FakeTargeter(), f.Mana, AttackRoles.Keys(), new AnyKey(), new Clicks(),
            f.Clock, new FlinchWatch(f.Clock.Time), new MonsterMotionTracker(f.Clock.Time), profiles: new CharacterProfileProvider([Profiles.BoneNecro]))
        { Damage = new(() => new SkillDamage(f.Data)) };
        Assert.Equal(cast, attack.Choose(f.Roles.Character, Foe(1, new Point(112, 100), type: MonsterType.Champion)));
    }

    [GoldenFact]
    public void An_Amazon_of_two_elements_casts_the_one_that_does_more_too()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = Javazon(f);
        Monster Resists(int lightning, int poison) => Foe(1, new Point(112, 100), type: MonsterType.Champion) with
        {
            Stats = new StatList([new Stat(StatId.Life, 32_768), new Stat(StatId.LightningResist, lightning), new Stat(StatId.PoisonResist, poison)]),
        };
        Assert.Equal(SkillId.LightningFury, attack.Choose(f.Roles.Character, Resists(0, 94)));
        Assert.Equal(SkillId.PoisonJavelin, attack.Choose(f.Roles.Character, Resists(94, 0)));
        Assert.Equal(SkillId.PoisonJavelin, attack.Choose(f.Roles.Character, Resists(120, 80)));
    }

    [GoldenTheory]
    [InlineData(120, 0, 30, false)] // "-30% to enemy lightning resistance" breaks no immunity
    [InlineData(120, 300, 0, false)] // a Sunder Charm alone leaves 95
    [InlineData(120, 300, 30, true)] // both: 65
    [InlineData(96, 0, 30, true)] // not immune: 66
    public void Their_items_count_in_what_hurts_a_monster(int resists, int sunder, int lowers, bool hurt)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = Javazon(f, new Stat(StatId.PierceLightningImmunity, sunder), new Stat(StatId.EnemyLightningResist, lowers));
        var monster = Foe(1, new Point(112, 100)) with { Stats = new StatList([new Stat(StatId.Life, 32_768), new Stat(StatId.LightningResist, resists), new Stat(StatId.PoisonResist, 150)]) };
        Assert.Equal(hurt, attack.CanHurt(f.Roles.Character, monster));
    }

    [GoldenTheory]
    [InlineData(StatId.ColdResist, 50, false, 0, 0, -15)] // Cold Mastery 10: 65
    [InlineData(StatId.ColdResist, 120, false, 0, 0, 120)] // breaks no immunity
    [InlineData(StatId.ColdResist, 120, true, 0, 0, 82)] // a fifth of it once the charm has
    [InlineData(StatId.ColdResist, 105, false, 31, 0, 86)] // and once a curse has: 6 off, then 13
    [InlineData(StatId.FireResist, 120, true, 31, 20, 69)] // maxroll's order: 95, a fifth of the curse, all of the items'
    [InlineData(StatId.FireResist, 80, true, 31, 20, 29)] // not immune: the charm does nothing
    [InlineData(StatId.FireResist, -50, false, 31, 60, -100)] // no lower than that
    public void What_is_left_of_a_resistance_follows_the_game_s_order(StatId resistance, int own, bool sunder, int cursed, int items, int left)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var character = With(f, (SkillId.ColdMastery, 10));
        character = character with
        {
            Stats = new StatList([.. character.Stats, new Stat(StatId.PierceColdImmunity, sunder ? 300 : 0), new Stat(StatId.PierceFireImmunity, sunder ? 300 : 0), new Stat(StatId.EnemyFireResist, items)]),
        };
        Assert.Equal(left, new ResistancePierce(new(() => new SkillDamage(f.Data))).Left(character, resistance, own, cursed));
    }

    // ---- The reset in Hell ----

    [Fact]
    public void The_fire_build_is_never_reset_for_another_by_itself()
    {
        var plan = Profiles.FireSorceress.Plan!;
        foreach (var difficulty in new[] { Difficulty.Normal, Difficulty.Nightmare, Difficulty.Hell })
        {
            Assert.Same(plan, plan.Current(difficulty, _ => true));
            Assert.False(RespecActivity.Wanted(Profiles.FireSorceress, Reset(), difficulty, _ => true));
        }
    }

    [Fact]
    public void The_build_of_two_elements_is_fire_until_Hell_s_reset_is_used()
    {
        var plan = Profiles.OrbFireSorceress.Plan!;
        bool Used(Difficulty d) => d != Difficulty.Hell; // (Normal's and Nightmare's are used, as theirs.)
        Assert.Same(plan, plan.Current(Difficulty.Nightmare, Used));
        Assert.Same(plan, plan.Current(Difficulty.Hell, Used));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Hell, _ => true));
        Assert.Equal(Profiles.FireSorceress.Plan!.Skills, plan.Skills);

        Assert.False(RespecActivity.Wanted(Profiles.OrbFireSorceress, Reset(), Difficulty.Nightmare, _ => true));
        Assert.False(RespecActivity.Wanted(Profiles.OrbFireSorceress, Reset(), Difficulty.Hell, _ => false)); // the Den of Evil first
        Assert.True(RespecActivity.Wanted(Profiles.OrbFireSorceress, Reset(), Difficulty.Hell, _ => true));

        // Their gear is weighed for fire until then.
        Assert.Same(plan, plan.ForGear(Difficulty.Nightmare));
        Assert.Same(plan.AfterRespec, plan.ForGear(Difficulty.Hell));
        Assert.Equal(Profiles.FireSorceress.Skills.Attacks, Profiles.OrbFireSorceress.AttacksForGear(Difficulty.Nightmare));
        Assert.Equal(SkillId.FrozenOrb, Profiles.OrbFireSorceress.AttacksForGear(Difficulty.Hell)[0]);
        Assert.Equal(Profiles.Hammerdin.Phases[^1].Skills.Attacks, Profiles.Hammerdin.AttacksForGear(Difficulty.Normal));

        // And until the character has a point in Frozen Orb the character plays as before, a hop leaving the mana for their Meteor too.
        var fire = Profiles.OrbFireSorceress.AsPlayed(Reset());
        Assert.Equal(Profiles.FireSorceress.MobilityManaReserve, fire.MobilityManaReserve);
        Assert.Same(Profiles.FireSorceress.Skills, fire.Skills);
        var orb = Profiles.OrbFireSorceress.AsPlayed(Reset() with { Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FrozenOrb] = new(1, 0, 0) } });
        Assert.Equal([SkillId.FrozenOrb, SkillId.FireBall], orb.MobilityManaReserve);

        // (The Hammerdin's, of Normal: for the hammers from the start, as before.)
        Assert.Same(Profiles.Hammerdin.Plan!.AfterRespec, Profiles.Hammerdin.Plan.ForGear(Difficulty.Normal));
    }

    // (A Druid of level 77 had the plan's last point spent, and those of every level after it lay unspent; 28 December 2026.)
    [Fact]
    public void Every_build_s_plan_has_a_place_for_the_points_of_the_levels_of_Hell()
    {
        const int pointsAtLevel89 = 88 + 12;
        foreach (var profile in Profiles.Builtin.Values.Where(p => p.Plan?.AfterRespec is not null).Append(Profiles.OrbFireSorceress))
        {
            var planned = profile.Plan!.AfterRespec!.Skills.GroupBy(s => s.Skill).Sum(s => s.Max(t => t.Level));
            Assert.True(planned >= pointsAtLevel89, $"{profile.Build}: {planned} points planned.");
        }
    }

    // (Sereth's Nightmare reset given back with their points in place, 28 December 2026.)
    [Theory]
    [InlineData(20, false)]
    [InlineData(1, true)]
    public void A_reset_offered_again_is_kept_once_the_points_lie_as_the_later_plan_has_them(ushort fury, bool wanted)
    {
        var amazon = CharacterProfileProvider.Default.For(CharacterClass.Amazon);
        var stats = new StatList([.. Reset().Stats.Where(s => s.Id != StatId.Level), new Stat(StatId.Level, 58)]);
        var sereth = Reset() with { Class = CharacterClass.Amazon, Stats = stats, Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.LightningFury] = new(fury, 0, 0) } };
        Assert.Equal(wanted, RespecActivity.Wanted(amazon, sereth, Difficulty.Nightmare, _ => true));
        Assert.Equal(!wanted, amazon.Plan!.IsPastRespec(sereth));
    }

    [Fact]
    public void The_guides_Sorceress_resets_once_to_Blizzard_in_Nightmare()
    {
        var profile = Profiles.BlizzardSorceress;
        var plan = profile.Plan!;
        Assert.Same(profile, CharacterProfileProvider.Default.For(CharacterClass.Sorceress));
        Assert.Equal(Profiles.FireSorceress.Plan!.Skills, plan.Skills);
        Assert.False(RespecActivity.Wanted(profile, Reset(), Difficulty.Normal, _ => true));
        Assert.False(RespecActivity.Wanted(profile, Reset(), Difficulty.Nightmare, _ => false)); // the Den of Evil first
        Assert.True(RespecActivity.Wanted(profile, Reset(), Difficulty.Nightmare, _ => true));
        Assert.False(RespecActivity.Wanted(profile, Reset(), Difficulty.Hell, _ => true));
        Assert.Same(plan, plan.Current(Difficulty.Nightmare, _ => false));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Nightmare, _ => true));

        // Before it all is as the fire build has it; after it Blizzard comes first, and Fire Ball stays for between two Meteors.
        Assert.Same(Profiles.FireSorceress.Skills, profile.AsPlayed(Reset()).Skills);
        var cold = profile.AsPlayed(Reset() with { Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.Blizzard] = new(1, 0, 0) } });
        Assert.Equal(SkillId.Blizzard, cold.Skills.Attacks[0]);
        Assert.Contains(SkillId.FireBall, cold.Skills.Attacks);
        Assert.DoesNotContain(SkillId.FireBolt, cold.Skills.Attacks);
    }

    [GoldenFact]
    public void Their_gear_is_for_the_build_of_after_the_reset_on_an_errand_to_Normal_too()
    {
        var gear = D2Dotnet.Automation.Items.GearEvaluator.FromProfiles(GoldenGame.Install!.Data, CharacterProfileProvider.Default);
        bool Wants(SkillId skill) => gear.NeedsOf(CharacterClass.Sorceress).Skills.ContainsKey(skill);
        Assert.Equal((true, false), (Wants(SkillId.FireBall), Wants(SkillId.Blizzard)));
        gear.ResetOn = Difficulty.Nightmare;
        Assert.Equal((false, true), (Wants(SkillId.FireBall), Wants(SkillId.Blizzard)));
    }

    private static MainPlayer Reset() => new() { Class = CharacterClass.Sorceress, BaseStats = new StatList([new Stat(StatId.Energy, 35), new Stat(StatId.Level, 70)]) };
}
