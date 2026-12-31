using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Xunit.Abstractions;
using System.Diagnostics;

namespace D2Dotnet.Automation.Tests.Combat;

// Paths weighed by the fire, poison and storms on the ground (the user, 14 December 2026): round them while that is worth
// it, through by the shortest crossing when it is not, for whoever the character is.
public sealed partial class CombatTests(ITestOutputHelper output)
{
    private static GroundCosts Wall(float perStep, int x = 112, int from = 80, int to = 120) =>
        GroundCosts.Of([.. Enumerable.Range(0, (to - from) / 2 + 1).Select(i => new DearPatch("the fire", new Point(x, from + 2 * i), 3, perStep))])!;

    private static MainPlayer Character(CharacterClass characterClass, int life, int fireResist, int level = 40) => FakeGame.Alive(AreaId.BloodMoor) with
    {
        Class = characterClass, Position = Here,
        Stats = new StatList([new(StatId.Life, life), new(StatId.MaxLife, life), new(StatId.Level, level), new(StatId.FireResist, fireResist), new(StatId.PoisonResist, fireResist)]),
    };

    [Fact]
    public void A_search_goes_through_the_gap_in_a_wall_of_fire_and_straight_through_a_small_harm()
    {
        // (A gap of twelve between two walls, 14 off the straight way.)
        var two = GroundCosts.Of([.. Enumerable.Range(0, 30).Select(i => new DearPatch("the fire", new Point(112, 50 + 2 * i), 3, 10)),
            .. Enumerable.Range(0, 30).Select(i => new DearPatch("the fire", new Point(112, 120 + 2 * i), 3, 10))]);
        var through = Open().With(two).FindPath(Here, new Point(124, 100))!;
        Assert.Equal(0, two!.Sum(through));
        Assert.Contains(through, p => p.Y is > 112 and < 116);
        // The same wall that hardly hurts: hardly a step aside.
        Assert.Equal(25, Open().With(Wall(0.05f)).FindPath(Here, new Point(124, 100))!.Count);
        Assert.Equal(Open().FindPath(Here, new Point(124, 100)), Open().With(null).FindPath(Here, new Point(124, 100)));
    }

    [Fact]
    public void With_no_way_round_the_fire_is_crossed_where_it_is_thinnest()
    {
        // A corridor (rows 95 to 105) with fire across all of it.
        var grid = Walled(0, 200, 0, 95);
        for (var x = 0; x < 200; x++)
            grid.Block(new Point(x, 110), radius: 4);
        var costs = Wall(60);
        var path = grid.With(costs).FindPath(Here, new Point(124, 100))!;
        Assert.Equal((Here, new Point(124, 100)), (path[0], path[^1]));
        Assert.Equal(25, path.Count);
        // Nor is anything out of reach for its cost, with a length given.
        Assert.NotNull(grid.With(costs).FindPathTo(Here, p => p == new Point(124, 100), maxLength: 30));
        Assert.Same(path, HazardDetour.Of(grid.With(costs), path).Path);
        Assert.Equal(("the fire", false), (HazardDetour.Of(grid.With(costs), path).What, HazardDetour.Of(grid.With(costs), path).IsRound));
    }

    // (Fire on the way round a barricade, and "round the fire" straight back across it, 21 steps fewer; run4602 16:17:47, 31 December 2026.)
    [Fact]
    public void The_way_round_the_fire_does_not_lead_back_across_a_barricade()
    {
        static float Shut(Point p) => Walker.Shut(p, [.. Enumerable.Range(0, 5).Select(i => new Point(112, 90 + 5 * i))]);
        var path = Open().FindPath(Here, new Point(124, 100), Shut)!;
        Assert.DoesNotContain(path, p => Shut(p) > 0);
        var burning = Open().With(GroundCosts.Of([new DearPatch("the fire", path.First(p => p.X == 112), 3, 2)]));
        Assert.Contains(HazardDetour.Of(burning, path).Path, p => Shut(p) > 0);
        Assert.DoesNotContain(HazardDetour.Of(burning, path, Shut).Path, p => Shut(p) > 0);
    }

    [Fact]
    public void A_path_is_mended_round_the_fire_only_while_the_detour_is_worth_the_damage()
    {
        var path = Open().FindPath(Here, new Point(140, 100))!;
        var deadly = HazardDetour.Of(Open().With(Wall(40)), path);
        Assert.True(deadly.IsRound);
        Assert.Equal((path[0], path[^1]), (deadly.Path[0], deadly.Path[^1]));
        Assert.Equal(0, Wall(40).Sum(deadly.Path), 1f);
        Assert.InRange(deadly.StepsMore, 25, 35); // (the wall ends 26 off the way)
        // A third of a step for each: the crossing costs less than the way round the end of it.
        var light = HazardDetour.Of(Open().With(Wall(0.33f)), path);
        Assert.False(light.IsRound);
        Assert.Same(path, light.Path);
        Assert.Same(path, HazardDetour.Of(Open(), path).Path);
    }

