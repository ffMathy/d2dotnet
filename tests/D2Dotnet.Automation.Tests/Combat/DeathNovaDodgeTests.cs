using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>The reach of the frost nova a cold enchanted monster casts where it dies, from the game's missiles.txt.</summary>
public sealed class DeathNovaDodgeTests
{
    [GoldenFact]
    public void A_cold_enchanted_monsters_death_nova_reaches_some_16_subtiles_by_the_game_table()
    {
        var missiles = GoldenGame.Install!.Data.Missiles.Values;
        var coldUnique = missiles.First(m => m.Name == "coldunique");
        Assert.Equal((24, 14), (coldUnique.Velocity, coldUnique.Frames));
        Assert.InRange(DeathNovaDodge.ReachOf(coldUnique), 15, 16.5);
        // (No other mod is given a death missile yet.)
        var dodge = new DeathNovaDodge(new MonsterQueries(new Navigation.NavWorld(() => null).Reader, GoldenGame.Install.Data, new ThreatAssessmentTests.Acts(Difficulty.Hell),
            new Lazy<IHurtCheck>(() => throw new NotSupportedException())), missiles, new Standing(), new D2Dotnet.Automation.Diagnostics.ActivityReporter());
        Assert.Equal(DeathNovaDodge.ReachOf(coldUnique), dodge.ReachOf(MonsterMod.ColdEnchanted));
        Assert.Null(dodge.ReachOf(MonsterMod.FireEnchanted));
    }

    [Fact]
    public void On_foot_the_spot_out_of_reach_is_one_soon_walked_to_not_one_across_a_ravine()
    {
        // A ravine from edge to edge right behind the character, its only crossing far off (run3875, the Chaos Sanctuary, 21:30:30).
        var cells = new ushort[200 * 200];
        for (var x = 0; x < 190; x++)
            cells[106 * 200 + x] = 0xFFFF;
        var grid = new MapGrid(new MapLevel { Id = AreaId.ChaosSanctuary, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var (me, dying) = (new Point(100, 104), new Point(100, 95));
        Point? Spot(bool onFoot) => DeathNovaDodge.Beyond(grid, me, dying, 21.7, 30, [(dying, 15.7)], [], onFoot);
        Assert.True(Spot(onFoot: false)!.Value.Y > 106); // (a hop goes over it)
        var walked = Spot(onFoot: true)!.Value;
        Assert.True(walked.Y < 106);
        Assert.True(walked.DistanceTo(dying) > 15.7);
        Assert.NotNull(D2Dotnet.Automation.Movement.ShortWalk.To(grid, me, walked));
        Assert.Null(D2Dotnet.Automation.Movement.ShortWalk.To(grid, me, new Point(100, 117)));
    }

    // (Out of three Storm Casters' novas and in among ten more, 84 % to 40 %: run3879 22:28:21, the Chaos Sanctuary.)
    [Fact]
    public void Out_of_the_nova_s_reach_is_not_in_among_more_of_the_others()
    {
        var grid = new MapGrid(new MapLevel { Id = AreaId.ChaosSanctuary, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        var (me, dying) = (new Point(100, 104), new Point(100, 95));
        Point[] pack = [new(98, 131), new(101, 131), new(104, 132)];
        var free = DeathNovaDodge.Beyond(grid, me, dying, 21.7, 30, [(dying, 15.7)], [], onFoot: true)!.Value;
        Assert.Contains(pack, p => p.DistanceTo(free) <= ThreatTracker.FightRange);
        var clear = DeathNovaDodge.Beyond(grid, me, dying, 21.7, 30, [(dying, 15.7)], pack, onFoot: true)!.Value;
        Assert.DoesNotContain(pack, p => p.DistanceTo(clear) <= ThreatTracker.FightRange);
        Assert.True(clear.DistanceTo(dying) > 15.7);
    }

    private sealed class Standing : D2Dotnet.Automation.Movement.IMovement
    {
        public IReadOnlyList<SkillId> RequiredSkills => [];

        public bool Can(D2Dotnet.Automation.Movement.MobilityKind kind) => false;

        public bool Can(D2Dotnet.Automation.Movement.MobilityKind kind, D2Dotnet.Automation.Movement.MoveContext context) => false;

        public bool Has(D2Dotnet.Automation.Movement.MobilityKind kind) => false;

        public Task<D2Dotnet.Automation.Movement.MobilityKind?> MoveAsync(D2Dotnet.Automation.Movement.MoveRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult<D2Dotnet.Automation.Movement.MobilityKind?>(null);

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }
}
