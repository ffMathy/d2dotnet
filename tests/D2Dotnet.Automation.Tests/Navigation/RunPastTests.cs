using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>A level run through past its monsters: round them, not into those who fill the way.</summary>
public sealed class RunPastTests
{
    // (Six tries in the River of Flame fought from its first steps, 300 steps short of its waypoint; run4473 23:46-23:51, 29 December 2026.)
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public async Task A_waypoint_to_keep_is_run_for_where_any_other_way_would_be_fought(bool runThrough, bool forGood, bool runs)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        var bus = RecordingBus.Of(command =>
        {
            if (command is WalkTo)
                world.At = new Point(world.At.X + 30, 100);
        });
        var run = new RunPast(world.Heart, bus, _ => runThrough, _ => Task.CompletedTask) { Monsters = world.Queries(true), ForGood = _ => forGood };

        Assert.Equal(runThrough, await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way out"));
        world.At = new Point(60, 100);
        Assert.Equal(runs, await run.RunForGoodAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the waypoint"));
    }

    // (Six of seven runs that "ended 40 on" had come to a stretch's end, read a step short of it a moment later; run4518 14:56:38, 30 December 2026.)
    [Fact]
    public async Task A_run_goes_on_from_a_stretch_s_end_though_the_character_is_read_a_step_short_of_it_after()
    {
        var world = new MoveWorld { At = new Point(20, 100), Enemy = false };
        var walks = 0;
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            walks++;
            world.At = new Point(Math.Min(100, world.At.X + 41), 100);
            if (walk.Until?.Invoke() == true)
                world.At = new Point(world.At.X - 2, 100);
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask) { Monsters = world.Queries(true) };

        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), new Point(100, 100), 3, "the way out"));
        Assert.Equal(3, walks);
    }

    // (4 and a bit from the Tree of Inifuss where 4 was there, and the click never came: run4562 02:28:53, 31 December 2026.)
    [Theory]
    [InlineData(97, true)]
    [InlineData(95, true)] // the last step still under way as they are read
    [InlineData(90, false)]
    public async Task A_run_read_a_step_short_of_where_it_went_is_there(int ends, bool there)
    {
        var world = new MoveWorld { At = new Point(80, 100), Enemy = false };
        var run = new RunPast(world.Heart, RecordingBus.Of(command =>
        {
            if (command is WalkTo)
                world.At = new Point(ends, 100);
        }), _ => true, _ => Task.CompletedTask) { Monsters = world.Queries(true) };
        Assert.Equal(there, await run.RunAsync(MoveWorld.OpenGrid(), new Point(100, 100), 3, "the tree"));
    }

    // (Three scrolls left after a level of portals, and no way out in the next: run4675 12:50:09, 2 January 2027.)
    [Theory]
    [InlineData(40, true, true)] // nobody near: to town first
    [InlineData(10, true, false)] // not with one that near
    [InlineData(40, false, true)] // not back from there: the run is over
    public async Task What_a_run_uses_up_is_fetched_from_town_while_nobody_is_near(int monsterAway, bool back, bool goes)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.Add(new Monster
        {
            Id = new UnitId(20), Class = MonsterId.Mauler, Position = new Point(60, 100 + monsterAway), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        });
        var done = new List<string>();
        var run = new RunPast(world.Heart, RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            done.Add("walk");
            if (walk.Until?.Invoke() != true)
                world.At = new Point(90, 100);
        }), _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(true),
            DrinkAlong = () =>
            {
                done.Add("looks at a potion");
                return false;
            },
            ToTownFor = _ =>
            {
                done.Add("town");
                if (!back)
                    world.Area = AreaId.Harrogath;
                return Task.CompletedTask;
            },
        };
        Assert.Equal(back, await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the waypoint"));
        Assert.Equal(!goes ? ["looks at a potion", "walk"] : back ? ["town", "looks at a potion", "walk"] : ["town"], done);
    }

    // (A unique Mauler and seven of its pack across the Durance's one corridor; run4366 18:27:07-18:27:10, 28 December 2026.)
    [Theory]
    [InlineData(8, 0, ThreatGrade.Danger, false, "walk portal fight walk")]
    [InlineData(8, 0, ThreatGrade.Nuisance, false, "walk")] // no danger to them: past them
    [InlineData(8, 12, ThreatGrade.Danger, false, "walk")] // beside the way: round them
    [InlineData(2, 0, ThreatGrade.Danger, false, "walk")] // two do not fill it
    [InlineData(8, 0, ThreatGrade.Danger, true, "walk")] // they blow up as they die: never stopped for
    [InlineData(8, 0, ThreatGrade.Danger, false, "walk", 8)] // blinded: past them while they stand, run4493 04:26:36-04:26:41
    [InlineData(8, 0, ThreatGrade.Danger, false, "walk portal fight walk", 4)] // half of them see still
    [InlineData(8, 0, ThreatGrade.Danger, false, "walk portal fight walk", 0, true)] // upon the character already
    public async Task A_dangerous_pack_that_fills_the_way_is_fought_from_afar_beside_a_portal_and_the_run_goes_on(int pack, int aside, ThreatGrade grade, bool blowUp, string does, int blinded = 0, bool atHand = false)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.AddRange(Enumerable.Range(0, pack).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.Mauler, Position = new Point((atHand ? 64 : 80) + i % 3, 100 + aside + i / 3),
            Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var done = new List<string>();
        var bus = RecordingBus.Of(command =>
        {
            switch (command)
            {
                case WalkTo walk:
                    done.Add("walk");
                    // (Stopped short where the run says so, else there.)
                    if (walk.Until?.Invoke() != true)
                        world.At = new Point(world.At.X + 30, 100);
                    break;
                case ClearAround clear:
                    done.Add("fight");
                    Assert.All(world.More, m => Assert.Equal(m.Id.Value >= 20 + blinded, clear.Worth!(m)));
                    world.More.Clear();
                    break;
            }
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ =>
        {
            done.Add("portal");
            return Task.CompletedTask;
        })
        {
            Protect = _ =>
            {
                done.Add("protect");
                return Task.CompletedTask;
            },
            HoldAura = _ =>
            {
                done.Add("aura");
                return Task.CompletedTask;
            },
            ReadyToFight = _ =>
            {
                done.Add("ready");
                return Task.CompletedTask;
            },
            PortalAmongThem = _ =>
            {
                done.Add("among them");
                return Task.CompletedTask;
            },
            Monsters = world.Queries(true), BlowsUp = _ => blowUp, SeesNothing = (_, m) => m.Id.Value < 20 + blinded, Threats = new EngagementTests.Says(() => grade), Way = () => [.. Enumerable.Range(world.At.X, 40).Select(x => new Point(x, 100))],
        };

        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the waypoint"));
        // (The aura last, right before each stretch: the portal's cast takes it off; run4674 12:25:41, 2 January 2027.)
        Assert.All(Enumerable.Range(0, done.Count).Where(i => done[i] == "aura"), i => Assert.Equal("walk", done[i + 1]));
        Assert.Contains("aura", done);
        done.RemoveAll(d => d == "aura");
        // (What protects them is put back on before each stretch of the run, before the portal's half a second, but not for one that stops at once for the pack: run4511 10:27:09, 30 December 2026.)
        Assert.Equal(1, done.Count(d => d == "protect"));
        Assert.Equal("portal", done[done.IndexOf("protect") + 1]);
        done.RemoveAll(d => d == "protect");
        // (The buffs of a fight are put back on right before each of its fights, and for nothing else: run4516 14:38:30, 30 December 2026.)
        // (Not with the pack at the character: run4528 17:40:14, the same day.)
        Assert.Equal(atHand ? 0 : done.Count(d => d == "fight"), done.Count(d => d == "ready"));
        if (atHand)
            return;
        Assert.All(Enumerable.Range(0, done.Count).Where(i => done[i] == "fight"), i => Assert.Equal("ready", done[i - 1]));
        done.RemoveAll(d => d == "ready");
        // (And the way out is there before it, the pack running up or not: run4524 16:32:04, the same day.)
        Assert.All(Enumerable.Range(0, done.Count).Where(i => done[i] == "fight"), i => Assert.Equal("among them", done[i - 1]));
        done.RemoveAll(d => d == "among them");
        // (The portal at each stretch's start is brought along by its own rule; the one before the fight is what counts here.)
        Assert.Equal(does, string.Join(' ', done.Where((d, i) => d != "portal" || i + 1 < done.Count && done[i + 1] == "fight")));
    }

    // (Fifteen at a temple's door, and Lam Esen's Tome 60 steps behind them: run4656 07:25:43-07:32:42, 2 January 2027.)
    [Theory]
    [InlineData(true, true, 1, 0)]
    [InlineData(true, false, 1, 1)] // no charge left: fought from there
    [InlineData(false, true, 0, 1)] // not for a way that is gone again and again
    [InlineData(false, true, 1, 0, 0, true)] // but with charges to spare: the Maulers before Mephisto, run4658 08:01:37
    [InlineData(false, false, 1, 1, 0, true)]
    [InlineData(true, true, 1, 0, 9000)] // upon the character at a level's door, the way still that of the level before: run4657 07:41:56
    public async Task A_pack_in_the_way_to_what_is_kept_is_hopped_past_with_a_staff(bool forGood, bool charged, int hops, int fights, int stale = 0, bool toSpare = false)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.AddRange(Enumerable.Range(0, 8).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.Mauler, Position = new Point(66 + i % 3, 100 + i / 3), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var (hopped, fought) = (new List<Point>(), 0);
        var bus = RecordingBus.Of(command =>
        {
            if (command is WalkTo walk && walk.Until?.Invoke() != true)
                world.At = new Point(120, 100);
            if (command is ClearAround)
            {
                fought++;
                world.More.Clear();
            }
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(true), Threats = new EngagementTests.Says(() => ThreatGrade.Danger), Way = () => [.. Enumerable.Range(world.At.X, 60).Select(x => new Point(x + stale, 100))],
            HopToSpare = () => toSpare,
            Hop = (to, _) =>
            {
                hopped.Add(to);
                if (charged)
                {
                    world.At = to;
                    world.More.Clear();
                }

                return Task.FromResult(charged);
            },
        };

        Assert.True(await (forGood ? run.RunForGoodAsync(MoveWorld.OpenGrid(), new Point(120, 100), 3, "the tome") : run.RunAsync(MoveWorld.OpenGrid(), new Point(120, 100), 3, "the tome")));
        Assert.Equal((hops, fights), (hopped.Count, fought));
        Assert.All(hopped, to => Assert.Equal(new Point(78, 100), to));
    }

    // (A pack a little beside the way round it, running at them, stopped for only once it was 3 off; run4564 03:01:19, 31 December 2026.)
    [GoldenTheory]
    [InlineData(8, true, true)]
    [InlineData(8, false, false)] // standing there: past them
    [InlineData(16, true, false)] // too far to be on the way in time
    public async Task A_pack_beside_the_way_that_comes_running_fills_it(int aside, bool running, bool stops)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.AddRange(Enumerable.Range(0, 6).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.RatMan, Position = new Point(75 + i, 100 + aside), Mode = running ? 15u : 1u,
            Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var fights = 0;
        var bus = RecordingBus.Of(command =>
        {
            if (command is WalkTo walk && walk.Until?.Invoke() != true)
                world.At = new Point(world.At.X + 30, 100);
            if (command is ClearAround)
            {
                fights++;
                world.More.Clear();
            }
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(true, GoldenGame.Install!.Data), Threats = new EngagementTests.Says(() => ThreatGrade.Danger),
            Way = () => [.. Enumerable.Range(world.At.X, 40).Select(x => new Point(x, 100))],
        };
        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way down"));
        Assert.Equal(stops ? 1 : 0, fights);
    }

    // (Undead Scavengers and a Sand Warrior, immune to lightning, stopped for with the mercenary dead; run4438 15:00:39, 29 December 2026.)
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)] // more than a mercenary gets rid of
    [InlineData(true, false, true)] // theirs to kill
    public async Task A_pack_nobody_can_hurt_is_not_stopped_for(bool hurts, bool mercenary, bool stops)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.AddRange(Enumerable.Range(0, 4).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.UndeadScavenger, Position = new Point(80 + i, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var fights = 0;
        var bus = RecordingBus.Of(command =>
        {
            if (command is WalkTo walk && walk.Until?.Invoke() != true)
                world.At = new Point(world.At.X + 30, 100);
            if (command is not ClearAround)
                return;
            fights++;
            world.More.Clear();
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(hurts), Threats = new EngagementTests.Says(() => ThreatGrade.Danger), Way = () => [.. Enumerable.Range(world.At.X, 40).Select(x => new Point(x, 100))],
            MercenaryLives = () => mercenary,
        };
        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way on"));
        Assert.Equal(stops, fights > 0);
    }

    // (Frozenstein's Yetis fought at the last bend before Anya, for a click that takes a moment; run4523 16:18:32, 30 December 2026.)
    [Theory]
    [InlineData(true, 85, "walk")]
    [InlineData(true, 130, "walk fight walk walk")] // still far off
    [InlineData(false, 85, "walk fight walk")] // nothing that is kept
    public async Task In_the_last_steps_to_what_is_kept_nobody_ahead_is_stopped_for(bool forGood, int to, string does)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.AddRange(Enumerable.Range(0, 4).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.Mauler, Position = new Point(75 + i % 2, 99 + i), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var done = new List<string>();
        var bus = RecordingBus.Of(command =>
        {
            switch (command)
            {
                case WalkTo walk:
                    done.Add("walk");
                    if (walk.Until?.Invoke() != true)
                        world.At = new Point(Math.Min(to, world.At.X + 45), 100);
                    break;
                case ClearAround:
                    done.Add("fight");
                    world.More.Clear();
                    break;
            }
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(true), Threats = new EngagementTests.Says(() => ThreatGrade.Danger), Way = () => [.. Enumerable.Range(world.At.X, Math.Max(1, to - world.At.X)).Select(x => new Point(x, 100))],
        };
        var target = new Point(to, 100);
        Assert.True(await (forGood ? run.RunForGoodAsync(MoveWorld.OpenGrid(), target, 3, "the waypoint") : run.RunAsync(MoveWorld.OpenGrid(), target, 3, "the way on")));
        Assert.Equal(does, string.Join(' ', done));
    }

    // (Four Dominuses 25 steps ahead "fought from here" before Cloak of Shadows could reach them; run4523 16:14:39, 30 December 2026.)
    [Theory]
    [InlineData(true, true, "walk blind walk")]
    [InlineData(true, false, "walk blind walk fight walk")] // (it did not go off: they fill the way as before)
    [InlineData(false, true, "walk fight walk")] // champions, or no mana for it
    public async Task A_pack_ahead_that_is_blinded_a_few_steps_on_is_not_stopped_for(bool soon, bool goesOff, string does)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.AddRange(Enumerable.Range(0, 4).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.Mauler, Position = new Point(83 + i % 2, 99 + i), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var (done, blinded, near) = (new List<string>(), false, false);
        var bus = RecordingBus.Of(command =>
        {
            switch (command)
            {
                case WalkTo walk:
                    done.Add("walk");
                    if (walk.Until?.Invoke() == true)
                        break;
                    if (soon && !done.Contains("blind"))
                    {
                        // (A few steps on, they are within its reach.)
                        near = true;
                        Assert.True(walk.Until!());
                        break;
                    }

                    world.At = new Point(world.At.X + 30, 100);
                    break;
                case ClearAround:
                    done.Add("fight");
                    world.More.Clear();
                    break;
            }
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(true), Threats = new EngagementTests.Says(() => ThreatGrade.Danger), Way = () => [.. Enumerable.Range(world.At.X, 40).Select(x => new Point(x, 100))],
            BlindedSoon = (_, pack) => soon && !blinded && pack.Count == 4, SeesNothing = (_, _) => blinded, SeenByACrowd = () => near && !blinded,
            Blind = _ =>
            {
                done.Add("blind");
                blinded = goesOff;
                return Task.FromResult(goesOff);
            },
        };
        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way on"));
        Assert.Equal(does, string.Join(' ', done));
    }

    // (Bone Armor broken by blows it soaked, eight seconds into a stretch, and 100 % life to 49 % in the next one: run4604 16:59:46-16:59:54, 31 December 2026.)
    [Theory]
    [InlineData(true, 20, "walk armour walk")]
    [InlineData(true, 5, "walk")] // (a few steps from where it was last cast: run4605 17:14:55-17:14:59, the same day)
    [InlineData(false, 20, "walk")] // (nobody near)
    public async Task Armour_that_breaks_on_the_run_is_cast_anew_at_once(bool near, int on, string does)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        if (near)
            world.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.SandMaggot, Position = new Point(60, 90), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var done = new List<string>();
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            done.Add("walk");
            if (!done.Contains("armour"))
                world.At = new Point(60 + on, 100);
            if (walk.Until?.Invoke() != true)
                world.At = new Point(90, 100);
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(true), ArmourDue = _ => !done.Contains("armour"),
            RenewArmour = _ =>
            {
                done.Add("armour");
                return Task.FromResult(true);
            },
        };
        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way on"));
        Assert.Equal(does, string.Join(' ', done));
    }

    // (21 monsters lightning does not hurt round them after a minute's run, and Cloak of Shadows never cast; run4441 16:15:44, 29 December 2026.)
    [Theory]
    [InlineData(true, "drink walk blind portal drink drink walk")]
    [InlineData(false, "drink walk blind drink walk")] // (it did not go off: the run goes on without it)
    [InlineData(true, "drink walk blind drink drink walk portal drink walk", true)] // (the portal waits until those that strike hard are behind: run4471 23:28:02)
    public async Task A_crowd_that_sees_them_is_blinded_and_the_run_goes_on(bool goesOff, string does, bool waits = false)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        var done = new List<string>();
        var seen = true;
        var begun = 0;
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            done.Add("walk");
            if (walk.Until?.Invoke() != true)
                world.At = new Point(world.At.X + 30, 100);
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(false), SeenByACrowd = () => seen, Begun = _ => begun++, PortalWaits = () => waits && done.Count(d => d == "walk") < 2,
            PortalAmongThem = _ =>
            {
                done.Add("portal");
                return Task.CompletedTask;
            },
            Blind = _ =>
            {
                done.Add("blind");
                seen = !goesOff;
                return Task.FromResult(goesOff);
            },
            Refresh = _ =>
            {
                done.Add("drink");
                return Task.FromResult(true);
            },
        };
        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way on"));
        Assert.Equal(does, string.Join(' ', done));
        Assert.Equal(1, begun);
    }

    // (A Sand Maggot across a lane of the Maggot Lair, no danger by itself: pressed against for 11 s, out of the game at 8 % life; run4426 12:36:38-12:37:02, 29 December 2026.)
    [Theory]
    [InlineData(true, true, true, "walk fight walk")]
    [InlineData(true, false, true, "walk fight walk fight walk")] // there still: fought again pressed against it, and the run is over then, the rest of the way fought for
    [InlineData(false, true, true, "walk")] // room beside it
    [InlineData(false, true, true, "walk walk", true)] // room beside it, and the way's end far off, two stretches of the run: run4467 22:37:51-22:40:38
    [InlineData(true, true, true, "walk fight walk walk", true)]
    [InlineData(true, true, false, "walk")] // none of their skills hurts it: run4428 12:52:04-12:52:09
    [InlineData(true, true, true, "walk", false, true)] // next to nothing of it: run4492 04:18:19-04:18:40
    public async Task One_that_closes_a_passage_is_fought_though_it_is_no_danger(bool lane, bool dies, bool hurts, string does, bool far = false, bool little = false)
    {
        var target = new Point(far ? 180 : 90, 100);
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.SandMaggot, Position = new Point(75, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var (clock, done) = (new FakeClock(), new List<string>());
        var bus = RecordingBus.Of(command =>
        {
            switch (command)
            {
                case WalkTo walk:
                    done.Add("walk");
                    if (!dies && done.Contains("fight"))
                    {
                        // (Up against it, and no further.)
                        world.At = new Point(72, 100);
                        Assert.False(walk.Until!());
                        clock.Sleep(TimeSpan.FromMilliseconds(800), "Test");
                        Assert.True(walk.Until());
                        break;
                    }

                    if (walk.Until?.Invoke() != true)
                        world.At = far ? target : new Point(world.At.X + 30, 100);
                    break;
                case ClearAround:
                    done.Add("fight");
                    if (dies)
                        world.More.Clear();
                    break;
            }
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(hurts), Threats = new EngagementTests.Says(() => ThreatGrade.Nuisance), Way = () => [.. Enumerable.Range(world.At.X, 40).Select(x => new Point(x, 100))],
            LittleHurt = (_, _) => little, Time = clock.Time,
        };

        // (Ended on its way, it is no way run: told as one, the rest was walked with nobody fought, 30 Flayers behind them at its end; run4450 18:19:27-18:20:04, 29 December 2026.)
        Assert.Equal(dies || !lane || !hurts, await run.RunAsync(lane ? WalkerTests.Corridor(99, 101) : MoveWorld.OpenGrid(), target, 3, "the way down"));
        Assert.Equal(does, string.Join(' ', done));
    }

    // (A barricade's gate, fought from afar and there still, with room round it; run4518 14:59:32-14:59:34, 30 December 2026.)
    [Fact]
    public Task One_fought_from_afar_and_there_still_does_not_end_the_run_while_the_character_gets_on() => ClosedAhead(0, "walk fight walk");

    // (A Bone Mage at a narrow spot ahead, eight Ghosts behind: run4521 15:42:41-15:42:43, 30 December 2026.)
    [Theory]
    [InlineData(2, "walk fight walk")]
    [InlineData(3, "walk walk")]
    public Task One_who_closes_the_way_far_ahead_is_not_stopped_for_with_a_crowd_behind(int behind, string does) => ClosedAhead(behind, does);

    // (Five Dark Archers and a Blood Lord ahead, nine more archers behind: run4603 16:34:41-16:34:48, 31 December 2026.)
    [Theory]
    [InlineData(6, 8, "walk fight walk")]
    [InlineData(6, 9, "walk walk")]
    [InlineData(8, 7, "walk fight walk")]
    public Task A_pack_ahead_is_not_stopped_for_among_a_crowd_it_is_the_lesser_part_of(int ahead, int behind, string does) => ClosedAhead(behind, does, ahead);

    private static async Task ClosedAhead(int behind, string does, int ahead = 1)
    {
        var target = new Point(90, 100);
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.AddRange(Enumerable.Range(0, ahead).Select(i => new Monster { Id = new UnitId(20 + (uint)i), Class = MonsterId.SandMaggot, Position = new Point(75 + i, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) }));
        world.More.AddRange(Enumerable.Range(0, behind).Select(i => new Monster { Id = new UnitId(30 + (uint)i), Class = MonsterId.SandMaggot, Position = new Point(50 - 2 * i, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) }));
        var done = new List<string>();
        var bus = RecordingBus.Of(command =>
        {
            done.Add(command is WalkTo ? "walk" : "fight");
            if (command is WalkTo walk && walk.Until?.Invoke() != true)
                world.At = target;
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(true), Threats = new EngagementTests.Says(() => ThreatGrade.Nuisance), Way = () => [.. Enumerable.Range(world.At.X, 40).Select(x => new Point(x, 100))],
        };

        Assert.True(await run.RunAsync(WalkerTests.Corridor(99, 101), target, 3, "the way down"));
        Assert.Equal(does, string.Join(' ', done));
    }

    // (Pressed against a Strangler for 0.7 s, and the run was a fight with an Urdar behind it; run4507 09:09:09-09:09:38, 30 December 2026.)
    [Theory]
    [InlineData(false, 2, "walk throw 20 walk")]
    [InlineData(true, 2, "walk throw 20 walk")]
    [InlineData(false, 9, "walk")] // (nobody before them)
    public async Task Whoever_the_run_is_pressed_against_is_thrown_back_and_it_goes_on(bool hurts, int off, string does)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.SandMaggot, Position = new Point(60 + off, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var (target, clock, done) = (new Point(90, 100), new FakeClock(), new List<string>());
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
            {
                done.Add("fight");
                return;
            }

            done.Add("walk");
            for (var i = 0; i < 6; i++)
            {
                if (walk.Until?.Invoke() == true)
                    return;
                clock.Sleep(TimeSpan.FromMilliseconds(100), "Test");
            }

            world.At = target;
        });
        var run = new RunPast(world.Heart, bus, _ => true, _ => Task.CompletedTask)
        {
            Monsters = world.Queries(hurts), Time = clock.Time, Way = () => [.. Enumerable.Range(world.At.X, 40).Select(x => new Point(x, 100))],
            ThrowBack = (who, _) => { done.Add($"throw {who.Id.Value}"); return Task.FromResult(true); },
        };
        Assert.True(await run.RunAsync(MoveWorld.OpenGrid(), target, 3, "the way down"));
        Assert.Equal(does, string.Join(' ', done));
    }

    // (One Sand Maggot fought among nine Sand Warriors immune to lightning, 21 s; run4429 13:06:25-13:06:52, 29 December 2026.)
    [Theory]
    [InlineData(5, false, 100, "run")]
    [InlineData(5, true, 100, "run", true)] // next to nothing: Mephisto's guards, by an Assassin whose traps they are immune to; run4461 21:24:36-21:30:44
    [InlineData(5, true, 100, "fight")] // the character hurts them
    [InlineData(2, false, 100, "fight")] // two are fought past
    [InlineData(5, false, 40, "fight")] // hurt already
    [InlineData(2, true, 100, "run", true, true)] // two alone, and a fight with them given up: run4501 07:50:10-07:52:26, 30 December 2026
    [InlineData(2, true, 100, "fight", false, true)] // given up, but the character hurts them
    public async Task Where_most_about_take_no_harm_the_way_is_run_without_being_driven_out_first(int about, bool hurts, int life, string does, bool little = false, bool givenUp = false)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false, Life = life };
        world.More.AddRange(Enumerable.Range(0, about).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.SandWarrior, Position = new Point(75, 80 + i), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var done = new List<string>();
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            done.Add(walk.Fight ? "fight" : "run");
            if (walk.Until?.Invoke() != true)
                world.At = new Point(90, 100);
        });
        var run = new RunPast(world.Heart, bus, _ => false, _ => Task.CompletedTask) { Monsters = world.Queries(hurts), LittleHurt = (_, _) => little, GivenUp = m => givenUp && m.Id.Value == 20 };

        Assert.Equal(does == "run", await run.OrFightAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way down", () => false));
        Assert.Equal(does, done[0]);
    }

    // (Fought for 27 s to the engine's own end with nothing taken from it; run4501 07:50:10-07:50:37, 30 December 2026.)
    [Fact]
    public async Task The_fight_under_way_is_left_once_running_is_better()
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        world.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.SandWarrior, Position = new Point(75, 80), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var (givenUp, leave, done) = (false, new FightLeave(), new List<string>());
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            done.Add(walk.Fight ? "fight" : "run");
            if (walk.Fight)
            {
                Assert.False(leave.Now);
                givenUp = true;
                Assert.True(leave.Now);
                Assert.True(walk.Until!());
                return;
            }

            Assert.False(leave.Now);
            world.At = new Point(90, 100);
        });
        var run = new RunPast(world.Heart, bus, _ => false, _ => Task.CompletedTask) { Monsters = world.Queries(true), LittleHurt = (_, _) => true, GivenUp = _ => givenUp, Leave = leave };

        Assert.True(await run.OrFightAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way down", () => false));
        Assert.Equal("fight run run", string.Join(' ', done));
        Assert.False(leave.Now);
    }

    // (Begun for five Stranglers immune to lightning, on into twelve others the traps hurt, 17 about the character; run4499 07:21:37-07:21:48, 30 December 2026.)
    [Fact]
    public async Task A_run_from_those_who_take_no_harm_ends_where_others_are_the_most()
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false };
        void Add(uint first, int count, int x) => world.More.AddRange(Enumerable.Range(0, count).Select(i => new Monster
        {
            Id = new UnitId(first + (uint)i), Class = MonsterId.SandWarrior, Position = new Point(x, 80 + i), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        Add(20, 5, 75);
        var done = new List<string>();
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            done.Add(walk.Fight ? "fight" : "run");
            if (!walk.Fight)
            {
                Assert.False(walk.Until!());
                // (Two of the five behind and two others come: on, as those are no more than who is left.)
                world.More.RemoveRange(0, 3);
                Add(50, 2, 85);
                Assert.False(walk.Until!());
                Add(40, 8, 85);
                Assert.True(walk.Until!());
                return;
            }

            world.At = new Point(90, 100);
        });
        var run = new RunPast(world.Heart, bus, _ => false, _ => Task.CompletedTask) { Monsters = world.Queries(true), LittleHurt = (_, m) => m.Id.Value < 40 };

        Assert.False(await run.OrFightAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the way down", () => false));
        Assert.Equal("run fight", string.Join(' ', done));
    }

    // (Back through their portal among eleven, cursed at once, and fought with: dead in 6 s; run4367 18:38:29-18:38:35, 28 December 2026.)
    [Theory]
    [InlineData(0, 100, true, false, false)] // cursed with nobody near: fought for
    [InlineData(4, 100, true, false, true)] // among them: on
    [InlineData(1, 100, true, false, true)] // one alone near: a fight under the curse is no better
    [InlineData(4, 40, true, false, false)] // hurt
    [InlineData(4, 100, false, false, true)]
    [InlineData(1, 40, true, true, true)] // one that blows up as it dies, near: on, however hurt
    [InlineData(0, 40, false, true, false)]
    public async Task Among_a_pack_a_curse_does_not_stop_the_run(int beside, int life, bool cursed, bool blowUp, bool runs)
    {
        var world = new MoveWorld { At = new Point(60, 100), Enemy = false, Life = life, States = cursed ? [StateId.AmplifyDamage] : [] };
        world.More.AddRange(Enumerable.Range(0, beside).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.Zombie, Position = new Point(58, 98 + i),
            Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var walks = 0;
        var run = new RunPast(world.Heart, RecordingBus.Of(command =>
            {
                if (command is not WalkTo)
                    return;
                walks++;
                // (There, those about them still beside them.)
                world.At = new Point(90, 100);
                var after = world.More.Select(m => m with { Position = new Point(m.Position.X + 30, m.Position.Y) }).ToList();
                world.More.Clear();
                world.More.AddRange(after);
            }), _ => true, _ => Task.CompletedTask) { Monsters = world.Monsters, BlowsUp = _ => blowUp };

        Assert.Equal(runs, await run.RunAsync(MoveWorld.OpenGrid(), new Point(90, 100), 3, "the waypoint"));
        Assert.Equal(runs ? 1 : 0, walks);
    }
}
