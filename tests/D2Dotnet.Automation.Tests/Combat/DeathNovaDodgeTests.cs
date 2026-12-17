using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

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