    [Fact]
    public void A_teleport_path_lands_clear_of_the_fire_and_is_as_long_as_it_was()
    {
        var grid = Open();
        var plain = grid.FindTeleportPath(Here, new Point(180, 100), maxHop: 25)!;
        var costs = GroundCosts.Of([new DearPatch("the fire", plain[0], 4, 10)])!;
        var weighed = grid.With(costs).FindTeleportPath(Here, new Point(180, 100), maxHop: 25)!;
        Assert.True(costs[plain[0]] > 0);
        Assert.Equal(0, costs.Sum(weighed));
        Assert.InRange(weighed.Count, plain.Count, plain.Count + 1);
        // The goal in the fire is reached all the same.
        Assert.Equal(plain[^1], grid.With(GroundCosts.Of([new DearPatch("the fire", new Point(180, 100), 5, 60)])).FindTeleportPath(Here, new Point(180, 100), maxHop: 25)![^1]);
    }

    // (The user, 17 December 2026: the teleport path should heavily penalize monsters and packs. The Ruined Temple: fourteen at
    // their second landing.) A pack round the plain path's first landing: the weighed path lands clear of it, a hop or two longer.
    [Fact]
    public void A_teleport_path_lands_clear_of_a_pack()
    {
        var grid = Open();
        var plain = grid.FindTeleportPath(Here, new Point(180, 100), maxHop: 25)!;
        IReadOnlyList<Point> pack = [.. Enumerable.Range(0, 8).Select(i => new Point(plain[0].X + i % 3 - 1, plain[0].Y + i / 3 - 1))];
        float Cost(Point p) => Math.Min(8, pack.Sum(m => m.DistanceTo(p) <= 6 ? 1f : m.DistanceTo(p) <= 12 ? 0.4f : 0));
        var weighed = grid.FindTeleportPath(Here, new Point(180, 100), 25, null, null, Cost)!;
        Assert.All(weighed.SkipLast(1), p => Assert.True(pack.All(m => m.DistanceTo(p) > 6), $"{p} lands in the pack"));
        Assert.InRange(weighed.Count, plain.Count, plain.Count + 2);
    }

    // The same wall of a Fire Wall's flames, to two who take it differently: by their life and what their resistance stops.
    [GoldenFact]
    public void What_it_costs_is_what_it_takes_of_their_whoever_the_character_is()
    {
        GroundCosts? Of(MainPlayer character, string missile, int at = 110)
        {
            var f = new Fixture(GoldenGame.Install!.Data);
            f.Roles.Character = character;
            f.World.Missiles.AddRange(Enumerable.Range(0, 8).Select(i => new Missile { Id = new UnitId((uint)i + 1), Name = missile, Position = new Point(at, 93 + 2 * i), Element = "fire" }));
            return f.Hazards.Costs(character);
        }

        var middle = new Point(110, 100);
        var sorceress = Of(Character(CharacterClass.Sorceress, 300, 0), "diabwall")![middle];
        var barbarian = Of(Character(CharacterClass.Barbarian, 1500, 75), "diabwall")![middle];
        output.WriteLine($"A step in Diablo's fire: the Sorceress {sorceress:F2}, the Barbarian {barbarian:F2}; "
            + string.Join(", ", new[] { "vampirefirewall", "vampiremeteorfire", "vampiremeteorcenter", "monblizcenter", "primepoisoncloud", "stranglinggascloud", "corpsepoisoncloud" }
                .Select(m => $"{m} {Of(Character(CharacterClass.Sorceress, 300, 0), m)?[middle] ?? 0:F2} / {Of(Character(CharacterClass.Barbarian, 1500, 75), m)?[middle] ?? 0:F2}")));
        Assert.InRange(sorceress / barbarian, 18, 22); // (a fifth of the life, four times the fire)
        // Half their life gone, it weighs twice as much.
        var hurt = Character(CharacterClass.Sorceress, 300, 0);
        hurt = hurt with { Stats = new StatList([.. hurt.Stats.Where(s => s.Id != StatId.Life), new(StatId.Life, 150)]) };
        Assert.Equal(sorceress * 2, Of(hurt, "diabwall")![middle], 0.01f);

        // The character goes round its end, they straight through.
        var path = Open().FindPath(Here, new Point(130, 100))!;
        Assert.True(HazardDetour.Of(Open().With(Of(Character(CharacterClass.Sorceress, 300, 0), "diabwall")), path).IsRound);
        Assert.False(HazardDetour.Of(Open().With(Of(Character(CharacterClass.Barbarian, 1500, 75), "diabwall")), path).IsRound);
        // A poison goes on once the character is out of it.
        var cloud = GoldenGame.Install!.Data.MissileHazards.Find("primepoisoncloud")!;
        Assert.Equal(12, cloud.PoisonedFor);
        Assert.Null(Of(Character(CharacterClass.Sorceress, 300, 0) with { Area = AreaId.RogueEncampment }, "diabwall"));
    }

