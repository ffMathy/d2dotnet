using D2Dotnet.Automation.Survival;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>
/// The potion controllers against the fixed life levels before them, over the fights recorded and made-up ones
/// (<see cref="SurvivalSimulation"/>): no more deaths in any fight, fewer flights that were not needed. The numbers were tuned on
/// the recorded fights of even place in the file and the made-up ones of seeds 1 and 3; the odd ones and seeds 2 and 4 checked
/// them (and showed that a rejuvenation has to be drunk while there is still time to leave after it); seeds 11 and 12
/// and the fights recorded after the numbers were settled were looked at last. <c>D2DOTNET_SIM=1</c> writes each fight out.
/// </summary>
public sealed class SurvivalSimulationTests(ITestOutputHelper output)
{
    private const ItemId Greater = ItemId.GreaterHealingPotion, Super = ItemId.SuperHealingPotion, Light = ItemId.LightHealingPotion,
        Mana = ItemId.GreaterManaPotion, Rejuvenation = ItemId.RejuvenationPotion, Full = ItemId.FullRejuvenationPotion;

    private static readonly (string Name, IReadOnlyList<ItemId> Potions)[] Belts =
    [
        ("8 greater", SurvivalSimulation.Belt((Greater, 8), (Mana, 8))),
        ("mixed strengths", SurvivalSimulation.Belt((Light, 4), (Greater, 4), (Super, 4), (Mana, 4))),
        ("greater, 4 rejuvenations", SurvivalSimulation.Belt((Greater, 8), (Mana, 4), (Rejuvenation, 3), (Full, 1))),
        ("2 left", SurvivalSimulation.Belt((Greater, 2))),
        ("rejuvenations only", SurvivalSimulation.Belt((Rejuvenation, 4))),
        ("none", []),
    ];

    /// <summary>The policy now.</summary>
    private static ISurvivalPolicy New => new DefaultSurvivalPolicy(new SurvivalOptions(), _ => false);

    /// <summary>The rules before.</summary>
    private static ISurvivalPolicy Old => new ThresholdSurvivalPolicy(new ThresholdOptions(), _ => false);

    private sealed record Score
    {
        public int Fights, Died, Left, ToTown, Needless;
        public Dictionary<ItemId, int> Drunk { get; } = [];

        public override string ToString() =>
            $"fights {Fights,4}  died {Died,3}  left the game {Left,3}  to town {ToTown,3}  (needless {Needless,3})  drunk {string.Join(", ", Drunk.OrderBy(d => d.Key).Select(d => $"{d.Value} {d.Key}"))}";
    }

    [Fact]
    public void The_controllers_die_in_no_fight_the_levels_survived_and_flee_less()
    {
        var tuning = Compare("tuning: recorded fights of even place, made-up ones of seeds 1 and 3", [.. Recorded(odd: false), .. MadeUp(1), .. MadeUp(3)]);
        var checking = Compare("check: recorded fights of odd place, made-up ones of seeds 2 and 4", [.. Recorded(odd: true), .. MadeUp(2), .. MadeUp(4)]);
        var last = Compare("last check: the fights recorded later, made-up ones of seeds 11 and 12", [.. LifeTrace.Recorded.Where(Later), .. MadeUp(11), .. MadeUp(12)]);
        foreach (var (before, after, worse) in new[] { tuning, checking, last })
        {
            Assert.True(worse.Count == 0, $"Died where the levels did not:\n{string.Join('\n', worse)}");
            Assert.True(after.Died <= before.Died);
            Assert.True(after.Needless < before.Needless, $"{after.Needless} needless flights, {before.Needless} before");
        }
    }

    private static bool Later(LifeTrace trace) => trace.Name.StartsWith("late@", StringComparison.Ordinal);

    private static IEnumerable<LifeTrace> Recorded(bool odd) => LifeTrace.Recorded.Where(t => !Later(t)).Where((_, i) => i % 2 == (odd ? 1 : 0));

