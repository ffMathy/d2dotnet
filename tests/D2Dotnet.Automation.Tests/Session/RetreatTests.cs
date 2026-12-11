using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Session;

/// <summary>
/// Stage 26 of docs/architecture.md: the retreat (Bot.Retreat, IsAvoided, QuickReturn and the retreat under way, moved
/// verbatim into <see cref="Retreat"/>): the portal else the walk, the avoidance of an area left twice within three
/// minutes (never a town or a hit-and-run level), and out of the game when there is no way home.
/// </summary>
public sealed class RetreatTests
{
    private sealed class Legacy : ILegacyRetreat
    {
        public AreaId Here { get; set; } = AreaId.BlackMarsh;

        public bool PortalWorks { get; set; } = true;

        public bool Route { get; set; } = true;

        public List<string> Calls { get; } = [];

        public Func<bool>? SeenRetreating { get; set; }

        public List<bool> RetreatingSeen { get; } = [];

        public AreaId Town => AreaId.RogueEncampment;

        public MainPlayer Player() => FakeGame.Alive(Here);

        public bool TownPortalHome(string why)
        {
            Calls.Add($"portal: {why}");
            RetreatingSeen.Add(SeenRetreating?.Invoke() ?? false);
            if (PortalWorks)
                Here = Town;
            return PortalWorks;
        }

        public bool HasRouteToTown(AreaId from) => Route;

        public void TravelTo(AreaId area, bool fight)
        {
            Calls.Add($"travel to {area}, fight {fight}");
            Here = area;
        }

        public void HealInTown() => Calls.Add("heal");
    }

    private static (Retreat Retreat, Legacy Legacy, FakeClock Clock) Make()
    {
        var legacy = new Legacy();
        var clock = new FakeClock();
        var retreat = new Retreat(new RetreatOptions(), clock, legacy);
        legacy.SeenRetreating = () => retreat.Retreating;
        return (retreat, legacy, clock);
    }

    [Fact]
    public void By_portal_home_then_healed_and_retreating_only_meanwhile()
    {
        var (retreat, legacy, _) = Make();
        retreat.ToTown("Life is at 30%.");
        Assert.Equal(["portal: Life is at 30%", "heal"], legacy.Calls);
        Assert.Equal([true], legacy.RetreatingSeen);
        Assert.False(retreat.Retreating);
        Assert.False(retreat.QuickReturn);
    }

    [Fact]
    public void Without_a_portal_she_walks_home_fighting_nothing()
    {
        var (retreat, legacy, _) = Make();
        legacy.PortalWorks = false;
        retreat.ToTown("Life is at 30%.");
        Assert.Equal(["portal: Life is at 30%", "travel to RogueEncampment, fight False", "heal"], legacy.Calls);
    }

    [Fact]
    public void Without_a_portal_or_a_way_on_foot_she_leaves_the_game()
    {
        var (retreat, legacy, _) = Make();
        legacy.PortalWorks = false;
        legacy.Route = false;
        var low = Assert.Throws<LowLifeException>(() => retreat.ToTown("Life is at 30%."));
        Assert.Equal("Life is at 30%. No town portal, and no way to town on foot from BlackMarsh.", low.Message);
        Assert.False(retreat.Retreating);
        Assert.DoesNotContain("heal", legacy.Calls);
    }

    [Fact]
    public void A_second_retreat_within_three_minutes_avoids_the_area_for_ten()
    {
        var (retreat, legacy, clock) = Make();
        retreat.ToTown("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
        legacy.Here = AreaId.BlackMarsh;
        clock.Fake.Advance(TimeSpan.FromMinutes(2.9));
        retreat.ToTown("Hurt.");
        Assert.True(retreat.IsAvoided(AreaId.BlackMarsh));
        clock.Fake.Advance(TimeSpan.FromMinutes(9.9));
        Assert.True(retreat.IsAvoided(AreaId.BlackMarsh));
        clock.Fake.Advance(TimeSpan.FromMinutes(0.2));
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
    }

    [Fact]
    public void Retreats_three_minutes_apart_or_from_other_areas_avoid_nothing()
    {
        var (retreat, legacy, clock) = Make();
        retreat.ToTown("Hurt.");
        legacy.Here = AreaId.BlackMarsh;
        clock.Fake.Advance(TimeSpan.FromMinutes(3));
        retreat.ToTown("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
        legacy.Here = AreaId.TamoeHighland;
        retreat.ToTown("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.TamoeHighland));
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
    }

    [Fact]
    public void A_hit_and_run_level_is_never_avoided_and_its_town_visit_is_quick()
    {
        var (retreat, legacy, _) = Make();
        legacy.Here = AreaId.DurielsLair;
        retreat.ToTown("Hurt.");
        Assert.True(retreat.QuickReturn);
        legacy.Here = AreaId.DurielsLair;
        retreat.ToTown("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.DurielsLair));
        legacy.Here = AreaId.BlackMarsh;
        retreat.ToTown("Hurt.");
        Assert.False(retreat.QuickReturn);
    }

    [Fact]
    public void A_town_is_never_avoided()
    {
        var (retreat, legacy, _) = Make();
        legacy.Here = AreaId.RogueEncampment;
        retreat.ToTown("Hurt.");
        legacy.Here = AreaId.RogueEncampment;
        retreat.ToTown("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.RogueEncampment));
    }

    [Fact]
    public void The_default_hit_and_run_levels_are_the_bots()
    {
        Assert.True(new RetreatOptions().HitAndRunAreas.SetEquals(Bot.HitAndRun));
        Assert.Equal(TimeSpan.FromMinutes(3), new RetreatOptions().RepeatWithin);
        Assert.Equal(TimeSpan.FromMinutes(10), new RetreatOptions().AvoidFor);
    }
}