    [GoldenFact]
    public void One_that_blows_up_as_it_dies_is_kept_off_while_it_does()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Character(CharacterClass.Paladin, 400, 0);
        var doll = new Monster { Id = new UnitId(9), Class = MonsterId.UndeadStygianDoll, Position = new Point(106, 100), Mode = 0, Stats = new StatList([new(StatId.Life, 100)]) };
        f.World.Monsters.Add(doll);
        Assert.Null(f.Hazards.Costs(f.Player));
        f.World.Monsters.Clear();
        f.World.Corpses.Add(doll);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(200));
        Assert.True(f.Hazards.Costs(f.Player)![new Point(106, 100)] > 1);
        f.World.Corpses[0] = doll with { Mode = 12 };
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Null(f.Hazards.Costs(f.Player));
    }

    // (Nihlathak's Corpse Explosion: 10 to 20 % of the corpse's full life, and no corpse is stood beside in their sight.)
    [GoldenTheory]
    [InlineData(MonsterId.Nihlathak, 12u, true)]
    [InlineData(MonsterId.Nihlathak, 0u, false)] // still falling
    [InlineData(MonsterId.Brute, 12u, false)] // blows none up
    public async Task A_corpse_is_kept_off_while_one_who_blows_them_up_is_about(MonsterId about, uint mode, bool leaves)
    {
        foreach (var characterClass in new[] { CharacterClass.Sorceress, CharacterClass.Barbarian })
        {
            var f = new Fixture(GoldenGame.Install!.Data);
            f.Roles.Character = Character(characterClass, 1000, 75) with { Area = AreaId.HallsOfVaught };
            Monster One(uint id, MonsterId kind, Point at) => new() { Id = new UnitId(id), Class = kind, Position = at, Stats = new StatList([new(StatId.Life, 100)]) };
            f.World.Monsters.Add(One(8, about, new Point(125, 100)));
            f.World.Corpses.Add(One(9, MonsterId.Brute, new Point(103, 100)) with { Mode = mode });
            Assert.Equal(leaves, await f.Hazards.StepOutOfFireAsync(f.Player));
            if (leaves)
                Assert.True(Assert.Single(f.Movement.Escapes).DistanceTo(new Point(103, 100)) >= 12);
        }
    }

    // The largest levels, across: what weighing the ground costs the search, and a path mended.
    [GoldenTheory]
    [InlineData(ActId.Act4, AreaId.PlainsOfDespair)]
    [InlineData(ActId.Act2, AreaId.ArcaneSanctuary)]
    public void Mending_a_path_takes_a_few_milliseconds_on_the_largest_levels(ActId act, AreaId area)
    {
        var level = GoldenGame.Install!.Maps.Generate(0x3C4CF825, Difficulty.Nightmare, act)[area];
        var grid = new MapGrid(level);
        var main = grid.LargestRegion(grid.Bounds);
        var open = Enumerable.Range(0, grid.Bounds.Width * grid.Bounds.Height / 49)
            .Select(i => new Point(grid.Bounds.X + i * 7 % grid.Bounds.Width, grid.Bounds.Y + i * 7 / grid.Bounds.Width * 7)).Where(main.Contains).ToList();
        IReadOnlyList<Point>? path = null;
        foreach (var end in open.OrderByDescending(p => p.DistanceTo(open[0])).Take(50))
            if ((path = grid.FindPath(open[0], end)) is { Count: > 100 })
                break;
        Assert.NotNull(path);
        double Time(Action act)
        {
            act();
            return Enumerable.Range(0, 5).Min(_ =>
            {
                var watch = Stopwatch.StartNew();
                act();
                return watch.Elapsed.TotalMilliseconds;
            });
        }

        GroundCosts? costs = null;
        IReadOnlyList<DearPatch> patches = [.. path.Skip(15).Take(30).Where((_, i) => i % 3 == 0).Select(p => new DearPatch("the fire", p, 3, 5))];
        var made = Time(() => costs = GroundCosts.Of(patches));
        var view = grid.With(costs);
        var plain = Time(() => grid.FindPath(path[0], path[^1]));
        var weighed = Time(() => view.FindPath(path[0], path[^1]));
        var mended = Time(() => HazardDetour.Of(view, path));
        output.WriteLine($"{area} ({grid.Bounds.Width}x{grid.Bounds.Height}), {path.Count} steps: plain {plain:F1} ms, weighed {weighed:F1} ms, mended {mended:F2} ms, the costs {made:F2} ms.");
        Assert.True(mended < 50, $"{mended:F1} ms");
    }
}