    // The fights nobody recorded, their blows drawn from the seed.
    private static IEnumerable<LifeTrace> MadeUp(int seed)
    {
        const double max = 720;
        var random = new Random(seed);
        LifeTrace Of(string name, double start, int near, double seconds, double every, double perSecond, double spread) => new(name, max, start * max, near,
            [.. Enumerable.Range(1, (int)(seconds / every)).Select(i => (i * every + random.NextDouble() * every * 0.5, every * perSecond * max * (1 + spread * (2 * random.NextDouble() - 1))))]);
        yield return Of("slow drain, 2% a second", 1, 3, 40, 0.8, 0.02, 0.5);
        yield return Of("poison, 1% a second from 60%", 0.6, 1, 25, 0.2, 0.01, 0);
        yield return Of("steady pack, 4% a second", 1, 8, 25, 0.6, 0.04, 0.8);
        yield return Of("steady pack, 6% a second", 1, 8, 25, 0.6, 0.06, 0.8);
        yield return Of("steady pack, 9% a second", 1, 12, 20, 0.5, 0.09, 0.8);
        yield return Of("burst, 60% to 4% in 2 s", 0.6, 6, 2, 0.4, 0.28, 0.3);
        yield return Of("burst, 100% to 10% in 3 s", 1, 6, 3, 0.5, 0.3, 0.3);
        yield return Of("a few blows at 45%, then over", 0.45, 2, 3, 1, 0.03, 0.3);
        yield return Of("one blow of 30% at 70%, then little", 0.7, 2, 10, 1, 0.01, 0.3) is var small
            ? small with { Losses = [(0.5, 0.3 * max), .. small.Losses.Select(l => (l.At + 0.6, l.Loss))] } : small;
        for (var i = 0; i < 12; i++)
        {
            // Fights of packs that thin out: blows of 3 to 18% at uneven times.
            var losses = new List<(double, double)>();
            for (double t = random.NextDouble(), rate = 0.4 + 2 * random.NextDouble(); t < 12 + 10 * random.NextDouble(); t += -Math.Log(1 - random.NextDouble()) / rate, rate *= 0.94)
                losses.Add((t, max * (0.03 + 0.15 * Math.Pow(random.NextDouble(), 2))));
            yield return new LifeTrace($"pack {seed}.{i}", max, max * (0.4 + 0.6 * random.NextDouble()), 1 + random.Next(10), losses);
        }
    }

    private (Score Before, Score After, List<string> Worse) Compare(string name, IReadOnlyList<LifeTrace> traces)
    {
        output.WriteLine($"{name} ({traces.Count} fights, each with {Belts.Length} belts, a check each 0.15 s with the portal in 1.8 s, and each 0.4 s with it in 2.5 s)");
        var (allBefore, allAfter, worse) = (new Score(), new Score(), new List<string>());
        foreach (var (belt, potions) in Belts)
        {
            var (before, after) = (new Score(), new Score());
            foreach (var trace in traces)
            foreach (var (portal, checks) in new[] { (1.8, 0.15), (2.5, 0.4) })
            {
                var old = Play(Old, trace, potions, portal, checks, before, allBefore);
                var now = Play(New, trace, potions, portal, checks, after, allAfter);
                if (now.End == SimulationEnd.Died && old.End != SimulationEnd.Died)
                    worse.Add($"{trace.Name}, {belt}, portal {portal}: {string.Join("; ", now.Log)} | before: {old.End} {string.Join("; ", old.Log)}");
                if (Environment.GetEnvironmentVariable("D2DOTNET_SIM") == "1")
                    output.WriteLine($"    {trace.Name}, portal {portal}: {old.End} {old.Lowest:F0}% -> {now.End} {now.Lowest:F0}%  [{string.Join("; ", now.Log)}]");
            }

            output.WriteLine($"  {belt}:\n    before {before}\n    now    {after}");
        }

        output.WriteLine($"  all:\n    before {allBefore}\n    now    {allAfter}");
        return (allBefore, allAfter, worse);
    }

    private static SimulationResult Play(ISurvivalPolicy policy, LifeTrace trace, IReadOnlyList<ItemId> belt, double portal, double checks, params Score[] scores)
    {
        var result = SurvivalSimulation.Run(policy, trace, belt, portal, checkEvery: checks);
        // Not needed: the same rules, never leaving, would have stood it (with a tenth of their life to spare).
        var needless = result.End is SimulationEnd.LeftGame or SimulationEnd.ToTown
            && SurvivalSimulation.Run(policy, trace, belt, portal, stay: true, checkEvery: checks) is { End: SimulationEnd.Stood, Lowest: >= 10 };
        foreach (var score in scores)
        {
            score.Fights++;
            score.Died += result.End == SimulationEnd.Died ? 1 : 0;
            score.Left += result.End == SimulationEnd.LeftGame ? 1 : 0;
            score.ToTown += result.End == SimulationEnd.ToTown ? 1 : 0;
            score.Needless += needless ? 1 : 0;
            foreach (var potion in result.Drunk)
                score.Drunk[potion] = score.Drunk.GetValueOrDefault(potion) + 1;
        }

        return result;
    }
}
