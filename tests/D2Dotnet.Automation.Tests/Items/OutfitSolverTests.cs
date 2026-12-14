using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>The outfit search against every combination tried: exact, caps, steps, sets and what the pieces ask included.</summary>
public sealed class OutfitSolverTests
{
    [Theory]
    [InlineData(CharacterClass.Sorceress, true)]
    [InlineData(CharacterClass.Barbarian, false)]
    [InlineData(CharacterClass.Paladin, true)]
    public void It_finds_what_trying_every_combination_finds(CharacterClass characterClass, bool caster)
    {
        var needs = new GearNeeds { Class = characterClass, Caster = caster, Difficulty = Difficulty.Nightmare };
        for (var seed = 0; seed < 150; seed++)
        {
            var problem = Problem(new Random(seed), needs, places: 4, choices: 5);
            var (choices, worth, _) = OutfitSolver.Solve(problem);
            var best = Every(problem, 0, []).Where(c => problem.CanWear(c)).Max(c => Worth(problem, c));
            Assert.Equal(best, worth, 6);
            Assert.Equal(best, Worth(problem, choices), 6);
            Assert.True(problem.CanWear(choices));
        }
    }

    [Fact]
    public void A_full_stash_takes_few_looks()
    {
        var needs = new GearNeeds { Class = CharacterClass.Sorceress, Caster = true, Difficulty = Difficulty.Hell };
        for (var seed = 0; seed < 5; seed++)
            Assert.InRange(OutfitSolver.Solve(Problem(new Random(seed), needs, places: 8, choices: 25, inSets: 8)).LookedAt, 1, 200_000);
    }

    private static double Worth(OutfitProblem problem, IReadOnlyList<OutfitChoice> choices)
    {
        var (own, totals) = problem.SetBonus(choices.Aggregate(0UL, (bits, c) => bits | c.Sets));
        return own + choices.Sum(c => c.Own) + problem.Whole(choices.Aggregate(totals + problem.Always, (all, c) => all + c.Totals));
    }

    private static IEnumerable<OutfitChoice[]> Every(OutfitProblem problem, int place, OutfitChoice[] chosen) =>
        place == problem.Places.Count ? [chosen] : problem.Places[place].SelectMany(c => Every(problem, place + 1, [.. chosen, c]));

    private static OutfitProblem Problem(Random random, GearNeeds needs, int places, int choices, int inSets = 64)
    {
        var bit = 0;
        OutfitChoice Any()
        {
            int Some(int most) => random.Next(3) == 0 ? random.Next(-5, most) : 0;
            var asks = random.Next(6) == 0;
            return new OutfitChoice([], random.Next(0, 120), new GearTotals(Some(45), Some(45), Some(45), Some(45), Some(30), Some(30), Some(30), Some(40)))
            {
                NeedsStrength = asks ? random.Next(1, 25) : 0, GivesStrength = random.Next(4) == 0 ? random.Next(1, 20) : 0,
                Sets = random.Next(6) == 0 && bit < inSets ? 1UL << bit++ : 0,
            };
        }

        return new OutfitProblem
        {
            Places = [.. Enumerable.Range(0, places).Select(_ => (IReadOnlyList<OutfitChoice>)[new OutfitChoice([], 0, default), .. Enumerable.Range(0, choices).Select(_ => Any())])],
            Always = new GearTotals(10, 0, 5, 0, 4, 0, 0, 0),
            Whole = t => GearValue.Whole(t, needs), Smooth = t => GearValue.Smooth(t, needs), AtMost = t => GearValue.AtMost(t, needs),
            SetBonus = bits => System.Numerics.BitOperations.PopCount(bits) is var n and > 1 ? (n * 25, new GearTotals(n * 10, 0, 0, 0, n * 5, 0, 0, 0)) : default,
            CanWear = chosen =>
            {
                var (left, strength) = (chosen.ToList(), 0);
                while (left.Find(c => c.NeedsStrength <= strength) is { } next)
                {
                    strength += next.GivesStrength;
                    left.Remove(next);
                }

                return left.Count == 0;
            },
        };
    }
}
